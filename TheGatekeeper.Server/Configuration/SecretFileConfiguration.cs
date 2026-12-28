namespace TheGateKeeper.Server.Configuration
{
    internal static class SecretFileConfiguration
    {
        /// <summary>
        /// Secret name (docker secret and file name in ./secrets) → configuration key the options classes bind.
        /// </summary>
        internal static readonly IReadOnlyDictionary<string, string> SecretKeys = new Dictionary<string, string>
        {
            ["mongoDbConnectionString"] = "MongoDBSettings:ConnectionString",
            ["mongoDbUser"] = "MongoDBSettings:User",
            ["mongoDbPassword"] = "MongoDBSettings:Password",
            ["discordWebhook"] = "Discord:Webhook",
            ["api_key"] = "Riot:ApiKey",
            ["vapid_public_key"] = "Vapid:PublicKey",
            ["vapid_private_key"] = "Vapid:PrivateKey",
            ["vapid_subject"] = "Vapid:Subject",
            ["keycloak_backend_client_secret"] = "KeycloakAdmin:ClientSecret",
            ["grafana_otlp_auth"] = "Grafana:OtlpAuth",
        };

        /// <summary>
        /// Copies each secret (for example "keycloak_backend_client_secret") to its configuration key
        /// (for example "KeycloakAdmin:ClientSecret"), so options classes can bind it.
        /// A value already set under the configuration key wins, then a value under the secret name (docker secrets,
        /// loaded by AddDockerSecrets), then the file ../secrets/&lt;name&gt; for local runs.
        /// Call it after every other configuration source is added.
        /// </summary>
        public static ConfigurationManager AddSecretFiles(this ConfigurationManager configuration)
        {
            ArgumentNullException.ThrowIfNull(configuration);

            var directory = Path.Combine(Directory.GetCurrentDirectory(), "..", "secrets");

            var values = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
            foreach (var (secretName, key) in SecretKeys)
            {
                if (!string.IsNullOrWhiteSpace(configuration[key]))
                {
                    continue;
                }

                var direct = configuration[secretName];
                if (!string.IsNullOrWhiteSpace(direct))
                {
                    values[key] = direct.Trim();
                    continue;
                }

                var path = Path.Combine(directory, secretName);
                if (File.Exists(path))
                {
                    values[key] = File.ReadAllText(path).Trim();
                }
            }

            configuration.AddInMemoryCollection(values);
            return configuration;
        }
    }
}
