using Microsoft.Extensions.Options;
using MongoDB.Driver;
using TheGateKeeper.Server.Configuration;
using TheGateKeeper.Server.Keycloak;
using TheGateKeeper.Server.Logging;
using WebPush;

namespace TheGateKeeper.Server.InfrastructureService
{
    public enum PushClaim
    {
        /// <summary>
        /// The messages of the user go to this browser.
        /// </summary>
        Active,

        /// <summary>
        /// The messages of the user go to another device.
        /// </summary>
        Inactive,

        /// <summary>
        /// The browser is stored for somebody else with other keys. Nothing was changed.
        /// </summary>
        Refused,
    }

    public interface IWebPushNotificationService
    {
        /// <summary>
        /// Makes this browser the one device of the user.
        /// </summary>
        /// <returns>False when the browser is stored for somebody else with other keys. Nothing was changed then.</returns>
        Task<bool> SaveSubscriptionAsync(string userId, string endpoint, string p256dh, string auth);

        /// <summary>
        /// Removes the device of the user if it is this one.
        /// </summary>
        Task RemoveSubscriptionAsync(string userId, string endpoint);

        /// <summary>
        /// For a browser that was subscribed before this user logged in. Its messages no longer go to anybody else. They go
        /// to this user, unless they have subscribed another device.
        /// </summary>
        Task<PushClaim> ClaimSubscriptionAsync(string userId, string endpoint, string p256dh, string auth);
        Task SendNotificationToAllAsync(string title, string body, string? icon = null);

        /// <summary>
        /// Sends to the device this user subscribed last, or to nobody. A refused message is logged and not reported.
        /// </summary>
        /// <param name="url">The path that opens on a tap. Without it a tap opens the app as it is, or the start page.</param>
        Task SendNotificationToUserAsync(string userId, string title, string body, string? icon = null, string? url = null);

        Task<IReadOnlyList<string>> GetSubscribedUserIdsAsync(CancellationToken cancellationToken);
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

        /// <summary>
        /// Browsers change hands one after the other. Otherwise two users who take the same one at once remove each other.
        /// This needs a single backend, which the app has.
        /// </summary>
        private readonly SemaphoreSlim _ownership = new(1);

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

        public async Task<bool> SaveSubscriptionAsync(string userId, string endpoint, string p256dh, string auth)
        {
            await _ownership.WaitAsync().ConfigureAwait(false);
            try
            {
                if (!await TakeFromOthersAsync(userId, endpoint, p256dh, auth).ConfigureAwait(false))
                {
                    return false;
                }
                await StoreAsync(userId, endpoint, p256dh, auth).ConfigureAwait(false);
                return true;
            }
            finally
            {
                _ownership.Release();
            }
        }

        public async Task<PushClaim> ClaimSubscriptionAsync(string userId, string endpoint, string p256dh, string auth)
        {
            await _ownership.WaitAsync().ConfigureAwait(false);
            try
            {
                if (!await TakeFromOthersAsync(userId, endpoint, p256dh, auth).ConfigureAwait(false))
                {
                    return PushClaim.Refused;
                }
                var filter = Builders<PushSubscriptionDaoV1>.Filter.Eq(s => s.UserId, userId);
                var own = await _subscriptions.Find(filter).FirstOrDefaultAsync().ConfigureAwait(false);
                if (own is not null && own.Endpoint != endpoint)
                {
                    return PushClaim.Inactive;
                }
                await StoreAsync(userId, endpoint, p256dh, auth).ConfigureAwait(false);
                return PushClaim.Active;
            }
            finally
            {
                _ownership.Release();
            }
        }

