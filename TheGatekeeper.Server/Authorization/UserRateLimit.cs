using System.Threading.RateLimiting;

namespace TheGateKeeper.Server.Authorization
{
    /// <summary>
    /// A request limit per signed-in user. All endpoints with this policy share one allowance. The key is the user id
    /// from the verified token, because clients can write anything into X-Forwarded-For.
    /// </summary>
    internal static class UserRateLimit
    {
        public const string PolicyName = "PerUser";
        public const int RequestsPerMinute = 120;

        public static IServiceCollection AddUserRateLimit(this IServiceCollection services)
        {
            return services.AddRateLimiter(options =>
            {
                options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
                options.OnRejected = async (context, cancellationToken) =>
                {
                    if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                    {
                        context.HttpContext.Response.Headers.RetryAfter = ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(System.Globalization.CultureInfo.InvariantCulture);
                    }

                    await context.HttpContext.Response.WriteAsJsonAsync(
                        new { message = "Too many requests. Please wait a minute." }, cancellationToken).ConfigureAwait(false);
                };
                options.AddPolicy(PolicyName, context => RateLimitPartition.GetFixedWindowLimiter(
                    KeycloakClaims.GetSubject(context.User) ?? "",
                    _ => new FixedWindowRateLimiterOptions { PermitLimit = RequestsPerMinute, Window = TimeSpan.FromMinutes(1) }));
            });
        }
    }
}
