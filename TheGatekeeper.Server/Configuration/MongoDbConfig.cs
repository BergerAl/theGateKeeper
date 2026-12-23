using System.ComponentModel.DataAnnotations;

namespace TheGateKeeper.Server.Configuration
{
    /// <summary>
    /// MongoDB Atlas connection, from the secrets "mongoDbConnectionString" (host part, without credentials),
    /// "mongoDbUser" and "mongoDbPassword". Checked at startup: the app cannot do anything without its database.
    /// </summary>
    internal sealed class MongoDbConfig
    {
        public const string SectionName = "MongoDBSettings";

        [Required]
        public required string ConnectionString { get; init; }

        [Required]
        public required string User { get; init; }

        [Required]
        public required string Password { get; init; }
    }
}
