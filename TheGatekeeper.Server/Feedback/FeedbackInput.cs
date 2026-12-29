using System.Text.RegularExpressions;
using TheGatekeeper.Contracts;
using static TheGateKeeper.Server.Entries.EntryText;

namespace TheGateKeeper.Server.Feedback
{
    /// <summary>
    /// Checks and cleans what a user typed and what their browser adds. The form in the frontend uses the same limits.
    /// </summary>
    internal static partial class FeedbackInput
    {
        public const int MaxTitleLength = 120;
        public const int MaxDescriptionLength = 5000;
        public const int MaxAnswerLength = 5000;
        public const int MaxPageLength = 100;
        public const int MaxBrowserLength = 300;
        public const string NewStatus = "new";

        public static readonly IReadOnlyList<string> Types = ["issue", "wish"];
        public static readonly IReadOnlyList<string> Statuses = [NewStatus, "planned", "done", "declined"];

        /// <returns>What is wrong, or null.</returns>
        public static string? TryRead(FeedbackInputDtoV1 input, out FeedbackDaoV1 report)
        {
            report = new FeedbackDaoV1
            {
                Type = input.Type ?? "",
                Title = OneLine(input.Title),
                Description = ManyLines(input.Description),
                Page = ReadPage(input.Page),
                Browser = ReadBrowser(input.Browser),
            };
            if (!IsType(report.Type))
            {
                return "Please choose an issue or a wish.";
            }
            if (!IsName(report.Title, MaxTitleLength))
            {
                return $"The title must have 1 to {MaxTitleLength} characters.";
            }
            return IsName(report.Description, MaxDescriptionLength) ? null : $"The description must have 1 to {MaxDescriptionLength} characters.";
        }

        /// <returns>What is wrong, or null.</returns>
        public static string? TryReadDecision(FeedbackDecisionDtoV1 input, out string status, out string answer)
        {
            status = input.Status ?? "";
            answer = ManyLines(input.Answer);
            if (!IsStatus(status))
            {
                return "This status does not exist.";
            }
            return answer.Length > MaxAnswerLength ? $"The answer can have at most {MaxAnswerLength} characters." : null;
        }

        public static bool IsType(string type) => Types.Contains(type, StringComparer.Ordinal);

        public static bool IsStatus(string status) => Statuses.Contains(status, StringComparer.Ordinal);

        /// <summary>
        /// Keeps only the path. Everything private is behind it: the login code, search words and the ids of entries. The
        /// user cannot correct the page, so a strange one is dropped instead of refused.
        /// </summary>
        private static string ReadPage(string? input)
        {
            var path = (input ?? "").Split('?', '#')[0];
            return path.Length <= MaxPageLength && PagePath().IsMatch(path) ? path : "";
        }

        /// <summary>
        /// Browsers describe themselves in plain ASCII. A longer text is cut.
        /// </summary>
        private static string ReadBrowser(string? input)
        {
            var text = string.Concat((input ?? "").Where(c => c is >= ' ' and <= '~')).Trim();
            return text.Length <= MaxBrowserLength ? text : text[..MaxBrowserLength];
        }

        [GeneratedRegex(@"\A/(?:[A-Za-z0-9_-]+/?)*\z", RegexOptions.NonBacktracking)]
        private static partial Regex PagePath();
    }
}
