using Microsoft.Extensions.Options;
using MongoDB.Driver;
using System.Text;
using System.Text.Json;
using TheGateKeeper.Server.Configuration;
using TheGateKeeper.Server.InfrastructureService;
using TheGateKeeper.Server.Logging;
using TheGateKeeper.Server.RiotsApiService;
using TheGatekeeper.Contracts;

namespace TheGateKeeper.Server.BackgroundWorker
{
    internal sealed class BackgroundWorker : BackgroundService
    {
        private readonly ILogger<BackgroundWorker> _logger;
        private readonly IMongoCollection<PlayerDaoV1> _playersCollection;
        private readonly IMongoCollection<StoredStandingsDaoV1> _standingsCollection;
        private readonly IMongoCollection<GateKeeperInformationDaoV1> _gateKeeperCollection;
        private readonly IMongoCollection<RankTimeLineEntryDaoV1> _historyCollection;
        private readonly HttpClient _httpClient;
        private readonly HttpClient _discordClient;
        private readonly string riotLeagueApi = "https://euw1.api.riotgames.com/lol/league/v4/entries/by-puuid/";
        private readonly string riotIdByNameAndTag = "https://europe.api.riotgames.com/riot/account/v1/accounts/by-riot-id/";
        private readonly string riotSummonerByPuuid = "https://euw1.api.riotgames.com/lol/summoner/v4/summoners/by-puuid/";
        private readonly string riotSpectatorId = "https://euw1.api.riotgames.com/lol/spectator/v5/active-games/by-summoner/";
        private readonly IRiotApi _riotApi;
        private readonly string _webhookUrl;
        private readonly DtoMapper _mapper;
        private readonly IWebPushNotificationService _pushService;
        
