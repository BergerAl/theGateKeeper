using Microsoft.Extensions.Options;
using TheGateKeeper.Server.Configuration;

namespace TheGateKeeper.Server.RiotsApiService
{
    /// <summary>
    /// Sends the Riot API key in the X-Riot-Token header, so it never appears in a URL or a request log.
    /// </summary>
    internal sealed class RiotApiKeyHandler(IOptions<RiotConfig> options) : DelegatingHandler
    {
        /// <summary>
        /// Name of the HttpClient that talks to the Riot API.
        /// </summary>
        public const string HttpClientName = "riot";

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            request.Headers.Remove("X-Riot-Token");
            // Only ever send the key to Riot, even if this client is misused for another host.
            if (request.RequestUri is { Scheme: "https" } uri
                && uri.Host.EndsWith(".api.riotgames.com", StringComparison.OrdinalIgnoreCase))
            {
                request.Headers.Add("X-Riot-Token", options.Value.ApiKey);
            }
            return base.SendAsync(request, cancellationToken);
        }
    }
}
