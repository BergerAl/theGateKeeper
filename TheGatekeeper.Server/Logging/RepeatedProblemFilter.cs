using MongoDB.Driver;
using Serilog.Core;
using Serilog.Events;
using Serilog.Parsing;
using System.Net.Sockets;

namespace TheGateKeeper.Server.Logging
{
    /// <summary>
    /// Lets the same warning or error of a background worker or health check through once per hour, so that a long
    /// outage of Riot, MongoDB or Discord does not fill the log. Errors in a request of a user always pass.
    /// <see cref="Log.EarlierProblemGone"/>, called at the end of every round, passes only when a problem is gone.
    /// </summary>
    internal sealed class RepeatedProblemFilter(TimeProvider timeProvider) : ILogEventFilter
    {
        internal static readonly TimeSpan Interval = TimeSpan.FromHours(1);
        private const int MaxEntries = 1000;

        private static readonly string[] s_sources =
        [
            typeof(BackgroundWorker.BackgroundWorker).Namespace!,
            "Microsoft.Extensions.Diagnostics.HealthChecks",
        ];

        private readonly Lock _lock = new();
        private readonly Dictionary<string, Problem> _problems = [];

        public bool IsEnabled(LogEvent logEvent)
        {
            if (!logEvent.Properties.TryGetValue(Constants.SourceContextPropertyName, out var source)
                || source is not ScalarValue { Value: string sourceName }
                || !s_sources.Any(name => sourceName.StartsWith(name, StringComparison.Ordinal)))
            {
                return true;
            }

            lock (_lock)
            {
                if (logEvent.MessageTemplate.Text == Log.EarlierProblemGoneMessage)
                {
                    return EndRound(sourceName);
                }
                return logEvent.Level < LogEventLevel.Warning || IsNew(sourceName, Key(logEvent));
            }
        }

        private bool IsNew(string source, string key)
        {
            if (_problems.TryGetValue(source + key, out var problem) && timeProvider.GetElapsedTime(problem.LoggedAt) < Interval)
            {
                problem.IsRecent = true;
                return false;
            }
            if (_problems.Count >= MaxEntries)
            {
                _problems.Clear();
            }
            _problems[source + key] = new Problem(source, timeProvider.GetTimestamp());
            return true;
        }

        /// <summary>
        /// Forgets the problems that did not occur since the last finished round, so that they are logged when they return.
        /// </summary>
        private bool EndRound(string source)
        {
            var isAnyGone = false;
            foreach (var (key, problem) in _problems.Where(entry => entry.Value.Source == source).ToList())
            {
                isAnyGone |= !problem.IsRecent && _problems.Remove(key);
                problem.IsRecent = false;
            }
            return isAnyGone;
        }

        /// <summary>
        /// The same place, values (player, status code) and kinds of exceptions with their codes. Durations and exception
        /// messages are left out, because they differ every time.
        /// </summary>
        private static string Key(LogEvent logEvent)
        {
            var parts = logEvent.MessageTemplate.Tokens
                .OfType<PropertyToken>()
                .Select(token => logEvent.Properties.GetValueOrDefault(token.PropertyName))
                .Where(value => value is not ScalarValue { Value: double })
                .Select(value => value?.ToString())
                .Prepend(logEvent.MessageTemplate.Text)
                .ToList();
            for (var exception = logEvent.Exception; exception is not null; exception = exception.InnerException)
            {
                parts.Add(exception.GetType().Name + exception switch
                {
                    HttpRequestException http => $"{http.StatusCode} {http.HttpRequestError}",
                    MongoCommandException command => command.Code,
                    MongoWriteException write => write.WriteError?.Code,
                    SocketException socket => socket.SocketErrorCode,
                    _ => "",
                });
            }
            return string.Join('|', parts);
        }

        private sealed class Problem(string source, long loggedAt)
        {
            public string Source => source;
            public long LoggedAt => loggedAt;
            public bool IsRecent { get; set; } = true;
        }
    }
}
