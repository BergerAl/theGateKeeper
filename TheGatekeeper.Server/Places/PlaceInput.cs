using System.Globalization;
using TheGatekeeper.Contracts;
using static TheGateKeeper.Server.Entries.EntryText;

namespace TheGateKeeper.Server.Places
{
    /// <summary>
    /// Checks and cleans what a user typed. The form in the frontend uses the same limits.
    /// </summary>
    internal static class PlaceInput
    {
        public const int MaxNameLength = 120;
        public const int MaxCityLength = 80;
        public const int MaxLinks = 10;
        public const int MaxLabelLength = 60;
        private const string DayFormat = "yyyy-MM-dd";

        /// <summary>
        /// The frontend holds the names people see.
        /// </summary>
        public static readonly IReadOnlyList<string> Categories = ["restaurant", "cafe", "bar", "trip", "sight", "hotel", "other"];

        /// <summary>
        /// Copies the content into a new place. Rows of the form that were left empty are dropped.
        /// </summary>
        /// <returns>What is wrong, or null.</returns>
        public static string? TryRead(PlaceInputDtoV1 input, out PlaceDaoV1 place)
        {
            place = new PlaceDaoV1
            {
                Name = OneLine(input.Name),
                City = OneLine(input.City),
                Category = string.IsNullOrWhiteSpace(input.Category) ? null : input.Category,
                Notes = ManyLines(input.Notes),
            };
            if (!IsName(place.Name, MaxNameLength))
            {
                return $"The name must have 1 to {MaxNameLength} characters.";
            }
            if (place.City.Length > MaxCityLength)
            {
                return $"The city can have at most {MaxCityLength} characters.";
            }
            if (place.Category is not null && !Categories.Contains(place.Category, StringComparer.Ordinal))
            {
                return "This category does not exist.";
            }
            if (place.Notes.Length > MaxNotesLength)
            {
                return $"The notes can have at most {MaxNotesLength} characters.";
            }

            // Counted before the empty rows are dropped, so that nobody can send millions of them.
            if (input.Links?.Count > MaxLinks || input.Tags?.Count > MaxTags)
            {
                return $"A place can have at most {MaxLinks} further links and {MaxTags} tags.";
            }

            if (!string.IsNullOrWhiteSpace(input.MapsLink))
            {
                if (!GoogleMapsLink.TryRead(input.MapsLink, out var mapsLink))
                {
                    return "There is no complete Google Maps link that starts with https://. Other links belong to the further links.";
                }
                place.MapsLink = mapsLink;
            }

            foreach (var row in input.Links ?? [])
            {
                var label = OneLine(row?.Label);
                if (label.Length == 0 && string.IsNullOrWhiteSpace(row?.Link))
                {
                    continue;
                }
                if (label.Length > MaxLabelLength)
                {
                    return $"The label of a link can have at most {MaxLabelLength} characters.";
                }
                if (!TryReadLink(row?.Link ?? "", out var link))
                {
                    return "Each further link must be a complete address that starts with https://.";
                }
                place.Links.Add(new PlaceLinkDaoV1 { Label = label, Link = link });
            }

            if (TryReadTags(input.Tags, out var tags) is { } problem)
            {
                return problem;
            }
            place.Tags = tags;
            place.SearchText = ToSearchForm(string.Join(' ', [place.Name, place.City, .. place.Tags]));
            return null;
        }

        /// <summary>
        /// Reads the new status and the one it replaces.
        /// </summary>
        /// <param name="utcNow">In the time zone that is furthest ahead it can already be the next day.</param>
        /// <returns>What is wrong, or null.</returns>
        public static string? TryReadStatus(PlaceStatusDtoV1 input, DateTime utcNow, out PlaceStatus status, out PlaceStatus old)
        {
            status = new PlaceStatus(input.Visited == true, input.VisitedOn);
            old = new PlaceStatus(input.OldVisited == true, input.OldVisitedOn);
            if (input.Visited is null || input.OldVisited is null)
            {
                return "The new or the old status is missing.";
            }
            if (status.VisitedOn is null)
            {
                return null;
            }
            if (!status.Visited)
            {
                return "Only a visited place can have a date.";
            }
            if (!DateOnly.TryParseExact(status.VisitedOn, DayFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) || day.Year < 1900)
            {
                return "The date must be a day such as 2026-12-25.";
            }
            return day > DateOnly.FromDateTime(utcNow).AddDays(1) ? "The date is in the future." : null;
        }
    }
}
