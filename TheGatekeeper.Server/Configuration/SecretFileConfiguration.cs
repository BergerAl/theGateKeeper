namespace TheGateKeeper.Server.Configuration
{
    internal static class SecretFileConfiguration
    {
        /// <summary>
        /// Copies each secret (for example "keycloak_backend_client_secret") to its mapped key
        /// (for example "KeycloakAdmin:ClientSecret"), so options classes can bind it. Same lookup as SecretsHelper:
        /// a value already set under the mapped key wins, then a value under the secret name (docker secrets,
        /// loaded by AddDockerSecrets), then the file ../secrets/&lt;name&gt; for local runs.
        /// Call it after every other configuration source is added.
        /// </summary>
        public static ConfigurationManager AddSecretFiles(this ConfigurationManager configuration)
        {
            ArgumentNullException.ThrowIfNull(configuration);

            string[] directories = [Path.Combine(Directory.GetCurrentDirectory(), "..", "secrets")];

            var values = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
            foreach (var (fileName, key) in SecretsHelper.Secrets)
            {
                if (!string.IsNullOrWhiteSpace(configuration[key]))
                {
                    continue;
                }

                var direct = configuration[fileName];
                if (!string.IsNullOrWhiteSpace(direct))
                {
                    values[key] = direct.Trim();
                    continue;
                }

                var path = directories.Select(d => Path.Combine(d, fileName)).FirstOrDefault(File.Exists);
                if (path is not null)
                {
                    values[key] = File.ReadAllText(path).Trim();
                }
            }

            configuration.AddInMemoryCollection(values);
            return configuration;
        }
    }
}
