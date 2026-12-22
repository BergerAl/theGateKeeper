namespace TheGateKeeper.Server.RiotsApiService
{
    /// <summary>
    /// Sends the Riot API key in the X-Riot-Token header, so it never appears in a URL or a request log.
    /// </summary>
    internal sealed class RiotApiKeyHandler(IRiotApi riotApi) : DelegatingHandler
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
                request.Headers.Add("X-Riot-Token", riotApi.GetCurrentApiKey());
            }
            return base.SendAsync(request, cancellationToken);
        }
    }
}
