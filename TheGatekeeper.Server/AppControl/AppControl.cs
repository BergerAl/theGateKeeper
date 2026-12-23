using Microsoft.AspNetCore.SignalR;
using MongoDB.Driver;
using TheGateKeeper.Server.InfrastructureService;
using TheGateKeeper.Server.Logging;
using TheGatekeeper.Contracts;

namespace TheGateKeeper.Server.AppControl
{
    public interface IAppControl
    {
        Task<AppConfigurationDtoV1> GetConfigurationAsync();
        Task UpdateConfigurationAsync(AppConfigurationDtoV1 config);
        Task<GateKeeperInformationDtoV1> GetGateKeeperInformation();
    }

    internal sealed class AppControl : IAppControl
    {
        private readonly ILogger<AppControl> _logger;
        private readonly IMongoCollection<AppConfigurationDaoV1> _appConfiguration;
        private readonly IHubContext<EventHub> _eventHub;
        private readonly DtoMapper _mapper;
        private readonly IMongoCollection<GateKeeperInformationDaoV1> _gateKeeperCollection;
        private readonly IWebPushNotificationService _pushService;

        public AppControl(ILogger<AppControl> logger, IMongoClient mongoClient, IHubContext<EventHub> eventHub, DtoMapper mapper, IWebPushNotificationService pushService)
        {
            _logger = logger;
            _eventHub = eventHub;
            _mapper = mapper;
            _pushService = pushService;
            var database = mongoClient.GetDatabase("gateKeeper");
            _appConfiguration = database.GetCollection<AppConfigurationDaoV1>("appConfiguration");
            _gateKeeperCollection = database.GetCollection<GateKeeperInformationDaoV1>("gateKeeperInfo");
        }

        public async Task<AppConfigurationDtoV1> GetConfigurationAsync()
        {
            var config = await _appConfiguration.Find(_ => true).FirstOrDefaultAsync();
            return _mapper.ToDto(config);
        }

        public async Task<GateKeeperInformationDtoV1> GetGateKeeperInformation()
        {
            var gateKeeperInfo = await _gateKeeperCollection.Find(_ => true).FirstOrDefaultAsync().ConfigureAwait(false);
            return gateKeeperInfo is null
                ? new GateKeeperInformationDtoV1()
                : _mapper.ToDto(gateKeeperInfo);
        }

        public async Task UpdateConfigurationAsync(AppConfigurationDtoV1 appConfigurationDto)
        {
            var existingConfig = await GetConfigurationAsync();

            if (existingConfig is not null)
            {
                var emptyFilter = Builders<AppConfigurationDaoV1>.Filter.Empty;
                var update = Builders<AppConfigurationDaoV1>.Update
                    .Set(doc => doc.DisplayedView, appConfigurationDto.DisplayedView)
                    .Set(doc => doc.VotingDisabled, appConfigurationDto.VotingDisabled)
                    .Set(doc => doc.VotingEndsAt, appConfigurationDto.VotingEndsAt)
                    .Set(doc => doc.VoteBlockCooldownSeconds, appConfigurationDto.VoteBlockCooldownSeconds)
                    .Set(doc => doc.EnabledTabs, appConfigurationDto.EnabledTabs);
                await _appConfiguration.UpdateOneAsync(emptyFilter, update);
                _logger.ConfigurationUpdated();

                // Notify subscribers when voting state changes
                if (existingConfig.VotingDisabled && !appConfigurationDto.VotingDisabled)
                {
                    await _pushService.SendNotificationToAllAsync("The GateKeeper", "Voting has started! Cast your vote now.");
                }
                else if (!existingConfig.VotingDisabled && appConfigurationDto.VotingDisabled)
                {
                    await _pushService.SendNotificationToAllAsync("The GateKeeper", "Voting has ended.");
                }

                try
                {
                    await _eventHub.Clients.All.SendAsync("UpdateConfigurationView", appConfigurationDto);
                }
                catch (Exception ex)
                {
                    _logger.SendingConfigurationFailed(ex);
                }

            }
            else
            {
                await _appConfiguration.InsertOneAsync(_mapper.ToDao(appConfigurationDto));
            }
        }
    }
}
