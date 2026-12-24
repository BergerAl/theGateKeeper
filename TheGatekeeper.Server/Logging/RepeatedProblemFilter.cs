using Serilog.Core;
using Serilog.Events;
using Serilog.Parsing;

namespace TheGateKeeper.Server.Logging
{
    /// <summary>
    /// Lets the same warning or error of a background worker or health check through once per hour, so that a long
    /// outage of Riot, MongoDB or Discord does not fill the log. Errors in a request of a user always pass.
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
        private readonly Dictionary<string, DateTimeOffset> _lastLogged = [];

        public bool IsEnabled(LogEvent logEvent)
        {
            if (logEvent.Level < LogEventLevel.Warning
                || !logEvent.Properties.TryGetValue(Constants.SourceContextPropertyName, out var source)
                || source is not ScalarValue { Value: string sourceName }
                || !s_sources.Any(name => sourceName.StartsWith(name, StringComparison.Ordinal)))
            {
                return true;
            }

            var key = Key(sourceName, logEvent);
            var now = timeProvider.GetUtcNow();
            lock (_lock)
            {
                if (_lastLogged.TryGetValue(key, out var last) && now - last < Interval)
                {
                    return false;
                }
                if (_lastLogged.Count >= MaxEntries)
                {
                    _lastLogged.Clear();
                }
                _lastLogged[key] = now;
                return true;
            }
        }

        /// <summary>
        /// The same place, values (player, status code) and kind of exception. Durations and exception messages are
        /// left out, because they differ every time.
        /// </summary>
        private static string Key(string source, LogEvent logEvent)
        {
            var values = logEvent.MessageTemplate.Tokens
                .OfType<PropertyToken>()
                .Select(token => logEvent.Properties.GetValueOrDefault(token.PropertyName))
                .Where(value => value is not ScalarValue { Value: double })
                .Select(value => value?.ToString());
            return string.Join('|', [source, logEvent.MessageTemplate.Text, logEvent.Exception?.GetBaseException().GetType().FullName, .. values]);
        }
    }
}
