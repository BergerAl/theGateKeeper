using Google.Protobuf;

namespace TheGateKeeper.Server.Logging
{
    /// <summary>
    /// Limits how long one request to Grafana Cloud takes, and says on the console, but not in Grafana Cloud, when sending
    /// fails and when it works again. The reason never contains an address, a header or an answer.
    /// </summary>
    internal sealed class GrafanaDelivery(Serilog.ILogger console, HttpMessageHandler handler, TimeProvider timeProvider)
        : DelegatingHandler(handler)
    {
        internal static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(10);

        /// <summary>
        /// Docker kills the container 10 seconds after it asked it to stop.
        /// </summary>
        internal static readonly TimeSpan ShutdownTimeout = TimeSpan.FromSeconds(3);

        private const int MaxAnswerLength = 1024 * 1024;
        private static readonly TimeSpan s_reportInterval = TimeSpan.FromHours(1);

        private readonly Lock _lock = new();
        private readonly CancellationTokenSource _stopping = new();
        private bool _isFailing;
        private bool _isRefusalReported;
        private long? _reportedAt;

        public static HttpMessageHandler CreateHandler() => new SocketsHttpHandler
        {
            ActivityHeadersPropagator = null,
            AllowAutoRedirect = false,
            PooledConnectionLifetime = TimeSpan.FromMinutes(15),
        };

        /// <summary>
        /// Gives the lines that are still waiting a last chance. After that every request fails at once.
        /// </summary>
        public void StopSoon() => _stopping.CancelAfter(ShutdownTimeout);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _stopping.Token);
            limit.CancelAfter(RequestTimeout);
            HttpResponseMessage? response = null;
            try
            {
                response = await base.SendAsync(request, limit.Token).ConfigureAwait(false);
                // Here instead of in the client, whose limit is 100 seconds.
                await response.Content.LoadIntoBufferAsync(MaxAnswerLength, limit.Token).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                response?.Dispose();
                ReportFailure(ex switch
                {
                    HttpRequestException http => http.HttpRequestError.ToString(),
                    OperationCanceledException => "no answer in time",
                    _ => ex.GetType().Name,
                });
                throw;
            }

            if (response.IsSuccessStatusCode)
            {
                ReportSuccess();
                ReportRefusedLines(await response.Content.ReadAsByteArrayAsync(limit.Token).ConfigureAwait(false));
            }
            else
            {
                ReportFailure($"status {(int)response.StatusCode}");
            }
            return response;
        }

        private void ReportFailure(string reason)
        {
            lock (_lock)
            {
                if (_isFailing || (_reportedAt is { } reportedAt && timeProvider.GetElapsedTime(reportedAt) < s_reportInterval))
                {
                    return;
                }
                _isFailing = true;
                _reportedAt = timeProvider.GetTimestamp();
            }
            console.Warning("Logs do not reach Grafana Cloud: {Reason}. The app keeps running and tries again", reason);
        }

        /// <summary>
        /// Grafana can accept a request and still refuse some of its lines, for example because they are too old or too long.
        /// </summary>
        private void ReportRefusedLines(byte[] answer)
        {
            var count = RefusedLines(answer);
            lock (_lock)
            {
                if (count == 0 || _isRefusalReported)
                {
                    return;
                }
                _isRefusalReported = true;
            }
            console.Warning("Grafana Cloud refused {Count} lines. This is reported only once", count);
        }

        /// <summary>
        /// Reads partial_success.rejected_log_records, field 1 in field 1 of the answer.
        /// </summary>
        private static long RefusedLines(byte[] answer)
        {
            try
            {
                var outer = new CodedInputStream(answer);
                if (outer.ReadTag() != WireFormat.MakeTag(1, WireFormat.WireType.LengthDelimited))
                {
                    return 0;
                }
                var partialSuccess = outer.ReadBytes().CreateCodedInput();
                return partialSuccess.ReadTag() == WireFormat.MakeTag(1, WireFormat.WireType.Varint) ? partialSuccess.ReadInt64() : 0;
            }
            catch (InvalidProtocolBufferException)
            {
                return 0;
            }
        }

        private void ReportSuccess()
        {
            lock (_lock)
            {
                if (!_isFailing)
                {
                    return;
                }
                _isFailing = false;
            }
            console.Information("Logs reach Grafana Cloud again. Lines from a longer outage are missing there");
        }
    }
}
