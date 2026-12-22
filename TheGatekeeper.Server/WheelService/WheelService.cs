using MongoDB.Driver;
using TheGateKeeper.Server.InfrastructureService;

namespace TheGateKeeper.Server.WheelService
{
    public interface IWheelService
    {
        Task<List<string>> GetOptionsAsync();
        Task SaveOptionsAsync(List<string> options);
        Task NotifySpinResultAsync(string selectedUser, string result);
        void SetPendingSpinUser(string username);
        string? GetPendingSpinUser();

        /// <summary>
        /// Clears the pending spin if it belongs to the given user. Only one caller can win, so a spin is reported once.
        /// </summary>
        /// <returns>The name of the pending user when the claim succeeded, otherwise null.</returns>
        string? TryClaimPendingSpin(string username);
    }

    public class WheelService : IWheelService
    {
        private readonly IMongoCollection<WheelConfigDaoV1> _collection;
        private readonly IWebPushNotificationService _pushService;
        private readonly ILogger<WheelService> _logger;
        private string? _pendingSpinUser;

        public WheelService(
            IMongoClient mongoClient,
            IWebPushNotificationService pushService,
            ILogger<WheelService> logger)
        {
            _pushService = pushService;
            _logger = logger;
            _collection = mongoClient.GetDatabase("gateKeeper")
                .GetCollection<WheelConfigDaoV1>("wheelConfig");
        }

        public async Task<List<string>> GetOptionsAsync()
        {
            var config = await _collection.Find(_ => true).FirstOrDefaultAsync().ConfigureAwait(false);
            return config?.Options ?? [];
        }

        public async Task SaveOptionsAsync(List<string> options)
        {
            var existing = await _collection.Find(_ => true).FirstOrDefaultAsync().ConfigureAwait(false);
            if (existing == null)
            {
                await _collection.InsertOneAsync(new WheelConfigDaoV1 { Options = options }).ConfigureAwait(false);
            }
            else
            {
                var update = Builders<WheelConfigDaoV1>.Update.Set(d => d.Options, options);
                await _collection.UpdateOneAsync(d => d.Id == existing.Id, update).ConfigureAwait(false);
            }
        }

        public void SetPendingSpinUser(string username) => Volatile.Write(ref _pendingSpinUser, username);

        public string? GetPendingSpinUser() => Volatile.Read(ref _pendingSpinUser);

        public string? TryClaimPendingSpin(string username)
        {
            var pending = Volatile.Read(ref _pendingSpinUser);
            if (pending is null || !string.Equals(pending, username, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            return ReferenceEquals(Interlocked.CompareExchange(ref _pendingSpinUser, null, pending), pending)
                ? pending
                : null;
        }

        public async Task NotifySpinResultAsync(string selectedUser, string result)
        {
            var title = "The Wheel Has Spoken!";
            var body = $"{selectedUser} spun the wheel and landed on {result}!";
            try
            {
                await _pushService.SendNotificationToAllAsync(title, body).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to send wheel spin notification.");
            }
        }
    }
}
