using MongoDB.Bson;
using MongoDB.Driver;
using System.Text.RegularExpressions;

namespace TheGateKeeper.Server.Logging
{
    /// <summary>
    /// MongoDB repeats stored values, such as usernames and texts, in its errors. This hides everything in such a message
    /// from the first quoted value or document on, and keeps the error code.
    /// </summary>
    internal static partial class MongoErrorText
    {
        /// <summary>
        /// Takes the text of the exception or a part of it.
        /// </summary>
        public static string HideValues(Exception exception, string text) => HideValues(exception, text, isCauseOfMongoDbError: false);

        /// <summary>
        /// The cause of a MongoDB error can be an exception of .NET that repeats the stored value, such as a text that is no number.
        /// A timeout only describes the state of the connection, which is needed to find the reason.
        /// </summary>
        private static string HideValues(Exception exception, string text, bool isCauseOfMongoDbError)
        {
            var isFromMongoDb = isCauseOfMongoDbError || IsFromMongoDb(exception);
            if (isFromMongoDb && exception is not TimeoutException && exception.Message.Length > 0)
            {
                var message = Values().Replace(exception.Message, "${start}***");
                if (exception is MongoCommandException command)
                {
                    message += $" (code {command.Code})";
                }
                text = text.Replace(exception.Message, message, StringComparison.Ordinal);
            }
            IEnumerable<Exception> causes = exception is AggregateException several ? several.InnerExceptions
                : exception.InnerException is { } inner ? [inner] : [];
            return causes.Aggregate(text, (hidden, cause) => HideValues(cause, hidden, isFromMongoDb));
        }

        private static bool IsFromMongoDb(Exception exception) =>
            exception is MongoException or BsonException
            || (exception is not TimeoutException && exception.Source?.StartsWith("MongoDB.", StringComparison.Ordinal) == true);

        /// <summary>
        /// The driver puts the category and the code of a write error in front of the message of the server.
        /// </summary>
        [GeneratedRegex("""^(?<start>.*?(\{ Category : "\w+", Code : -?\d+, Message : ".*?)?)((?<!\w)['"]|\{).*$""", RegexOptions.Singleline | RegexOptions.ExplicitCapture)]
        private static partial Regex Values();
    }
}
