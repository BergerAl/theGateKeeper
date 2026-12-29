using MongoDB.Driver;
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

        public MongoClientSettings CreateClientSettings()
        {
            try
            {
                return MongoClientSettings.FromConnectionString($"mongodb+srv://{User}:{Password}@{ConnectionString}");
            }
            catch (Exception ex)
            {
                // Without the original exception: its message contains the whole connection string with the password.
                throw new InvalidOperationException(
                    $"The MongoDB connection cannot be built from the secrets ({ex.GetType().Name}). mongoDbConnectionString holds only the host and options, "
                    + "and special characters in mongoDbUser and mongoDbPassword must be percent-encoded.");
            }
        }
    }
}