        public BackgroundWorker(ILogger<BackgroundWorker> logger, IMongoClient mongoClient, IHttpClientFactory httpClientFactory, IOptions<DiscordConfig> discordOptions, IRiotApi riotApi, DtoMapper mapper, IWebPushNotificationService pushService)
        {
            _logger = logger;
            _mapper = mapper;
            _httpClient = httpClientFactory.CreateClient(RiotApiKeyHandler.HttpClientName);
            _discordClient = httpClientFactory.CreateClient();
            var database = mongoClient.GetDatabase("gateKeeper");
            _playersCollection = database.GetCollection<PlayerDaoV1>("players");
            _standingsCollection = database.GetCollection<StoredStandingsDaoV1>("standings");
            _gateKeeperCollection = database.GetCollection<GateKeeperInformationDaoV1>("gateKeeperInfo");
            _historyCollection = database.GetCollection<RankTimeLineEntryDaoV1>("ranktimeline");
            _riotApi = riotApi;
            _webhookUrl = discordOptions.Value.Webhook;
            _pushService = pushService;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    _logger.CheckingPlayerList();
                    foreach (var item in CurrentPlayerList.ConstUserList())
                    {
                        var filter = Builders<PlayerDaoV1>.Filter.Where(u => u.UserName == item.Name && u.Tag == item.Tag);
                        if (await _playersCollection.CountDocumentsAsync(filter, cancellationToken: stoppingToken) == 0)
                        {
                            _logger.AddingPlayer(item.Name, item.Tag);
                            await AddNewDataBaseEntry(item.Name, item.Tag, stoppingToken);
                        }
                    }
                    var players = await _playersCollection.Find(_ => true).ToListAsync(stoppingToken);
                    foreach (var player in players)
                    {
                        // One failing player must not stop the update of all following players. An HttpClient
                        // timeout is a TaskCanceledException too, so only a shutdown may end the round here.
                        try
                        {
                            await UpdatePlayerAsync(player, stoppingToken);
                        }
                        catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
                        {
                            _logger.PlayerUpdateFailed(player.UserName, ex);
                        }
                    }
                    await NotifyDiscordGateKeeperPlaying(stoppingToken);
                    var updatedStandings = await _playersCollection.GetAllRanksFromCollection(_mapper, _logger).ConfigureAwait(false);
                    await CompareStandings(updatedStandings.ToList().FrontEndInfoListToStandings().ToList(), stoppingToken).ConfigureAwait(false);

                    _logger.BackgroundRoundFinished();
                    _logger.EarlierProblemGone();

                }
                catch (TaskCanceledException ex)
                {
                    _logger.HttpRequestCanceled(ex);
                }
                catch (OperationCanceledException)
                {
                    _logger.DataFetchCanceled();
                }
                catch (HttpRequestException ex)
                {
                    _logger.RiotRequestFailed(ex);
                }
                catch (MongoException ex)
                {
                    _logger.DatabaseWriteFailed(ex);
                }
                catch (Exception ex)
                {
                    _logger.BackgroundRoundFailed(ex);
                }

                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    _logger.ServiceShuttingDown(nameof(BackgroundWorker));
                    break;
                }
            }
        }

        private async Task UpdatePlayerAsync(PlayerDaoV1 player, CancellationToken stoppingToken)
        {
            // Blank, not only null: a failed summoner lookup stores an empty puuid, so the account puuid comes first.
            var puuid = new[] { player.Account?.puuid, player.Summoner?.puuid }.FirstOrDefault(p => !string.IsNullOrWhiteSpace(p));
            if (string.IsNullOrWhiteSpace(puuid))
            {
                _logger.PlayerWithoutPuuid(player.UserName);
                return;
            }

            var leagueEntries = await GetLeagueEntryListDto(puuid, stoppingToken);
            if (leagueEntries.Count == 0)
            {
                return;
            }

            _logger.UpdatingEntries(player.UserName);
            var filter = Builders<PlayerDaoV1>.Filter.Where(u => u.UserName == player.UserName && u.Tag == player.Tag);
            var update = Builders<PlayerDaoV1>.Update.Set(m => m.LeagueEntries, leagueEntries);
            await _playersCollection.UpdateOneAsync(filter, update, cancellationToken: stoppingToken);

            // The rank time line only tracks solo queue; players with only flex games have none.
            var soloQueue = leagueEntries.FirstOrDefault(x => x.queueType == "RANKED_SOLO_5x5");
            if (soloQueue is null)
            {
                return;
            }

            var combinedPoints = GetCombinedPoints(soloQueue.tier, soloQueue.rank, soloQueue.leaguePoints);
            var rankTimeLine = new RankTimeLineDaoV1()
            {
                DateTime = DateTime.UtcNow,
                CombinedPoints = combinedPoints,
            };

            var historyFilter = Builders<RankTimeLineEntryDaoV1>.Filter.Where(u => u.UserName == player.UserName);
            var historyEntry = await _historyCollection.Find(historyFilter).FirstOrDefaultAsync(stoppingToken);
            if (historyEntry == null)
            {
                await _historyCollection.InsertOneAsync(new RankTimeLineEntryDaoV1
                {
                    UserName = player.UserName,
                    RankTimeLine = [rankTimeLine]
                }, cancellationToken: stoppingToken);
                return;
            }

            var lastEntry = historyEntry.RankTimeLine.LastOrDefault();
            if (lastEntry is null || lastEntry.CombinedPoints != combinedPoints || lastEntry.DateTime.Date != DateTime.UtcNow.Date)
            {
                _logger.UpdatingRankTimeLine(player.UserName);
                var historyUpdate = Builders<RankTimeLineEntryDaoV1>.Update.AddToSet(entry => entry.RankTimeLine, rankTimeLine);
                await _historyCollection.UpdateOneAsync(historyFilter, historyUpdate, cancellationToken: stoppingToken);
            }
        }

        private async Task AddNewDataBaseEntry(string userName, string tag, CancellationToken stoppingToken)
        {
            var accountDto = await GetAccountDto(userName, tag, stoppingToken);
            if (string.IsNullOrWhiteSpace(accountDto.puuid))
            {
                // Retried in the next round instead of storing a player without an account.
                _logger.RiotAccountNotFound(userName, tag);
                return;
            }
            var summonerDto = await GetSummonerDto(accountDto.puuid, stoppingToken);
            // The league endpoint is keyed by puuid; the summoner id is deprecated by Riot.
            var LeagueEntryList = await GetLeagueEntryListDto(accountDto.puuid, stoppingToken);
            await _playersCollection.InsertOneAsync(new PlayerDaoV1() { 
                UserName = userName, 
                Tag = tag, 
                Account = accountDto, 
                Summoner = summonerDto, 
                Voting = new VotingDaoV1() { voteBlockedUntil = DateTime.UtcNow, isBlocked = false, countAmount = 0 },
                LeagueEntries = LeagueEntryList 
            }).ConfigureAwait(false);
        }

        // This method updates the puuid for a player in the database. It was used after the api key changed to another class
        private async Task UpdatePuuidForPlayerAsync(string userName, string tag, CancellationToken stoppingToken)
        {
            // Fetch latest account and summoner data
            var accountDto = await GetAccountDto(userName, tag, stoppingToken);
            var summonerDto = await GetSummonerDto(accountDto.puuid, stoppingToken);

            // Build filter for the player
            var filter = Builders<PlayerDaoV1>.Filter.Where(u => u.UserName == userName && u.Tag == tag);

            // Build update for puuid in Account and Summoner
            var update = Builders<PlayerDaoV1>.Update
                .Set(p => p.Account.puuid, accountDto.puuid)
                .Set(p => p.Summoner.puuid, summonerDto.puuid);

            // Update the document in the collection
            await _playersCollection.UpdateOneAsync(filter, update);
        }

        private async Task<AccountDtoV1> GetAccountDto(string userName, string tag, CancellationToken stoppingToken)
        {
            try
            {
                var url = $"{riotIdByNameAndTag}{Uri.EscapeDataString(userName)}/{Uri.EscapeDataString(tag)}";
                var response = await _httpClient.GetAsync(url, stoppingToken);
                if (!response.IsSuccessStatusCode)
                {
                    var errorResponse = await response.Content.ReadFromJsonAsync<RiotErrorCodeDtoV1>();
                    _logger.RiotLookupRejected("account", (int)response.StatusCode, errorResponse?.Status?.message);
                    return new AccountDtoV1();
                }
                return await response.Content.ReadFromJsonAsync<AccountDtoV1>().ConfigureAwait(false) ?? new AccountDtoV1();
            }
            catch (Exception e)
            {
                _logger.RiotLookupFailed("account", e);
                return new AccountDtoV1();
            }
        }

        private async Task<SummonerDtoV1> GetSummonerDto(string puuid, CancellationToken stoppingToken)
        {
            try
            {

                var url = $"{riotSummonerByPuuid}{puuid}";
                var response = await _httpClient.GetAsync(url, stoppingToken);
                if (!response.IsSuccessStatusCode)
                {
                    var errorResponse = await response.Content.ReadFromJsonAsync<RiotErrorCodeDtoV1>();
                    _logger.RiotLookupRejected("summoner", (int)response.StatusCode, errorResponse?.Status?.message);
                    return new SummonerDtoV1();
                }
                return await response.Content.ReadFromJsonAsync<SummonerDtoV1>().ConfigureAwait(false) ?? new SummonerDtoV1();
            }
            catch (Exception e)
            {
                _logger.RiotLookupFailed("summoner", e);
                return new SummonerDtoV1();
            }
        }

        private async Task<List<LeagueEntryDtoV1>> GetLeagueEntryListDto(string id, CancellationToken stoppingToken)
        {
            try
            {
                var url = $"{riotLeagueApi}{id}";
                var response = await _httpClient.GetAsync(url, stoppingToken);
                if (!response.IsSuccessStatusCode)
                {
                    return []; // Return an empty list instead of null
                }
                var content = await response.Content.ReadFromJsonAsync<LeagueEntryDtoV1[]>().ConfigureAwait(false);
                return content?.ToList() ?? []; // Handle potential null content
            }
            catch (Exception e)
            {
                _logger.RiotLookupFailed("league", e);
                throw;
            }
        }

        private async Task CompareStandings(List<StandingsDtoV1> newStandings, CancellationToken stoppingToken)
        {
            try
            {
                var oldStandings = await TryGetStandings().ConfigureAwait(false);
                await InsertStandingsTable(newStandings).ConfigureAwait(false);
                if (oldStandings.Count() != newStandings.Count())
                {
                    _logger.StandingsCountChanged();
                    return;
                }

                var swaps = new List<(int OriginalIndex, int NewIndex, StandingsDtoV1 Item)>();

                // Check each item in the original list
                for (int i = 0; i < oldStandings.Count(); i++)
                {
                    var currentItem = oldStandings[i];
                    int newIndex = newStandings.FindIndex(x => x.name.Equals(currentItem.name));
                    if (newIndex != i && newIndex != -1)
                    {
                        swaps.Add((i, newIndex, currentItem));
                    }
                }

                if (swaps.Count > 0)
                {
                    _logger.PlayerMoved(swaps[0].Item.name, swaps[0].OriginalIndex, swaps[0].NewIndex);
                    await NotifyDiscord(swaps, stoppingToken).ConfigureAwait(false);
                }
            }
            catch (Exception e)
            {
                _logger.StandingsComparisonFailed(e);
                throw;
            }
        }
        private async Task InsertStandingsTable(List<StandingsDtoV1> newStandings)
        {
            var filter = Builders<StoredStandingsDaoV1>.Filter.Empty;
            var sort = Builders<StoredStandingsDaoV1>.Sort.Ascending(x => x.Id);
            var update = Builders<StoredStandingsDaoV1>.Update.Set(x => x.Standings, newStandings);

            var options = new FindOneAndUpdateOptions<StoredStandingsDaoV1>
            {
                Sort = sort
            };
            var result = await _standingsCollection.FindOneAndUpdateAsync(filter, update, options);
            if (result is null)
            {
                await _standingsCollection.InsertOneAsync(new StoredStandingsDaoV1() { Id = "standingstable", Standings = newStandings });
            }
        }

        private async Task<List<StandingsDtoV1>> TryGetStandings()
        {
            try
            {
                var standingsObject =  await _standingsCollection.Find(_ => true).FirstAsync();
                return standingsObject.Standings;
            }
            catch (Exception e)
            {
                _logger.StandingsReadFailed(e);
                throw;
            }
        }

        private async Task NotifyDiscord(List<(int OriginalIndex, int NewIndex, StandingsDtoV1 Item)> swappedPlayers, CancellationToken stoppingToken)
        {
#if !DEBUG
            if (string.IsNullOrWhiteSpace(_webhookUrl))
            {
                // No webhook configured: Discord messages are off.
                return;
            }

            var returnMessage = "";
            foreach (var (OriginalIndex, NewIndex, Item) in swappedPlayers)
            {
                returnMessage += $"{Item.name} moved to new position {NewIndex + 1} \n";
            }
            var payload = new
            {
                content = $"There was a change to the gate keeper rankings.\n{returnMessage}",
                username = "The Gate Keeper"
            };

            var json = JsonSerializer.Serialize(payload);
            var contentData = new StringContent(json, Encoding.UTF8, "application/json");

            await _discordClient.PostAsync(_webhookUrl, contentData, stoppingToken);
#else
            await Task.CompletedTask;
#endif
        }

        private async Task NotifyDiscordGateKeeperPlaying(CancellationToken stoppingToken)
        {
#if !DEBUG
            try
            {
                var emptyFilter = Builders<GateKeeperInformationDaoV1>.Filter.Empty;
                var gateKeeperInfo = await _gateKeeperCollection.Find(_ => true).FirstOrDefaultAsync(stoppingToken);
                if (gateKeeperInfo is null || string.IsNullOrWhiteSpace(gateKeeperInfo.Name))
                {
                    // No gatekeeper chosen yet.
                    return;
                }
                var gateKeeper = await _playersCollection.Find(x => x.UserName == gateKeeperInfo.Name).FirstOrDefaultAsync(stoppingToken);
                if (string.IsNullOrWhiteSpace(gateKeeper?.Account?.puuid))
                {
                    _logger.UnknownGateKeeper(gateKeeperInfo.Name);
                    return;
                }
                var url = $"{riotSpectatorId}{gateKeeper.Account.puuid}";
                var response = await _httpClient.GetAsync(url, stoppingToken);
                if (!response.IsSuccessStatusCode)
                {
                    var update = Builders<GateKeeperInformationDaoV1>.Update.Set(doc => doc.GameId, 0);
                    await _gateKeeperCollection.UpdateOneAsync(emptyFilter, update);
                    return;
                }
                var spectatorDto = await response.Content.ReadFromJsonAsync<SpectatorDtoV1>().ConfigureAwait(false);
                if (gateKeeperInfo.GameId == spectatorDto?.gameId || spectatorDto?.gameMode != "NORMAL")
                {
                    return;
                }

                var newUpdate = Builders<GateKeeperInformationDaoV1>.Update.Set(doc => doc.GameId, spectatorDto?.gameId ?? 0);
                await _gateKeeperCollection.UpdateOneAsync(emptyFilter, newUpdate);

                if (string.IsNullOrWhiteSpace(_webhookUrl))
                {
                    return;
                }

                var payload = new
                {
                    content = $"The Gate Keeper is actual live in a game and need support by @everyone",
                    username = "The Gate Keeper"
                };

                var json = JsonSerializer.Serialize(payload);
                var contentData = new StringContent(json, Encoding.UTF8, "application/json");

                await _discordClient.PostAsync(_webhookUrl, contentData, stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                // Logged only: a failing notification (a timeout included) must not skip the standings comparison that follows.
                _logger.DiscordMessageFailed(ex);
            }
#else
            await Task.CompletedTask;
#endif
        }

        private static int GetCombinedPoints(string tier, string rank, int leaguePoints)
        {
            var tierPoints = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
            {
                { "BRONZE", 400 },
                { "SILVER", 800 },
                { "GOLD", 1200 },
                { "PLATINUM", 1600 },
                { "EMERALD", 2000 },
                { "DIAMOND", 2400 },
                { "MASTER", 2800 },
                { "GRANDMASTER", 3200 },
                { "CHALLENGER", 3600 }
            };

            var rankPoints = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
            {
                { "IV", 0 },
                { "III", 100 },
                { "II", 200 },
                { "I", 300 }
            };

            int total = 0;
            if (tierPoints.TryGetValue(tier, out var tPoints))
            {
                total += tPoints;
            }
            if (rankPoints.TryGetValue(rank, out var rPoints))
            {
                total += rPoints;
            }

            total += leaguePoints;
            return total;
        }
    }
}
