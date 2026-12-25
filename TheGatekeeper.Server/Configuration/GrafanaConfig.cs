using System.Buffers.Text;
using System.Text;
using System.Text.RegularExpressions;

namespace TheGateKeeper.Server.Configuration
{
    /// <summary>
    /// Where the logs are sent to. Optional: a missing or unusable value only switches the sending off, because the app
    /// must start without Grafana Cloud. Read before the logger exists, so it is not bound through IOptions.
    /// </summary>
    internal sealed partial class GrafanaConfig
    {
        public const string SectionName = "Grafana";

        private const string LogsPath = "/v1/logs";

        /// <summary>
        /// The full address for logs, or null when nothing is sent.
        /// </summary>
        public Uri? LogsEndpoint { get; }

        /// <summary>
        /// The value of the Authorization header.
        /// </summary>
        public string Authorization { get; } = "";

        /// <summary>
        /// Why nothing is sent, without any part of the values.
        /// </summary>
        public string? Problem { get; }

        /// <summary>
        /// False when the secret is simply not set.
        /// </summary>
        public bool IsMistake { get; }

        /// <summary>
        /// Everything that gives access to Grafana Cloud: the secret as it is in the file, without its prefix, decoded, and the token.
        /// </summary>
        public IReadOnlyList<string> Secrets { get; } = [];

        public GrafanaConfig(IConfiguration configuration)
        {
            var secret = configuration[$"{SectionName}:OtlpAuth"] ?? "";
            var value = Prefix().Replace(Uri.UnescapeDataString(secret), "").Trim('\uFEFF');
            value = string.Concat(value.Where(character => !char.IsWhiteSpace(character))).Trim('"', '\'');
            if (value.Length == 0)
            {
                Problem = "the secret grafana_otlp_auth is empty or missing";
                return;
            }

            var decoded = Decode(value);
            var token = decoded[(decoded.IndexOf(':', StringComparison.Ordinal) + 1)..];
            Secrets = [secret, value, value.TrimEnd('='), decoded, token];

            if (!Credentials().IsMatch(decoded))
            {
                Problem = "the secret grafana_otlp_auth is not the text after \"Authorization=Basic \"";
                IsMistake = true;
                return;
            }

            var endpoint = configuration[$"{SectionName}:OtlpEndpoint"]?.Trim().TrimEnd('/') ?? "";
            if (endpoint.Length == 0)
            {
                Problem = "no address is configured";
                return;
            }
            if (!endpoint.EndsWith(LogsPath, StringComparison.Ordinal))
            {
                endpoint += LogsPath;
            }
            // Without https the token could be read on the way.
            if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri)
                || !(uri.Scheme == Uri.UriSchemeHttps || (uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback)))
            {
                Problem = "the configured address is not an https address";
                IsMistake = true;
                return;
            }

            LogsEndpoint = uri;
            Authorization = $"Basic {value}";
        }

        private static string Decode(string value) =>
            Base64.IsValid(value) ? Encoding.UTF8.GetString(Convert.FromBase64String(value)) : "";

        /// <summary>
        /// Grafana shows the value as part of a longer line, which is easily copied as well.
        /// </summary>
        [GeneratedRegex(@"^.*\bBasic\s+", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
        private static partial Regex Prefix();

        /// <summary>
        /// The number of the Grafana instance and a token.
        /// </summary>
        [GeneratedRegex(@"^[0-9]+:[!-~]{8,}\z")]
        private static partial Regex Credentials();
    }
}
