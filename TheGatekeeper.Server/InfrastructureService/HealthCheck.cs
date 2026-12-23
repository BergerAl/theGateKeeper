using Microsoft.Extensions.Diagnostics.HealthChecks;
using TheGateKeeper.Server.RiotsApiService;

namespace TheGateKeeper.Server.InfrastructureService
{
    /// <summary>
    /// Checks that the Riot API answers with the configured key.
    /// </summary>
    internal sealed class HealthCheck(IHttpClientFactory httpClientFactory) : IHealthCheck
    {
        private const string LolStatusApi = "https://euw1.api.riotgames.com/lol/status/v4/platform-data";

        public async Task<HealthCheckResult> CheckHealthAsync(
            HealthCheckContext context,
            CancellationToken cancellationToken = default)
        {
            try
            {
                var httpClient = httpClientFactory.CreateClient(RiotApiKeyHandler.HttpClientName);
                using var response = await httpClient.GetAsync(LolStatusApi, cancellationToken).ConfigureAwait(false);

                return response.IsSuccessStatusCode
                    ? HealthCheckResult.Healthy("Health check was successful")
                    : HealthCheckResult.Unhealthy($"Riot API returned status code {(int)response.StatusCode}");
            }
            catch (Exception ex)
            {
                return HealthCheckResult.Unhealthy("Riot API is not reachable", ex);
            }
        }
    }
}
