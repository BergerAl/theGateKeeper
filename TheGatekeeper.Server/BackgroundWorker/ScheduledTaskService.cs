using Microsoft.AspNetCore.SignalR;
using MongoDB.Driver;
using System.Text.Json;
using TheGateKeeper.Server.InfrastructureService;
using TheGateKeeper.Server.Logging;
using TheGatekeeper.Contracts;

namespace TheGateKeeper.Server.BackgroundWorker
{
    internal sealed class ScheduledTaskService(ILogger<ScheduledTaskService> logger, IMongoClient client, IHubContext<EventHub> eventHub, DtoMapper mapper, IWebPushNotificationService pushService) : BackgroundService
    {
        private readonly IMongoCollection<PlayerDaoV1> _playersCollection = client.GetDatabase("gateKeeper")
                           .GetCollection<PlayerDaoV1>("players");
        private readonly IMongoCollection<AppConfigurationDaoV1> _appConfiguration = client.GetDatabase("gateKeeper").GetCollection<AppConfigurationDaoV1>("appConfiguration");
        private readonly ILogger<ScheduledTaskService> _logger = logger;
        private readonly IHubContext<EventHub> _eventHub = eventHub;
        private readonly DtoMapper _mapper = mapper;
        private readonly IWebPushNotificationService _pushService = pushService;
        private string? _appConfigJson;

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    _logger.ScheduledRoundStarted();

                    var now = DateTime.UtcNow;
                    var blockedPlayers = await _playersCollection.Find(t =>
                        t.Voting.voteBlockedUntil >= now.AddSeconds(1) && t.Voting.isBlocked)
                        .ToListAsync(stoppingToken);
                    // One message carries the whole list, so it is sent once per round, not once per player.
                    if (blockedPlayers.Count > 0)
                    {
                        try
                        {
                            await _eventHub.Clients.All.SendAsync("ReceiveFrontEndInfo", blockedPlayers.PlayerToFrontEndInfo(_mapper, _logger), stoppingToken);
                        }
                        catch (Exception ex) when (ex is not OperationCanceledException)
                        {
                            _logger.SendingBlockedPlayersFailed(ex);
                        }
                    }

                    var playersToUnblock = await _playersCollection.Find(t =>
                        t.Voting.voteBlockedUntil <= now.AddSeconds(1) && t.Voting.isBlocked)
                        .ToListAsync(stoppingToken);
                    if (playersToUnblock.Count > 0)
                    {
                        try
                        {
                            var names = playersToUnblock.Select(p => p.UserName).ToList();
                            var filter = Builders<PlayerDaoV1>.Filter.In(doc => doc.UserName, names);
                            var update = Builders<PlayerDaoV1>.Update.Set(doc => doc.Voting.isBlocked, false);
                            await _playersCollection.UpdateManyAsync(filter, update, cancellationToken: stoppingToken);
                            await _eventHub.Clients.All.SendAsync("ReceiveFrontEndInfo", playersToUnblock.PlayerToFrontEndInfoUnblocked(), stoppingToken);
                        }
                        catch (Exception ex) when (ex is not OperationCanceledException)
                        {
                            _logger.UnblockingPlayersFailed(ex);
                        }
                    }

                    var appConfig = await _appConfiguration.Find(_ => true).FirstOrDefaultAsync();

                    // Auto-disable voting when the timer expires
                    if (appConfig?.VotingEndsAt != null && appConfig.VotingEndsAt <= now && !appConfig.VotingDisabled)
                    {
                        _logger.VotingTimerExpired();
                        var emptyFilter2 = Builders<AppConfigurationDaoV1>.Filter.Empty;
                        var timerUpdate = Builders<AppConfigurationDaoV1>.Update
                            .Set(doc => doc.VotingDisabled, true)
                            .Set(doc => doc.VotingEndsAt, (DateTime?)null);
                        await _appConfiguration.UpdateOneAsync(emptyFilter2, timerUpdate);
                        await _pushService.SendNotificationToAllAsync("The GateKeeper", "Voting has ended.");
                        appConfig = await _appConfiguration.Find(_ => true).FirstOrDefaultAsync();
                    }

                    if (appConfig != null)
                    {
                        var dto = _mapper.ToDto(appConfig);
                        var configJson = JsonSerializer.Serialize(dto);
                        if (configJson != _appConfigJson)
                        {
                            _appConfigJson = configJson;
                            try
                            {
                                await _eventHub.Clients.All.SendAsync("UpdateConfigurationView", dto);
                            }
                            catch (Exception ex)
                            {
                                _logger.SendingConfigurationFailed(ex);
                            }
                        }
                    }
                    _logger.ScheduledRoundFinished();
                    _logger.EarlierProblemGone();
                    
                }
                catch (OperationCanceledException)
                {
                    _logger.ServiceShuttingDown(nameof(ScheduledTaskService));
                    break;
                }
                catch (Exception ex)
                {
                    _logger.ScheduledRoundFailed(ex);
                }
                
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    _logger.ServiceShuttingDown(nameof(ScheduledTaskService));
                    break;
                }
            }
        }
    }
}
