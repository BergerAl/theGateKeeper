using Serilog;
using Serilog.Configuration;
using Serilog.Core;
using Serilog.Events;
using Serilog.Parsing;
using Serilog.Sinks.OpenTelemetry;
using TheGateKeeper.Server.Configuration;

namespace TheGateKeeper.Server.Logging
{
    /// <summary>
    /// Sends the log to Grafana Cloud in the background. Passes on only what the console shows as well: scopes add properties
    /// such as the request path, which contains usernames.
    /// </summary>
    internal sealed class GrafanaSink(ILogEventSink inner, GrafanaDelivery delivery) : ILogEventSink, IDisposable
    {
        public const string ServiceName = "the-gate-keeper";

        /// <summary>
        /// Grafana refuses a log line with more than 64 KB of properties, and with it all lines sent together.
        /// </summary>
        internal const int MaxTextLength = 16_000;

        /// <summary>
        /// Together with the retry time this limits the memory a long outage takes.
        /// </summary>
        internal const int QueueLimit = 2000;

        /// <summary>
        /// Below Warning these log the address of every request, with usernames and search words.
        /// </summary>
        private static readonly string[] s_requestSources = ["Microsoft.AspNetCore", "System.Net.Http.HttpClient"];

        private static readonly string[] s_keptProperties = [Constants.SourceContextPropertyName, "EventId"];

        public static void AddTo(LoggerSinkConfiguration sinks, GrafanaConfig config, string environment, GrafanaDelivery delivery) =>
            sinks.Sink(LoggerSinkConfiguration.Wrap(
                sink => new GrafanaSink(sink, delivery),
                target => target.OpenTelemetry(options =>
                {
                    options.LogsEndpoint = config.LogsEndpoint!.AbsoluteUri;
                    options.TracesEndpoint = null;
                    options.Protocol = OtlpProtocol.HttpProtobuf;
                    options.Headers = new Dictionary<string, string> { ["Authorization"] = config.Authorization };
                    options.HttpMessageHandler = delivery;
                    options.ResourceAttributes = new Dictionary<string, object>
                    {
                        ["service.name"] = ServiceName,
                        ["deployment.environment.name"] = environment,
                    };
                    options.IncludedData = IncludedData.TraceIdField | IncludedData.SpanIdField | IncludedData.SourceContextAttribute;
                    options.BatchingOptions.BatchSizeLimit = 200;
                    options.BatchingOptions.QueueLimit = QueueLimit;
                }, ignoreEnvironment: true)));

        public void Emit(LogEvent logEvent)
        {
            if (logEvent.Level < LogEventLevel.Information || IsRoutineRequest(logEvent))
            {
                return;
            }

            var shown = logEvent.MessageTemplate.Tokens.OfType<PropertyToken>().Select(token => token.PropertyName).Concat(s_keptProperties).ToHashSet();
            var properties = logEvent.Properties
                .Where(property => shown.Contains(property.Key))
                .Select(property => new LogEventProperty(property.Key, property.Value is ScalarValue { Value: string text } ? Text(text) : property.Value))
                .Concat(Describe(logEvent.Exception));
            inner.Emit(new LogEvent(logEvent.Timestamp, logEvent.Level, exception: null, logEvent.MessageTemplate, properties,
                logEvent.TraceId ?? default, logEvent.SpanId ?? default));
        }

        public void Dispose()
        {
            delivery.StopSoon();
            (inner as IDisposable)?.Dispose();
        }

        private static bool IsRoutineRequest(LogEvent logEvent) =>
            logEvent.Level < LogEventLevel.Warning
            && logEvent.Properties.TryGetValue(Constants.SourceContextPropertyName, out var source)
            && source is ScalarValue { Value: string name }
            && s_requestSources.Any(prefix => name.StartsWith(prefix, StringComparison.Ordinal));

        /// <summary>
        /// The names OpenTelemetry defines for exceptions. The package would send the type <see cref="MaskedException"/>.
        /// </summary>
        private static IEnumerable<LogEventProperty> Describe(Exception? exception)
        {
            if (exception is null)
            {
                yield break;
            }
            var type = exception is MaskedException masked ? masked.OriginalType : exception.GetType();
            yield return new LogEventProperty("exception.type", Text(type.ToString()));
            yield return new LogEventProperty("exception.message", Text(exception.Message));
            yield return new LogEventProperty("exception.stacktrace", Text(exception.ToString()));
        }

        private static ScalarValue Text(string text) => new(text.Length <= MaxTextLength ? text : text[..MaxTextLength] + "...");
    }
}