        /// <summary>
        /// A browser has one subscription, whoever is logged in there. Its keys prove that the caller uses that browser.
        /// </summary>
        /// <returns>False when the keys differ from the stored ones.</returns>
        private async Task<bool> TakeFromOthersAsync(string userId, string endpoint, string p256dh, string auth)
        {
            var filter = Builders<PushSubscriptionDaoV1>.Filter;
            var ofOthers = filter.And(filter.Eq(s => s.Endpoint, endpoint), filter.Ne(s => s.UserId, userId));
            var others = await _subscriptions.Find(ofOthers).ToListAsync().ConfigureAwait(false);
            if (others.Any(s => s.P256DH != p256dh || s.Auth != auth))
            {
                return false;
            }
            if (others.Count > 0)
            {
                await _subscriptions.DeleteManyAsync(ofOthers).ConfigureAwait(false);
            }
            return true;
        }

        private Task StoreAsync(string userId, string endpoint, string p256dh, string auth)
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
            return _subscriptions.ReplaceOneAsync(filter, replacement, new ReplaceOptions { IsUpsert = true });
        }

        public async Task RemoveSubscriptionAsync(string userId, string endpoint)
        {
            var filter = Builders<PushSubscriptionDaoV1>.Filter;
            await _subscriptions.DeleteOneAsync(filter.And(filter.Eq(s => s.UserId, userId), filter.Eq(s => s.Endpoint, endpoint))).ConfigureAwait(false);
        }

        public async Task SendNotificationToAllAsync(string title, string body, string? icon = null)
        {
            var enabledUserIds = await GetEnabledKeycloakUserIdsAsync().ConfigureAwait(false);
            var allSubs = await _subscriptions.Find(_ => true).ToListAsync().ConfigureAwait(false);
            var filteredSubs = enabledUserIds is not null
                ? allSubs.Where(s => enabledUserIds.Contains(s.UserId)).ToList()
                : allSubs;
            var tasks = filteredSubs.Select(sub => SendToSubscriptionAsync(sub, title, body, icon, url: null));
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

        public async Task<IReadOnlyList<string>> GetSubscribedUserIdsAsync(CancellationToken cancellationToken)
        {
            var subscriptions = await _subscriptions.Find(Builders<PushSubscriptionDaoV1>.Filter.Empty).ToListAsync(cancellationToken).ConfigureAwait(false);
            return subscriptions.Select(s => s.UserId).ToList();
        }

        public async Task SendNotificationToUserAsync(string userId, string title, string body, string? icon = null, string? url = null)
        {
            var filter = Builders<PushSubscriptionDaoV1>.Filter.Eq(s => s.UserId, userId);
            var sub = await _subscriptions.Find(filter).FirstOrDefaultAsync().ConfigureAwait(false);
            if (sub is null)
            {
                return;
            }
            await SendToSubscriptionAsync(sub, title, body, icon, url).ConfigureAwait(false);
        }

        /// <summary>
        /// The message as public/sw.js of the frontend reads it. Installed apps can still run an older version of that
        /// file, which ignores fields it does not know.
        /// </summary>
        internal static string CreatePayload(string title, string body, string? icon, string? url)
        {
            var message = new Dictionary<string, string> { ["title"] = title, ["body"] = body, ["icon"] = icon ?? "/images/clown.png" };
            if (url is not null)
            {
                message["url"] = url;
            }
            return System.Text.Json.JsonSerializer.Serialize(message);
        }

        private async Task SendToSubscriptionAsync(PushSubscriptionDaoV1 sub, string title, string body, string? icon, string? url)
        {
            try
            {
                var webPushClient = new WebPushClient();
                webPushClient.SetVapidDetails(_vapidSubject, _vapidPublicKey, _vapidPrivateKey);

                var subscription = new PushSubscription(sub.Endpoint, sub.P256DH, sub.Auth);
                await webPushClient.SendNotificationAsync(subscription, CreatePayload(title, body, icon, url)).ConfigureAwait(false);
            }
            catch (WebPushException ex) when (ex.StatusCode == System.Net.HttpStatusCode.Gone
                                           || ex.StatusCode == System.Net.HttpStatusCode.NotFound)
            {
                // Subscription is no longer valid — attempt cleanup but don't crash if permissions are missing
                _logger.PushSubscriptionExpired(sub.UserId);
                try
                {
                    await RemoveSubscriptionAsync(sub.UserId, sub.Endpoint).ConfigureAwait(false);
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
