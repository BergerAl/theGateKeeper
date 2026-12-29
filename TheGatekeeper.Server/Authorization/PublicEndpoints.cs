using Microsoft.AspNetCore.Authorization;

namespace TheGateKeeper.Server.Authorization
{
    /// <summary>
    /// The only endpoints that work without a login. Everything else needs a verified token, because the fallback
    /// policy also covers an endpoint that sets no policy of its own. Do not use AllowAnonymous anywhere else.
    /// </summary>
    internal static class PublicEndpoints
    {
        /// <summary>
        /// "METHOD route", or only the route when it is public for every method.
        /// </summary>
        public static readonly IReadOnlySet<string> Routes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "/api/health",
            "/api/health/live",
            "GET /api/AppConfiguration/getConfiguration",
            "GET /api/AppConfiguration/getGateKeeperInfo",
            "GET /api/TheGateKeeper/getCurrentRanks",
            "GET /api/TheGateKeeper/getCurrentVoteStandings",
            "GET /api/TheGateKeeper/getHistory",
            // Everyone on the standings page may vote; a cooldown per player limits it.
            "POST /api/TheGateKeeper/voteForUser",
            "GET /api/wheel/options",
            "GET /api/notifications/vapid-public-key",
            // The live connection sends GateKeeper data to everyone. Private data never goes through it.
            "/backendUpdate",
            "/backendUpdate/negotiate",
            // Mapped in development only.
            "GET /openapi/{documentName}.json",
        };

        /// <summary>
        /// Opens the endpoints on the list. Map every endpoint of the app on the returned group.
        /// </summary>
        public static RouteGroupBuilder MapWithPublicList(this IEndpointRouteBuilder endpoints)
        {
            var group = endpoints.MapGroup("");
            ((IEndpointConventionBuilder)group).Finally(builder =>
            {
                if (builder is RouteEndpointBuilder endpoint && IsPublic(endpoint.RoutePattern.RawText, endpoint.Metadata))
                {
                    endpoint.Metadata.Add(new AllowAnonymousAttribute());
                }
            });
            return group;
        }

        private static bool IsPublic(string? route, IList<object> metadata)
        {
            var path = "/" + route?.Trim('/');
            var methods = metadata.OfType<IHttpMethodMetadata>().LastOrDefault()?.HttpMethods ?? [];
            return Routes.Contains(path)
                || (methods.Count > 0 && methods.All(method => Routes.Contains($"{method} {path}")));
        }
    }
}
