namespace Sddp.Abstractions.DTOs;

/// <summary>One readable source and its domain navigation target.</summary>
public sealed record ProjectSearchHit(string Menu, string Key, string Target, string Kind, string Title,
    string Code, string Snippet, string Location, string Status, string Version, DateTimeOffset UpdatedAt, string? Revision, DateTimeOffset? CreatedAt, int? Line);

/// <summary>Ten globally ordered hits and counts before the menu filter.</summary>
public sealed record ProjectSearchPage(IReadOnlyList<ProjectSearchHit> Items, IReadOnlyDictionary<string, int> Counts,
    int? NextOffset, string? NextCursor, string[] Terms, bool FilesUnavailable, bool AiChatsAvailable = false);

/// <summary>A private saved chat with its currently readable search text.</summary>
public sealed record ProjectSearchChatDocument(string Key, string Title, string Body, string Location, DateTimeOffset UpdatedAt);

/// <summary>A day with at least one readable item, as a date in the requested time zone.</summary>
public sealed record ProjectActivityDay(DateOnly Date, int Count);

/// <summary>
/// The days of a range that have items. Days without items are omitted. StartYear is the year of
/// the earliest day with an item the caller can read, for the list of years to choose from.
/// </summary>
public sealed record ProjectActivityCalendar(DateOnly From, DateOnly To, string TimeZone, int StartYear,
    IReadOnlyList<ProjectActivityDay> Days);
