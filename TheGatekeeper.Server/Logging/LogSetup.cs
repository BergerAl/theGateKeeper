using Serilog;
using Serilog.Configuration;
using Serilog.Core;
using Serilog.Events;
using TheGateKeeper.Server.Configuration;

namespace TheGateKeeper.Server.Logging
{
    internal static class LogSetup
    {
        /// <summary>
        /// Creates the logger of the app with the levels from the configuration. Call it after the secrets are loaded:
        /// their values are masked in everything the sinks receive, so add every sink through <paramref name="sinks"/>.
        /// The log also goes to Grafana Cloud if <see cref="GrafanaConfig"/> is set. Dispose the logger to send the last lines.
        /// </summary>
        /// <param name="environment">Tells the Raspberry Pi from a PC in Grafana Cloud.</param>
        /// <param name="grafanaHandler">Replaces the connection to Grafana Cloud in tests.</param>
        public static Logger CreateLogger(IConfiguration configuration, string environment, Action<LoggerSinkConfiguration> sinks,
            TimeProvider? timeProvider = null, HttpMessageHandler? grafanaHandler = null)
        {
            timeProvider ??= TimeProvider.System;
            var grafana = new GrafanaConfig(configuration);
            // The MongoDB user is a name, not a secret. It may well be a word that occurs in every stack trace.
            var secrets = SecretFileConfiguration.SecretKeys.Values
                .Where(key => key != $"{MongoDbConfig.SectionName}:{nameof(MongoDbConfig.User)}")
                .Select(key => configuration[key])
                .Concat(grafana.Secrets);
            var masker = new SecretMasker(secrets);
            var console = new LoggerConfiguration()
                .MinimumLevel.Is(LevelAlias.Minimum)
                .WriteTo.Sink(Masked(sinks))
                .CreateLogger();

            var setup = new LoggerConfiguration()
                .ReadFrom.Configuration(configuration)
                .Filter.With(new RepeatedProblemFilter(timeProvider));
            if (grafana.LogsEndpoint is not null)
            {
                // Before the console, because the sinks are disposed in this order and this one may still have to report a problem.
                var delivery = new GrafanaDelivery(console, grafanaHandler ?? GrafanaDelivery.CreateHandler(), timeProvider);
                setup.WriteTo.Sink(Masked(target => GrafanaSink.AddTo(target, grafana, environment, delivery)));
            }
            var logger = setup.WriteTo.Logger(console, attemptDispose: true).CreateLogger();

            if (grafana.Problem is null)
            {
                logger.Information("Logs are also sent to Grafana Cloud, as environment {Environment}", environment);
            }
            else
            {
                logger.Write(grafana.IsMistake ? LogEventLevel.Warning : LogEventLevel.Information,
                    "Logs are not sent to Grafana Cloud: {Reason}", grafana.Problem);
            }
            return logger;

            ILogEventSink Masked(Action<LoggerSinkConfiguration> configure) =>
                LoggerSinkConfiguration.Wrap(sink => new SecretMaskingSink(sink, masker), configure);
        }
    }
}
