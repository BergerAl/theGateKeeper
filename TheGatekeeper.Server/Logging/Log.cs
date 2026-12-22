namespace TheGateKeeper.Server.Logging
{
    /// <summary>
    /// Log messages as <see cref="LoggerMessage.Define(LogLevel, EventId, string)"/> delegates (CA1848).
    /// Event ID ranges: 1-99 startup, 1000-1099 background worker, 1100-1199 scheduled tasks,
    /// 1200-1299 Keycloak, 1300-1399 voting, 1400-1499 web push.
    /// </summary>
    internal static class Log
    {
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

        public static void StartupStarted(this ILogger logger) => s_startupStarted(logger, null);
        public static void StartupCompleted(this ILogger logger) => s_startupCompleted(logger, null);
        public static void StartupFailed(this ILogger logger, Exception ex) => s_startupFailed(logger, ex);
        public static void UniqueIndexFailed(this ILogger logger, string collection, Exception ex) => s_uniqueIndexFailed(logger, collection, ex);

        // Background worker 1000-1099
        private static readonly Action<ILogger, Exception?> s_checkingPlayerList =
            LoggerMessage.Define(LogLevel.Information, new EventId(1000, nameof(CheckingPlayerList)), "Checking whether the player list changed");
        private static readonly Action<ILogger, string, string, Exception?> s_addingPlayer =
            LoggerMessage.Define<string, string>(LogLevel.Debug, new EventId(1001, nameof(AddingPlayer)), "Adding new player {UserName} #{Tag} to the database");
        private static readonly Action<ILogger, string, Exception?> s_playerUpdateFailed =
            LoggerMessage.Define<string>(LogLevel.Error, new EventId(1002, nameof(PlayerUpdateFailed)), "Updating player {UserName} failed");
        private static readonly Action<ILogger, Exception?> s_backgroundRoundFinished =
            LoggerMessage.Define(LogLevel.Information, new EventId(1003, nameof(BackgroundRoundFinished)), "Background worker round finished");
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
            LoggerMessage.Define(LogLevel.Information, new EventId(1100, nameof(ScheduledRoundStarted)), "Scheduled task round started");
        private static readonly Action<ILogger, Exception?> s_sendingBlockedPlayersFailed =
            LoggerMessage.Define(LogLevel.Error, new EventId(1101, nameof(SendingBlockedPlayersFailed)), "Sending the blocked players failed");
        private static readonly Action<ILogger, Exception?> s_unblockingPlayersFailed =
            LoggerMessage.Define(LogLevel.Error, new EventId(1102, nameof(UnblockingPlayersFailed)), "Unblocking players failed");
        private static readonly Action<ILogger, Exception?> s_votingTimerExpired =
            LoggerMessage.Define(LogLevel.Information, new EventId(1103, nameof(VotingTimerExpired)), "Voting timer expired, disabling voting");
        private static readonly Action<ILogger, Exception?> s_sendingConfigurationFailed =
            LoggerMessage.Define(LogLevel.Error, new EventId(1104, nameof(SendingConfigurationFailed)), "Sending the app configuration to the frontend failed");
        private static readonly Action<ILogger, Exception?> s_scheduledRoundFinished =
            LoggerMessage.Define(LogLevel.Information, new EventId(1105, nameof(ScheduledRoundFinished)), "Scheduled task round finished");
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
        private static readonly Action<ILogger, string, Exception?> s_voteTargetUnavailable =
            LoggerMessage.Define<string>(LogLevel.Error, new EventId(1202, nameof(VoteTargetUnavailable)), "Could not read the vote target {UserName} from Keycloak");

        public static void KeycloakRequestRejected(this ILogger logger, string operation, int statusCode) => s_keycloakRequestRejected(logger, operation, statusCode, null);
        public static void KeycloakUsersUnavailable(this ILogger logger, Exception ex) => s_keycloakUsersUnavailable(logger, ex);
        public static void VoteTargetUnavailable(this ILogger logger, string userName, Exception ex) => s_voteTargetUnavailable(logger, userName, ex);

        // Voting 1300-1399
        private static readonly Action<ILogger, string, Exception?> s_playerVoteFailed =
            LoggerMessage.Define<string>(LogLevel.Error, new EventId(1300, nameof(PlayerVoteFailed)), "Voting for player {UserName} failed");

        public static void PlayerVoteFailed(this ILogger logger, string userName, Exception ex) => s_playerVoteFailed(logger, userName, ex);

        // Web push 1400-1499
        private static readonly Action<ILogger, Exception?> s_pushRecipientsUnavailable =
            LoggerMessage.Define(LogLevel.Error, new EventId(1400, nameof(PushRecipientsUnavailable)), "Could not read the enabled Keycloak users; sending to all subscribers");
        private static readonly Action<ILogger, string, Exception?> s_pushSubscriptionExpired =
            LoggerMessage.Define<string>(LogLevel.Information, new EventId(1401, nameof(PushSubscriptionExpired)), "Push subscription of user {UserId} expired, removing it");
        private static readonly Action<ILogger, string, Exception?> s_pushSubscriptionRemovalFailed =
            LoggerMessage.Define<string>(LogLevel.Warning, new EventId(1402, nameof(PushSubscriptionRemovalFailed)), "Could not remove the expired push subscription of user {UserId}");
        private static readonly Action<ILogger, string, Exception?> s_pushFailed =
            LoggerMessage.Define<string>(LogLevel.Error, new EventId(1403, nameof(PushFailed)), "Sending a push notification to user {UserId} failed");

        public static void PushRecipientsUnavailable(this ILogger logger, Exception ex) => s_pushRecipientsUnavailable(logger, ex);
        public static void PushSubscriptionExpired(this ILogger logger, string userId) => s_pushSubscriptionExpired(logger, userId, null);
        public static void PushSubscriptionRemovalFailed(this ILogger logger, string userId, Exception ex) => s_pushSubscriptionRemovalFailed(logger, userId, ex);
        public static void PushFailed(this ILogger logger, string userId, Exception ex) => s_pushFailed(logger, userId, ex);
    }
}
