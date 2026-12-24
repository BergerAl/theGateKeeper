using Microsoft.Extensions.Options;
using MongoDB.Driver;
using TheGateKeeper.Server.Configuration;
using TheGateKeeper.Server.Keycloak;
using TheGateKeeper.Server.Logging;
using WebPush;

namespace TheGateKeeper.Server.InfrastructureService
{
    public interface IWebPushNotificationService
    {
        Task SaveSubscriptionAsync(string userId, string endpoint, string p256dh, string auth);
        Task RemoveSubscriptionAsync(string userId);
        Task SendNotificationToAllAsync(string title, string body, string? icon = null);
        Task SendNotificationToUserAsync(string userId, string title, string body, string? icon = null);
        string GetVapidPublicKey();
    }

    internal sealed class WebPushNotificationService : IWebPushNotificationService
    {
        private readonly IMongoCollection<PushSubscriptionDaoV1> _subscriptions;
        private readonly ILogger<WebPushNotificationService> _logger;
        private readonly IKeycloakAdminClient _keycloak;
        private readonly string _vapidPublicKey;
        private readonly string _vapidPrivateKey;
        private readonly string _vapidSubject;

        public WebPushNotificationService(
            IMongoClient mongoClient,
            ILogger<WebPushNotificationService> logger,
            IOptions<VapidConfig> vapidOptions,
            IKeycloakAdminClient keycloak)
        {
            _logger = logger;
            _keycloak = keycloak;
            var database = mongoClient.GetDatabase("gateKeeper");
            _subscriptions = database.GetCollection<PushSubscriptionDaoV1>("pushSubscriptions");

            var vapid = vapidOptions.Value;
            _vapidPublicKey = vapid.PublicKey;
            _vapidPrivateKey = vapid.PrivateKey;
            _vapidSubject = vapid.Subject;
        }

        public string GetVapidPublicKey() => _vapidPublicKey;

        public async Task SaveSubscriptionAsync(string userId, string endpoint, string p256dh, string auth)
        {
            // One subscription per user — upsert by userId
            var filter = Builders<PushSubscriptionDaoV1>.Filter.Eq(s => s.UserId, userId);
            var replacement = new PushSubscriptionDaoV1
            {
                UserId = userId,
                Endpoint = endpoint,
                P256DH = p256dh,
                Auth = auth,
                CreatedAt = DateTime.UtcNow
            };
            var options = new ReplaceOptions { IsUpsert = true };
            await _subscriptions.ReplaceOneAsync(filter, replacement, options).ConfigureAwait(false);
        }

        public async Task RemoveSubscriptionAsync(string userId)
        {
            var filter = Builders<PushSubscriptionDaoV1>.Filter.Eq(s => s.UserId, userId);
            await _subscriptions.DeleteOneAsync(filter).ConfigureAwait(false);
        }

        public async Task SendNotificationToAllAsync(string title, string body, string? icon = null)
        {
            var enabledUserIds = await GetEnabledKeycloakUserIdsAsync().ConfigureAwait(false);
            var allSubs = await _subscriptions.Find(_ => true).ToListAsync().ConfigureAwait(false);
            var filteredSubs = enabledUserIds is not null
                ? allSubs.Where(s => enabledUserIds.Contains(s.UserId)).ToList()
                : allSubs;
            var tasks = filteredSubs.Select(sub => SendToSubscriptionAsync(sub, title, body, icon));
            await Task.WhenAll(tasks).ConfigureAwait(false);
        }

        /// <summary>
        /// Returns the ids of the enabled Keycloak users, or null when Keycloak cannot be read.
        /// </summary>
        private async Task<HashSet<string>?> GetEnabledKeycloakUserIdsAsync()
        {
            try
            {
                var users = await _keycloak.GetUsersAsync(CancellationToken.None).ConfigureAwait(false);
                return users.Where(u => u.Enabled).Select(u => u.Id).ToHashSet();
            }
            catch (Exception ex)
            {
                _logger.PushRecipientsUnavailable(ex);
                return null;
            }
        }

        public async Task SendNotificationToUserAsync(string userId, string title, string body, string? icon = null)
        {
            var filter = Builders<PushSubscriptionDaoV1>.Filter.Eq(s => s.UserId, userId);
            var sub = await _subscriptions.Find(filter).FirstOrDefaultAsync().ConfigureAwait(false);
            if (sub is null)
            {
                return;
            }
            await SendToSubscriptionAsync(sub, title, body, icon).ConfigureAwait(false);
        }

        private async Task SendToSubscriptionAsync(PushSubscriptionDaoV1 sub, string title, string body, string? icon)
        {
            try
            {
                var webPushClient = new WebPushClient();
                webPushClient.SetVapidDetails(_vapidSubject, _vapidPublicKey, _vapidPrivateKey);

                var subscription = new PushSubscription(sub.Endpoint, sub.P256DH, sub.Auth);
                var payload = System.Text.Json.JsonSerializer.Serialize(new
                {
                    title,
                    body,
                    icon = icon ?? "/images/clown.png"
                });

                await webPushClient.SendNotificationAsync(subscription, payload).ConfigureAwait(false);
            }
            catch (WebPushException ex) when (ex.StatusCode == System.Net.HttpStatusCode.Gone
                                           || ex.StatusCode == System.Net.HttpStatusCode.NotFound)
            {
                // Subscription is no longer valid — attempt cleanup but don't crash if permissions are missing
                _logger.PushSubscriptionExpired(sub.UserId);
                try
                {
                    await RemoveSubscriptionAsync(sub.UserId).ConfigureAwait(false);
                }
                catch (Exception cleanupEx)
                {
                    _logger.PushSubscriptionRemovalFailed(sub.UserId, cleanupEx);
                }
            }
            catch (WebPushException ex)
            {
                // Without the exception: it repeats the answer of the push service.
                _logger.PushRejected(sub.UserId, (int)ex.StatusCode);
            }
            catch (Exception ex)
            {
                _logger.PushFailed(sub.UserId, ex);
            }
        }
    }
}
