namespace TheGateKeeper.Server.Configuration
{
    /// <summary>
    /// MongoDB Atlas connection, from the secrets "mongoDbConnectionString" (host part, without credentials),
    /// "mongoDbUser" and "mongoDbPassword".
    /// </summary>
    internal sealed class MongoDbConfig
    {
        public const string SectionName = "MongoDBSettings";

        public string ConnectionString { get; init; } = "";

        public string User { get; init; } = "";

        public string Password { get; init; } = "";
    }
}
