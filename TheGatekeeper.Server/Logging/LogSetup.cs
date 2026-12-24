using Serilog;
using Serilog.Configuration;
using Serilog.Core;
using TheGateKeeper.Server.Configuration;

namespace TheGateKeeper.Server.Logging
{
    internal static class LogSetup
    {
        /// <summary>
        /// Creates the logger of the app with the levels from the configuration. Call it after the secrets are loaded:
        /// their values are masked in everything the sinks receive, so add every sink through <paramref name="sinks"/>.
        /// </summary>
        public static Logger CreateLogger(IConfiguration configuration, Action<LoggerSinkConfiguration> sinks, TimeProvider? timeProvider = null)
        {
            // The MongoDB user is a name, not a secret. It may well be a word that occurs in every stack trace.
            var secrets = SecretFileConfiguration.SecretKeys.Values
                .Where(key => key != $"{MongoDbConfig.SectionName}:{nameof(MongoDbConfig.User)}")
                .Select(key => configuration[key]);
            var masker = new SecretMasker(secrets);
            return new LoggerConfiguration()
                .ReadFrom.Configuration(configuration)
                .Filter.With(new RepeatedProblemFilter(timeProvider ?? TimeProvider.System))
                .WriteTo.Sink(LoggerSinkConfiguration.Wrap(sink => new SecretMaskingSink(sink, masker), sinks))
                .CreateLogger();
        }
    }
}
