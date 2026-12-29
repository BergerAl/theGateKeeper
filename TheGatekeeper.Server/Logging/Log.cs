namespace TheGateKeeper.Server.Logging
{
    /// <summary>
    /// Log messages as <see cref="LoggerMessage.Define(LogLevel, EventId, string)"/> delegates (CA1848).
    /// Event ID ranges: 1-99 startup and seeding, 1000-1099 background worker, 1100-1199 scheduled tasks,
    /// 1200-1299 Keycloak, 1300-1399 voting, 1400-1499 web push, 1500-1599 match watcher,
    /// 1600-1699 app configuration, 1700-1799 standings and history, 1800-1899 wheel,
    /// 1900-1999 groups, 2000-2099 recipes, 2100-2199 places, 2200-2299 feedback.
    /// From Information up, log ids only: no Keycloak usernames, no text a user typed, no addresses. The names of the
    /// players in the public standings are fine. Routine messages of a worker round are Debug.
    /// </summary>
    internal static class Log
    {
        // Item seeding 10-19
        private static readonly Action<ILogger, Exception?> s_itemSeedStarted =
            LoggerMessage.Define(LogLevel.Information, new EventId(10, nameof(ItemSeedStarted)), "Starting the item seed");
        private static readonly Action<ILogger, Exception?> s_itemSeedCompleted =
            LoggerMessage.Define(LogLevel.Information, new EventId(11, nameof(ItemSeedCompleted)), "Item seed completed");
        private static readonly Action<ILogger, Exception?> s_itemSeedFailed =
            LoggerMessage.Define(LogLevel.Error, new EventId(12, nameof(ItemSeedFailed)), "Item seed failed");
        private static readonly Action<ILogger, long, Exception?> s_itemSeedSkipped =
            LoggerMessage.Define<long>(LogLevel.Information, new EventId(13, nameof(ItemSeedSkipped)), "Items collection already holds {Count} items, skipping the seed");
        private static readonly Action<ILogger, Exception?> s_noItemsToSeed =
            LoggerMessage.Define(LogLevel.Warning, new EventId(14, nameof(NoItemsToSeed)), "No items to seed");
        private static readonly Action<ILogger, int, Exception?> s_itemsSeeded =
            LoggerMessage.Define<int>(LogLevel.Information, new EventId(15, nameof(ItemsSeeded)), "Seeded {Count} items into the database");

        public static void ItemSeedStarted(this ILogger logger) => s_itemSeedStarted(logger, null);
        public static void ItemSeedCompleted(this ILogger logger) => s_itemSeedCompleted(logger, null);
        public static void ItemSeedFailed(this ILogger logger, Exception ex) => s_itemSeedFailed(logger, ex);
        public static void ItemSeedSkipped(this ILogger logger, long count) => s_itemSeedSkipped(logger, count, null);
        public static void NoItemsToSeed(this ILogger logger) => s_noItemsToSeed(logger, null);
        public static void ItemsSeeded(this ILogger logger, int count) => s_itemsSeeded(logger, count, null);

        // Match watcher 1500-1599
        private static readonly Action<ILogger, Exception?> s_matchWatcherRoundStarted =
            LoggerMessage.Define(LogLevel.Debug, new EventId(1500, nameof(MatchWatcherRoundStarted)), "Match watcher round started");
        private const string MatchIdsRequestRejectedMessage = "Fetching the match IDs of {UserName} failed with status {StatusCode}";
        private static readonly Action<ILogger, string, int, Exception?> s_matchIdsRequestRejected =
            LoggerMessage.Define<string, int>(LogLevel.Error, new EventId(1501, nameof(MatchIdsRequestRejected)), MatchIdsRequestRejectedMessage);
        private static readonly Action<ILogger, string, int, Exception?> s_matchIdsRequestLimited =
            LoggerMessage.Define<string, int>(LogLevel.Warning, new EventId(1501, nameof(MatchIdsRequestRejected)), MatchIdsRequestRejectedMessage);
        private static readonly Action<ILogger, string, int, Exception?> s_playerMatchCount =
            LoggerMessage.Define<string, int>(LogLevel.Debug, new EventId(1502, nameof(PlayerMatchCount)), "Player {UserName} has {Count} matches");
        private static readonly Action<ILogger, string, Exception?> s_playerHasNoMatches =
            LoggerMessage.Define<string>(LogLevel.Debug, new EventId(1503, nameof(PlayerHasNoMatches)), "Player {UserName} has no matches");
        private static readonly Action<ILogger, string, Exception?> s_playerMatchesFailed =
            LoggerMessage.Define<string>(LogLevel.Error, new EventId(1504, nameof(PlayerMatchesFailed)), "Processing the matches of {UserName} failed");
        private static readonly Action<ILogger, Exception?> s_matchWatcherRoundFinished =
            LoggerMessage.Define(LogLevel.Debug, new EventId(1505, nameof(MatchWatcherRoundFinished)), "Match watcher round finished");
        private static readonly Action<ILogger, Exception?> s_matchWatcherRoundFailed =
            LoggerMessage.Define(LogLevel.Error, new EventId(1506, nameof(MatchWatcherRoundFailed)), "Match watcher round failed");
        private static readonly Action<ILogger, string, string, Exception?> s_matchAlreadyStored =
            LoggerMessage.Define<string, string>(LogLevel.Debug, new EventId(1507, nameof(MatchAlreadyStored)), "Match {MatchId} is already the stored last match of {UserName}");
        private static readonly Action<ILogger, string, int, Exception?> s_matchDetailsRequestRejected =
            LoggerMessage.Define<string, int>(LogLevel.Error, new EventId(1508, nameof(MatchDetailsRequestRejected)), "Fetching the details of match {MatchId} failed with status {StatusCode}");
        private static readonly Action<ILogger, string, Exception?> s_matchWithoutParticipants =
            LoggerMessage.Define<string>(LogLevel.Warning, new EventId(1509, nameof(MatchWithoutParticipants)), "Match {MatchId} has no participant data");
        private static readonly Action<ILogger, string, int, Exception?> s_shortMatchSkipped =
            LoggerMessage.Define<string, int>(LogLevel.Debug, new EventId(1510, nameof(ShortMatchSkipped)), "Match {MatchId} lasted {DurationSeconds}s, under 5 minutes, skipping");
        private static readonly Action<ILogger, string, string, Exception?> s_playerNotInMatch =
            LoggerMessage.Define<string, string>(LogLevel.Warning, new EventId(1511, nameof(PlayerNotInMatch)), "Player {UserName} not found in match {MatchId}");
        private static readonly Action<ILogger, string, string, string, string, bool, Exception?> s_matchStored =
            LoggerMessage.Define<string, string, string, string, bool>(LogLevel.Information, new EventId(1512, nameof(MatchStored)),
                "Stored match {MatchId} of {UserName}: {Champion} {Kda}, win: {Win}");
        private static readonly Action<ILogger, Exception?> s_discordWebhookMissing =
            LoggerMessage.Define(LogLevel.Warning, new EventId(1513, nameof(DiscordWebhookMissing)), "Discord webhook URL is not configured");
        private static readonly Action<ILogger, string, string, Exception?> s_discordNotificationSent =
            LoggerMessage.Define<string, string>(LogLevel.Information, new EventId(1514, nameof(DiscordNotificationSent)), "Discord {Kind} notification sent for {UserName}");
        private static readonly Action<ILogger, int, Exception?> s_discordNotificationRejected =
            LoggerMessage.Define<int>(LogLevel.Warning, new EventId(1515, nameof(DiscordNotificationRejected)), "Discord rejected the notification with status {StatusCode}");
        private static readonly Action<ILogger, int, Exception?> s_trackedItemMissing =
            LoggerMessage.Define<int>(LogLevel.Error, new EventId(1516, nameof(TrackedItemMissing)), "Tracked item {ItemId} does not exist in the items collection");

        public static void MatchWatcherRoundStarted(this ILogger logger) => s_matchWatcherRoundStarted(logger, null);
        /// <summary>Only a warning when Riot's rate limit is reached (429), because the next round tries again.</summary>
        public static void MatchIdsRequestRejected(this ILogger logger, string userName, int statusCode) =>
            (statusCode == StatusCodes.Status429TooManyRequests ? s_matchIdsRequestLimited : s_matchIdsRequestRejected)(logger, userName, statusCode, null);
        public static void PlayerMatchCount(this ILogger logger, string userName, int count) => s_playerMatchCount(logger, userName, count, null);
        public static void PlayerHasNoMatches(this ILogger logger, string userName) => s_playerHasNoMatches(logger, userName, null);
        public static void PlayerMatchesFailed(this ILogger logger, string userName, Exception ex) => s_playerMatchesFailed(logger, userName, ex);
        public static void MatchWatcherRoundFinished(this ILogger logger) => s_matchWatcherRoundFinished(logger, null);
        public static void MatchWatcherRoundFailed(this ILogger logger, Exception ex) => s_matchWatcherRoundFailed(logger, ex);
        public static void MatchAlreadyStored(this ILogger logger, string matchId, string userName) => s_matchAlreadyStored(logger, matchId, userName, null);
        public static void MatchDetailsRequestRejected(this ILogger logger, string matchId, int statusCode) => s_matchDetailsRequestRejected(logger, matchId, statusCode, null);
        public static void MatchWithoutParticipants(this ILogger logger, string matchId) => s_matchWithoutParticipants(logger, matchId, null);
        public static void ShortMatchSkipped(this ILogger logger, string matchId, int durationSeconds) => s_shortMatchSkipped(logger, matchId, durationSeconds, null);
        public static void PlayerNotInMatch(this ILogger logger, string userName, string matchId) => s_playerNotInMatch(logger, userName, matchId, null);
        public static void MatchStored(this ILogger logger, string matchId, string userName, string champion, string kda, bool win) => s_matchStored(logger, matchId, userName, champion, kda, win, null);
        public static void DiscordWebhookMissing(this ILogger logger) => s_discordWebhookMissing(logger, null);
        public static void DiscordNotificationSent(this ILogger logger, string kind, string userName) => s_discordNotificationSent(logger, kind, userName, null);
        public static void DiscordNotificationRejected(this ILogger logger, int statusCode) => s_discordNotificationRejected(logger, statusCode, null);
        public static void TrackedItemMissing(this ILogger logger, int itemId) => s_trackedItemMissing(logger, itemId, null);

        // App configuration 1600-1699
        private static readonly Action<ILogger, Exception?> s_configurationUpdated =
            LoggerMessage.Define(LogLevel.Information, new EventId(1600, nameof(ConfigurationUpdated)), "App configuration updated");

        public static void ConfigurationUpdated(this ILogger logger) => s_configurationUpdated(logger, null);

        // Standings and history 1700-1799
        private static readonly Action<ILogger, Exception?> s_ranksReadFailed =
            LoggerMessage.Define(LogLevel.Error, new EventId(1700, nameof(RanksReadFailed)), "Reading the players for the standings failed");
        private static readonly Action<ILogger, string, Exception?> s_noHistoryFound =
            LoggerMessage.Define<string>(LogLevel.Debug, new EventId(1701, nameof(NoHistoryFound)), "No rank history found for {UserName}");
        private static readonly Action<ILogger, string, Exception?> s_noSoloQueueEntry =
            LoggerMessage.Define<string>(LogLevel.Debug, new EventId(1702, nameof(NoSoloQueueEntry)), "No RANKED_SOLO_5x5 entry found for {UserName}");
        private static readonly Action<ILogger, Exception?> s_standingsMappingFailed =
            LoggerMessage.Define(LogLevel.Error, new EventId(1703, nameof(StandingsMappingFailed)), "Mapping the players to standings failed");

        public static void RanksReadFailed(this ILogger logger, Exception ex) => s_ranksReadFailed(logger, ex);
        public static void NoHistoryFound(this ILogger logger, string userName) => s_noHistoryFound(logger, userName, null);
        public static void NoSoloQueueEntry(this ILogger logger, string userName) => s_noSoloQueueEntry(logger, userName, null);
        public static void StandingsMappingFailed(this ILogger logger, Exception ex) => s_standingsMappingFailed(logger, ex);

        // Wheel 1800-1899
        private static readonly Action<ILogger, Exception?> s_wheelNotificationFailed =
            LoggerMessage.Define(LogLevel.Error, new EventId(1800, nameof(WheelNotificationFailed)), "Sending the wheel spin notification failed");

        public static void WheelNotificationFailed(this ILogger logger, Exception ex) => s_wheelNotificationFailed(logger, ex);
        // Startup 1-99
        private static readonly Action<ILogger, Exception?> s_startupStarted =
            LoggerMessage.Define(LogLevel.Information, new EventId(1, nameof(StartupStarted)), "Starting startup task");
        private static readonly Action<ILogger, Exception?> s_startupCompleted =
            LoggerMessage.Define(LogLevel.Information, new EventId(2, nameof(StartupCompleted)), "Startup task completed");
        private static readonly Action<ILogger, Exception?> s_startupFailed =
            LoggerMessage.Define(LogLevel.Error, new EventId(3, nameof(StartupFailed)), "Startup task failed");
        private static readonly Action<ILogger, string, Exception?> s_uniqueIndexFailed =
            LoggerMessage.Define<string>(LogLevel.Error, new EventId(4, nameof(UniqueIndexFailed)),
                "Could not create the unique index on {Collection}.Username. Remove duplicate usernames.");
        private static readonly Action<ILogger, string, string, Exception?> s_indexFailed =
            LoggerMessage.Define<string, string>(LogLevel.Error, new EventId(5, nameof(IndexFailed)), "Could not create the index {Index} on {Collection}");

        public static void StartupStarted(this ILogger logger) => s_startupStarted(logger, null);
        public static void StartupCompleted(this ILogger logger) => s_startupCompleted(logger, null);
        public static void StartupFailed(this ILogger logger, Exception ex) => s_startupFailed(logger, ex);
        public static void UniqueIndexFailed(this ILogger logger, string collection, Exception ex) => s_uniqueIndexFailed(logger, collection, ex);
        public static void IndexFailed(this ILogger logger, string index, string collection, Exception ex) => s_indexFailed(logger, index, collection, ex);

        // Background worker 1000-1099
        private static readonly Action<ILogger, Exception?> s_checkingPlayerList =
            LoggerMessage.Define(LogLevel.Debug, new EventId(1000, nameof(CheckingPlayerList)), "Checking whether the player list changed");
        private static readonly Action<ILogger, string, string, Exception?> s_addingPlayer =
            LoggerMessage.Define<string, string>(LogLevel.Debug, new EventId(1001, nameof(AddingPlayer)), "Adding new player {UserName} #{Tag} to the database");
        private static readonly Action<ILogger, string, Exception?> s_playerUpdateFailed =
            LoggerMessage.Define<string>(LogLevel.Error, new EventId(1002, nameof(PlayerUpdateFailed)), "Updating player {UserName} failed");
        private static readonly Action<ILogger, Exception?> s_backgroundRoundFinished =
            LoggerMessage.Define(LogLevel.Debug, new EventId(1003, nameof(BackgroundRoundFinished)), "Background worker round finished");
        private static readonly Action<ILogger, Exception?> s_httpRequestCanceled =
            LoggerMessage.Define(LogLevel.Warning, new EventId(1004, nameof(HttpRequestCanceled)), "HTTP request timed out or was canceled");
        private static readonly Action<ILogger, Exception?> s_dataFetchCanceled =
            LoggerMessage.Define(LogLevel.Warning, new EventId(1005, nameof(DataFetchCanceled)), "Data fetch operation canceled");
        private static readonly Action<ILogger, Exception?> s_riotRequestFailed =
            LoggerMessage.Define(LogLevel.Error, new EventId(1006, nameof(RiotRequestFailed)), "Error fetching data from the Riot API");
        private static readonly Action<ILogger, Exception?> s_databaseWriteFailed =
            LoggerMessage.Define(LogLevel.Error, new EventId(1007, nameof(DatabaseWriteFailed)), "Error saving data to MongoDB");
        private static readonly Action<ILogger, Exception?> s_backgroundRoundFailed =
            LoggerMessage.Define(LogLevel.Error, new EventId(1008, nameof(BackgroundRoundFailed)), "Unexpected error in the background worker");
        private static readonly Action<ILogger, string, Exception?> s_serviceShuttingDown =
            LoggerMessage.Define<string>(LogLevel.Information, new EventId(1009, nameof(ServiceShuttingDown)), "{Service} is shutting down");
        private static readonly Action<ILogger, string, Exception?> s_playerWithoutPuuid =
            LoggerMessage.Define<string>(LogLevel.Warning, new EventId(1010, nameof(PlayerWithoutPuuid)), "Player {UserName} has no puuid, skipping");
        private static readonly Action<ILogger, string, Exception?> s_updatingEntries =
            LoggerMessage.Define<string>(LogLevel.Debug, new EventId(1011, nameof(UpdatingEntries)), "Updating entries for {UserName}");
        private static readonly Action<ILogger, string, Exception?> s_updatingRankTimeLine =
            LoggerMessage.Define<string>(LogLevel.Debug, new EventId(1012, nameof(UpdatingRankTimeLine)), "Updating rank time line entries for {UserName}");
        private static readonly Action<ILogger, string, string, Exception?> s_riotAccountNotFound =
            LoggerMessage.Define<string, string>(LogLevel.Warning, new EventId(1013, nameof(RiotAccountNotFound)), "Riot account {UserName} #{Tag} not found, not adding the player");
        private static readonly Action<ILogger, string, int, string?, Exception?> s_riotLookupRejected =
            LoggerMessage.Define<string, int, string?>(LogLevel.Error, new EventId(1014, nameof(RiotLookupRejected)), "Riot {Lookup} lookup failed with status {StatusCode}: {RiotMessage}");
        private static readonly Action<ILogger, string, Exception?> s_riotLookupFailed =
            LoggerMessage.Define<string>(LogLevel.Error, new EventId(1015, nameof(RiotLookupFailed)), "Riot {Lookup} lookup failed");
        private static readonly Action<ILogger, Exception?> s_standingsCountChanged =
            LoggerMessage.Define(LogLevel.Information, new EventId(1016, nameof(StandingsCountChanged)), "The standings have a different number of players; skipping the comparison once");
        private static readonly Action<ILogger, string, int, int, Exception?> s_playerMoved =
            LoggerMessage.Define<string, int, int>(LogLevel.Information, new EventId(1017, nameof(PlayerMoved)), "Player {Name} moved from position {OldIndex} to {NewIndex}");
        private static readonly Action<ILogger, Exception?> s_standingsComparisonFailed =
            LoggerMessage.Define(LogLevel.Error, new EventId(1018, nameof(StandingsComparisonFailed)), "Comparing the standings failed");
        private static readonly Action<ILogger, Exception?> s_standingsReadFailed =
            LoggerMessage.Define(LogLevel.Error, new EventId(1019, nameof(StandingsReadFailed)), "Reading the standings table failed");
        private static readonly Action<ILogger, string, Exception?> s_unknownGateKeeper =
            LoggerMessage.Define<string>(LogLevel.Warning, new EventId(1020, nameof(UnknownGateKeeper)), "Gatekeeper {Name} is not a known player");
        private static readonly Action<ILogger, Exception?> s_discordMessageFailed =
            LoggerMessage.Define(LogLevel.Error, new EventId(1021, nameof(DiscordMessageFailed)), "Sending the Discord message failed");

        internal const string EarlierProblemGoneMessage = "A problem logged before did not occur again in a whole round";
        private static readonly Action<ILogger, Exception?> s_earlierProblemGone =
            LoggerMessage.Define(LogLevel.Information, new EventId(1022, nameof(EarlierProblemGone)), EarlierProblemGoneMessage);

        /// <summary>
        /// Call it at the end of every round. <see cref="RepeatedProblemFilter"/> drops it unless a problem is gone.
        /// </summary>
        public static void EarlierProblemGone(this ILogger logger) => s_earlierProblemGone(logger, null);
        public static void CheckingPlayerList(this ILogger logger) => s_checkingPlayerList(logger, null);
        public static void AddingPlayer(this ILogger logger, string userName, string tag) => s_addingPlayer(logger, userName, tag, null);
        public static void PlayerUpdateFailed(this ILogger logger, string userName, Exception ex) => s_playerUpdateFailed(logger, userName, ex);
        public static void BackgroundRoundFinished(this ILogger logger) => s_backgroundRoundFinished(logger, null);
        public static void HttpRequestCanceled(this ILogger logger, Exception ex) => s_httpRequestCanceled(logger, ex);
        public static void DataFetchCanceled(this ILogger logger) => s_dataFetchCanceled(logger, null);
        public static void RiotRequestFailed(this ILogger logger, Exception ex) => s_riotRequestFailed(logger, ex);
        public static void DatabaseWriteFailed(this ILogger logger, Exception ex) => s_databaseWriteFailed(logger, ex);
        public static void BackgroundRoundFailed(this ILogger logger, Exception ex) => s_backgroundRoundFailed(logger, ex);
        public static void ServiceShuttingDown(this ILogger logger, string service) => s_serviceShuttingDown(logger, service, null);
        public static void PlayerWithoutPuuid(this ILogger logger, string userName) => s_playerWithoutPuuid(logger, userName, null);
        public static void UpdatingEntries(this ILogger logger, string userName) => s_updatingEntries(logger, userName, null);
        public static void UpdatingRankTimeLine(this ILogger logger, string userName) => s_updatingRankTimeLine(logger, userName, null);
        public static void RiotAccountNotFound(this ILogger logger, string userName, string tag) => s_riotAccountNotFound(logger, userName, tag, null);
        public static void RiotLookupRejected(this ILogger logger, string lookup, int statusCode, string? riotMessage) => s_riotLookupRejected(logger, lookup, statusCode, riotMessage, null);
        public static void RiotLookupFailed(this ILogger logger, string lookup, Exception ex) => s_riotLookupFailed(logger, lookup, ex);
        public static void StandingsCountChanged(this ILogger logger) => s_standingsCountChanged(logger, null);
        public static void PlayerMoved(this ILogger logger, string name, int oldIndex, int newIndex) => s_playerMoved(logger, name, oldIndex, newIndex, null);
        public static void StandingsComparisonFailed(this ILogger logger, Exception ex) => s_standingsComparisonFailed(logger, ex);
        public static void StandingsReadFailed(this ILogger logger, Exception ex) => s_standingsReadFailed(logger, ex);
        public static void UnknownGateKeeper(this ILogger logger, string name) => s_unknownGateKeeper(logger, name, null);
        public static void DiscordMessageFailed(this ILogger logger, Exception ex) => s_discordMessageFailed(logger, ex);

        // Scheduled tasks 1100-1199
        private static readonly Action<ILogger, Exception?> s_scheduledRoundStarted =
            LoggerMessage.Define(LogLevel.Debug, new EventId(1100, nameof(ScheduledRoundStarted)), "Scheduled task round started");
        private static readonly Action<ILogger, Exception?> s_sendingBlockedPlayersFailed =
            LoggerMessage.Define(LogLevel.Error, new EventId(1101, nameof(SendingBlockedPlayersFailed)), "Sending the blocked players failed");
        private static readonly Action<ILogger, Exception?> s_unblockingPlayersFailed =
            LoggerMessage.Define(LogLevel.Error, new EventId(1102, nameof(UnblockingPlayersFailed)), "Unblocking players failed");
        private static readonly Action<ILogger, Exception?> s_votingTimerExpired =
            LoggerMessage.Define(LogLevel.Information, new EventId(1103, nameof(VotingTimerExpired)), "Voting timer expired, disabling voting");
        private static readonly Action<ILogger, Exception?> s_sendingConfigurationFailed =
            LoggerMessage.Define(LogLevel.Error, new EventId(1104, nameof(SendingConfigurationFailed)), "Sending the app configuration to the frontend failed");
        private static readonly Action<ILogger, Exception?> s_scheduledRoundFinished =
            LoggerMessage.Define(LogLevel.Debug, new EventId(1105, nameof(ScheduledRoundFinished)), "Scheduled task round finished");
        private static readonly Action<ILogger, Exception?> s_scheduledRoundFailed =
            LoggerMessage.Define(LogLevel.Error, new EventId(1106, nameof(ScheduledRoundFailed)), "Scheduled task round failed");

        public static void ScheduledRoundStarted(this ILogger logger) => s_scheduledRoundStarted(logger, null);
        public static void SendingBlockedPlayersFailed(this ILogger logger, Exception ex) => s_sendingBlockedPlayersFailed(logger, ex);
        public static void UnblockingPlayersFailed(this ILogger logger, Exception ex) => s_unblockingPlayersFailed(logger, ex);
        public static void VotingTimerExpired(this ILogger logger) => s_votingTimerExpired(logger, null);
        public static void SendingConfigurationFailed(this ILogger logger, Exception ex) => s_sendingConfigurationFailed(logger, ex);
        public static void ScheduledRoundFinished(this ILogger logger) => s_scheduledRoundFinished(logger, null);
        public static void ScheduledRoundFailed(this ILogger logger, Exception ex) => s_scheduledRoundFailed(logger, ex);

        // Keycloak 1200-1299
        private static readonly Action<ILogger, string, int, Exception?> s_keycloakRequestRejected =
            LoggerMessage.Define<string, int>(LogLevel.Warning, new EventId(1200, nameof(KeycloakRequestRejected)), "Keycloak {Operation} failed with status {StatusCode}");
        private static readonly Action<ILogger, Exception?> s_keycloakUsersUnavailable =
            LoggerMessage.Define(LogLevel.Error, new EventId(1201, nameof(KeycloakUsersUnavailable)), "Could not read users from Keycloak");
        private static readonly Action<ILogger, Exception?> s_voteTargetUnavailable =
            LoggerMessage.Define(LogLevel.Error, new EventId(1202, nameof(VoteTargetUnavailable)), "Could not read the vote target from Keycloak");

        public static void KeycloakRequestRejected(this ILogger logger, string operation, int statusCode) => s_keycloakRequestRejected(logger, operation, statusCode, null);
        public static void KeycloakUsersUnavailable(this ILogger logger, Exception ex) => s_keycloakUsersUnavailable(logger, ex);
        public static void VoteTargetUnavailable(this ILogger logger, Exception ex) => s_voteTargetUnavailable(logger, ex);

        private static readonly Action<ILogger, string, Exception?> s_keycloakRolesUnavailable =
            LoggerMessage.Define<string>(LogLevel.Error, new EventId(1205, nameof(KeycloakRolesUnavailable)), "Could not read the roles of user {UserId} from Keycloak");

        public static void KeycloakRolesUnavailable(this ILogger logger, string userId, Exception ex) => s_keycloakRolesUnavailable(logger, userId, ex);

        private static readonly Action<ILogger, Exception?> s_signingKeysUnavailable =
            LoggerMessage.Define(LogLevel.Error, new EventId(1203, nameof(SigningKeysUnavailable)), "The signing keys cannot be read from Keycloak, every login is refused");
        private static readonly Action<ILogger, Exception?> s_loginsWorkAgain =
            LoggerMessage.Define(LogLevel.Information, new EventId(1204, nameof(LoginsWorkAgain)), "The signing keys were read from Keycloak, logins work again");

        public static void SigningKeysUnavailable(this ILogger logger, Exception ex) => s_signingKeysUnavailable(logger, ex);
        public static void LoginsWorkAgain(this ILogger logger) => s_loginsWorkAgain(logger, null);

        // Voting 1300-1399
        private static readonly Action<ILogger, Exception?> s_playerVoteFailed =
            LoggerMessage.Define(LogLevel.Error, new EventId(1300, nameof(PlayerVoteFailed)), "Voting for a player failed");

        private static readonly Action<ILogger, Exception?> s_voteStandingsFailed =
            LoggerMessage.Define(LogLevel.Error, new EventId(1301, nameof(VoteStandingsFailed)), "Reading the vote standings failed");

        public static void PlayerVoteFailed(this ILogger logger, Exception ex) => s_playerVoteFailed(logger, ex);
        public static void VoteStandingsFailed(this ILogger logger, Exception ex) => s_voteStandingsFailed(logger, ex);

        // Web push 1400-1499
        private static readonly Action<ILogger, Exception?> s_pushRecipientsUnavailable =
            LoggerMessage.Define(LogLevel.Error, new EventId(1400, nameof(PushRecipientsUnavailable)), "Could not read the enabled Keycloak users; sending to all subscribers");
        private static readonly Action<ILogger, string, Exception?> s_pushSubscriptionExpired =
            LoggerMessage.Define<string>(LogLevel.Information, new EventId(1401, nameof(PushSubscriptionExpired)), "Push subscription of user {UserId} expired, removing it");
        private static readonly Action<ILogger, string, Exception?> s_pushSubscriptionRemovalFailed =
            LoggerMessage.Define<string>(LogLevel.Warning, new EventId(1402, nameof(PushSubscriptionRemovalFailed)), "Could not remove the expired push subscription of user {UserId}");
        // Warnings, because one broken device is enough, and an Error sends an e-mail.
        private static readonly Action<ILogger, string, Exception?> s_pushFailed =
            LoggerMessage.Define<string>(LogLevel.Warning, new EventId(1403, nameof(PushFailed)), "Sending a push notification to user {UserId} failed");

        private static readonly Action<ILogger, string, int, Exception?> s_pushRejected =
            LoggerMessage.Define<string, int>(LogLevel.Warning, new EventId(1404, nameof(PushRejected)), "The push service refused a notification to user {UserId} with status {StatusCode}");

        public static void PushRejected(this ILogger logger, string userId, int statusCode) => s_pushRejected(logger, userId, statusCode, null);
        public static void PushRecipientsUnavailable(this ILogger logger, Exception ex) => s_pushRecipientsUnavailable(logger, ex);
        public static void PushSubscriptionExpired(this ILogger logger, string userId) => s_pushSubscriptionExpired(logger, userId, null);
        public static void PushSubscriptionRemovalFailed(this ILogger logger, string userId, Exception ex) => s_pushSubscriptionRemovalFailed(logger, userId, ex);
        public static void PushFailed(this ILogger logger, string userId, Exception ex) => s_pushFailed(logger, userId, ex);

        // Groups 1900-1999: ids only, never names
        private static readonly Action<ILogger, string, string, Exception?> s_groupRequestFailed =
            LoggerMessage.Define<string, string>(LogLevel.Error, new EventId(1900, nameof(GroupRequestFailed)), "A group request of user {UserId} for group {GroupId} failed");

        private static readonly Action<ILogger, Exception?> s_tokenWithoutUserId =
            LoggerMessage.Define(LogLevel.Warning, new EventId(1901, nameof(TokenWithoutUserId)), "Refused a valid token without the claim sub. Check the client scope basic in Keycloak");

        public static void TokenWithoutUserId(this ILogger logger) => s_tokenWithoutUserId(logger, null);
        public static void GroupRequestFailed(this ILogger logger, string userId, string groupId, Exception ex) => s_groupRequestFailed(logger, userId, groupId, ex);

        private static readonly Action<ILogger, string, Exception?> s_groupDeletionFinished =
            LoggerMessage.Define<string>(LogLevel.Warning, new EventId(1902, nameof(GroupDeletionFinished)), "Finished the deletion of group {GroupId}, which had broken off");
        private static readonly Action<ILogger, string, Exception?> s_entriesOfDeletedGroupReleased =
            LoggerMessage.Define<string>(LogLevel.Warning, new EventId(1903, nameof(EntriesOfDeletedGroupReleased)), "Entries still named the deleted group {GroupId}, they are personal now");
        private static readonly Action<ILogger, Exception?> s_finishingGroupDeletionsFailed =
            LoggerMessage.Define(LogLevel.Error, new EventId(1904, nameof(FinishingGroupDeletionsFailed)), "Could not finish group deletions that broke off");

        public static void GroupDeletionFinished(this ILogger logger, string groupId) => s_groupDeletionFinished(logger, groupId, null);
        public static void EntriesOfDeletedGroupReleased(this ILogger logger, string groupId) => s_entriesOfDeletedGroupReleased(logger, groupId, null);
        public static void FinishingGroupDeletionsFailed(this ILogger logger, Exception ex) => s_finishingGroupDeletionsFailed(logger, ex);

        // Recipes 2000-2099: ids only, never titles or other content
        private static readonly Action<ILogger, string, string, Exception?> s_recipeRequestFailed =
            LoggerMessage.Define<string, string>(LogLevel.Error, new EventId(2000, nameof(RecipeRequestFailed)), "A recipe request of user {UserId} for recipe {RecipeId} failed");

        public static void RecipeRequestFailed(this ILogger logger, string userId, string recipeId, Exception ex) => s_recipeRequestFailed(logger, userId, recipeId, ex);

        // Places 2100-2199: ids only, never names or other content
        private static readonly Action<ILogger, string, string, Exception?> s_placeRequestFailed =
            LoggerMessage.Define<string, string>(LogLevel.Error, new EventId(2100, nameof(PlaceRequestFailed)), "A place request of user {UserId} for place {PlaceId} failed");

        public static void PlaceRequestFailed(this ILogger logger, string userId, string placeId, Exception ex) => s_placeRequestFailed(logger, userId, placeId, ex);

        // Feedback 2200-2299: ids only, never titles or other content
        private static readonly Action<ILogger, string, string, Exception?> s_feedbackRequestFailed =
            LoggerMessage.Define<string, string>(LogLevel.Error, new EventId(2200, nameof(FeedbackRequestFailed)), "A feedback request of user {UserId} for report {FeedbackId} failed");
        private static readonly Action<ILogger, Exception?> s_feedbackNotificationFailed =
            LoggerMessage.Define(LogLevel.Error, new EventId(2201, nameof(FeedbackNotificationFailed)), "Could not send the push message about a report");

        public static void FeedbackRequestFailed(this ILogger logger, string userId, string feedbackId, Exception ex) => s_feedbackRequestFailed(logger, userId, feedbackId, ex);
        public static void FeedbackNotificationFailed(this ILogger logger, Exception ex) => s_feedbackNotificationFailed(logger, ex);
    }
}
