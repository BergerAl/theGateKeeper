using System.Text.RegularExpressions;

namespace TheGateKeeper.Server.Logging
{
    /// <summary>
    /// Replaces secrets and private texts that library code puts into messages and exceptions.
    /// </summary>
    internal sealed partial class SecretMasker
    {
        private const string Mask = "***";

        /// <summary>
        /// A shorter value could be part of ordinary words, and masking it would make the log unreadable.
        /// </summary>
        internal const int MinimumLength = 8;

        private readonly string[] _values;

        public SecretMasker(IEnumerable<string?> secrets)
        {
            _values = secrets
                .OfType<string>()
                .SelectMany(Forms)
                .Where(value => value.Length >= MinimumLength)
                .Distinct(StringComparer.Ordinal)
                .OrderByDescending(value => value.Length)
                .ToArray();
        }

        public string Apply(string text)
        {
            foreach (var value in _values)
            {
                text = text.Replace(value, Mask, StringComparison.Ordinal);
            }
            text = JsonWebToken().Replace(text, Mask);
            return MongoDocument().Replace(text, "$1" + Mask);
        }

        /// <summary>
        /// The value itself, how it looks in an address, and the parts of an address that are secret on their own:
        /// the token at the end of the Discord webhook, and the MongoDB host with the domain of its servers.
        /// </summary>
        private static IEnumerable<string> Forms(string secret)
        {
            yield return secret;
            yield return Uri.EscapeDataString(secret);
            yield return Uri.UnescapeDataString(secret);

            if (Uri.TryCreate(secret, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps)
            {
                yield return uri.Segments[^1].Trim('/');
                yield break;
            }

            var host = secret.Split('/', '?')[0];
            if (Uri.CheckHostName(host) == UriHostNameType.Dns && host.Split('.') is { Length: > 3 } labels)
            {
                yield return host;
                yield return string.Join('.', labels[1..]);
            }
        }

        [GeneratedRegex(@"\beyJ[\w-]+\.[\w-]+\.[\w-]*")]
        private static partial Regex JsonWebToken();

        /// <summary>
        /// MongoDB errors repeat stored values, such as usernames and group names, up to the end of the line.
        /// </summary>
        [GeneratedRegex(@"(dup key: |execute command )\{.*")]
        private static partial Regex MongoDocument();
    }
}
