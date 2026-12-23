using MongoDB.Driver;
using TheGateKeeper.Server.InfrastructureService;
using TheGateKeeper.Server.Logging;

namespace TheGateKeeper.Server.WheelService
{
    /// <summary>
    /// The user the admin opened the wheel for, with the options the wheel had at that moment.
    /// The result is checked against these options, so editing the options during a spin does not lose the result.
    /// </summary>
    public sealed record PendingSpin(string User, IReadOnlyList<string> Options);

    public interface IWheelService
    {
        Task<List<string>> GetOptionsAsync();
        Task SaveOptionsAsync(List<string> options);
        Task NotifySpinResultAsync(string selectedUser, string result);
        void SetPendingSpin(string username, IReadOnlyList<string> options);
        PendingSpin? GetPendingSpin();

        /// <summary>
        /// Clears the pending spin if it is still the given one. Only one caller can win, so a spin is reported once.
        /// </summary>
        /// <returns>True when this caller claimed the spin.</returns>
        bool TryClaimPendingSpin(PendingSpin spin);
    }

    internal sealed class WheelService : IWheelService
    {
        private readonly IMongoCollection<WheelConfigDaoV1> _collection;
        private readonly IWebPushNotificationService _pushService;
        private readonly ILogger<WheelService> _logger;
        private PendingSpin? _pendingSpin;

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

        public void SetPendingSpin(string username, IReadOnlyList<string> options) =>
            Volatile.Write(ref _pendingSpin, new PendingSpin(username, options.ToArray()));

        public PendingSpin? GetPendingSpin() => Volatile.Read(ref _pendingSpin);

        public bool TryClaimPendingSpin(PendingSpin spin) =>
            ReferenceEquals(Interlocked.CompareExchange(ref _pendingSpin, null, spin), spin);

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
                _logger.WheelNotificationFailed(ex);
            }
        }
    }
}
