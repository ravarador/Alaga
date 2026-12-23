using Alaga.Ratios;
using Alaga.Ratios.Localization;

namespace Alaga.Shared.Classroom;

/// <summary>
/// What a family said about their child's day in words, the same on the tablet, in the office and on the
/// family's page (gaps in the plan, task 2).
/// </summary>
public static class NoticeWords
{
    public static string Reason(AwayReason reason) => reason switch
    {
        AwayReason.Sick => Words.Of("[away] Sick"),
        AwayReason.Vacation => Words.Of("[away] Vacation"),
        _ => Words.Of("[away] Another reason"),
    };

    public static string How(HeardBy heard) => heard switch
    {
        HeardBy.FamilyPage => Words.Of("On their page"),
        HeardBy.Phone => Words.Of("By phone"),
        HeardBy.InPerson => Words.Of("In person"),
        _ => Words.Of("In a message"),
    };

    /// <summary>
    /// On the day itself: "Away today", "Away until December 28", "Coming at about 10:00 AM", "Bob Reyes
    /// (Uncle) picks up today, at about 2:00 PM", "Nobody answered at 9:20 AM".
    /// </summary>
    public static string Today(AttendanceNoticeRecord notice, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(notice);
        return notice switch
        {
            { Kind: AttendanceNoticeKind.Away } when notice.LastDay > today => Words.Of("Away until {0}", Dates.Format(notice.LastDay, "MMMM d")),
            { Kind: AttendanceNoticeKind.Away } => Words.Of("Away today"),
            { Kind: AttendanceNoticeKind.Late, At: { } at } => Words.Of("Coming at about {0}", Time(at)),
            { Person: { } person, At: { } at } => Words.Of("{0} ({1}) picks up today, at about {2}", person.Name, person.Relationship, Time(at)),
            { Person: { } person } => Words.Of("{0} ({1}) picks up today", person.Name, person.Relationship),
            { Kind: AttendanceNoticeKind.Pickup, At: { } at } => Words.Of("Picked up today at about {0}", Time(at)),
            _ => Words.Of("Nobody answered at {0}", Time(notice.At ?? default)),
        };
    }

    /// <summary>With its day, for a list: "Away from December 24 to December 28", "Bob Reyes (Uncle) picks up on Thursday, December 24".</summary>
    public static string WithDay(AttendanceNoticeRecord notice)
    {
        ArgumentNullException.ThrowIfNull(notice);
        var day = Dates.Format(notice.FirstDay, "dddd, MMMM d");
        return notice switch
        {
            { Kind: AttendanceNoticeKind.Away } when notice.LastDay > notice.FirstDay =>
                Words.Of("Away from {0} to {1}", day, Dates.Format(notice.LastDay, "dddd, MMMM d")),
            { Kind: AttendanceNoticeKind.Away } => Words.Of("Away on {0}", day),
            { Kind: AttendanceNoticeKind.Late, At: { } at } => Words.Of("Coming at about {0} on {1}", Time(at), day),
            { Person: { } person, At: { } at } => Words.Of("{0} ({1}) picks up on {2}, at about {3}", person.Name, person.Relationship, day, Time(at)),
            { Person: { } person } => Words.Of("{0} ({1}) picks up on {2}", person.Name, person.Relationship, day),
            { Kind: AttendanceNoticeKind.Pickup, At: { } at } => Words.Of("Picked up at about {0} on {1}", Time(at), day),
            _ => Words.Of("Nobody answered at {0} on {1}", Time(notice.At ?? default), day),
        };
    }

    /// <summary>What else was said: the reason for an absence, a named person's phone number, and the note.</summary>
    public static string? More(AttendanceNoticeRecord notice)
    {
        ArgumentNullException.ThrowIfNull(notice);
        string?[] parts = [notice.Reason is { } reason ? Reason(reason) : null, notice.Person?.Phone, notice.Note];
        return parts.OfType<string>().ToList() is { Count: > 0 } said ? string.Join(". ", said.Select(s => s.TrimEnd('.'))) + "." : null;
    }

    /// <summary>
    /// What a child's family reads about it on the day itself. What staff added for themselves isn't theirs
    /// to read; what a guardian wrote is.
    /// </summary>
    /// <param name="withoutWhat">For a word that is shown already, above it: only what else was said.</param>
    public static string? ForFamily(AttendanceNoticeRecord notice, DateOnly today, bool withoutWhat = false)
    {
        ArgumentNullException.ThrowIfNull(notice);
        if (notice.Kind == AttendanceNoticeKind.NoAnswer)
        {
            return Words.Of("The centre tried to reach you at {0}, and nobody answered.", Time(notice.At ?? default));
        }
        string?[] parts = [withoutWhat ? null : Today(notice, today) + ".", ForFamily(notice)];
        return parts.OfType<string>().ToList() is { Count: > 0 } said ? string.Join(" ", said) : null;
    }

    /// <summary>What else was said, as the child's family reads it.</summary>
    public static string? ForFamily(AttendanceNoticeRecord notice)
    {
        ArgumentNullException.ThrowIfNull(notice);
        return More(notice.Heard == HeardBy.FamilyPage ? notice : notice with { Note = null });
    }

    /// <summary>
    /// Who said it, how and when, and who wrote it down: "Ana Santos on their page, 7:05 AM", or "Ana Santos
    /// by phone, Dec 22, 4:10 PM, written down by Priya Nair". For nobody answering, who tried.
    /// </summary>
    public static string Source(AttendanceNoticeRecord notice, DateOnly today, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(notice);
        var when = When(notice.RecordedAtUtc, today, zone);
        return notice switch
        {
            { ToldBy: null } => Words.Of("Written down by {0}, {1}", notice.RecordedBy, when),
            { Heard: HeardBy.FamilyPage } => Words.Of("{0} on their page, {1}", notice.ToldBy, when),
            { Heard: HeardBy.Phone } => Words.Of("{0} by phone, {1}, written down by {2}", notice.ToldBy, when, notice.RecordedBy),
            { Heard: HeardBy.InPerson } => Words.Of("{0} in person, {1}, written down by {2}", notice.ToldBy, when, notice.RecordedBy),
            _ => Words.Of("{0} in a message, {1}, written down by {2}", notice.ToldBy, when, notice.RecordedBy),
        };
    }

    /// <summary>
    /// For one taken back, by whom and when, and when an absence ended early, from which day: "Taken back by
    /// Ana Santos, 7:40 AM." or "Back on Thursday, December 24, noted by Priya Nair, 7:40 AM.". Null for one that stands.
    /// </summary>
    public static string? TakenBack(AttendanceNoticeRecord notice, DateOnly today, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(notice);
        if (notice.TakenBackAtUtc is not { } utc)
        {
            return null;
        }
        return notice.IsTakenBack
            ? Words.Of("Taken back by {0}, {1}.", notice.TakenBackBy, When(utc, today, zone))
            : Words.Of("Back on {0}, noted by {1}, {2}.", Dates.Format(notice.TakenBackFrom ?? notice.FirstDay, "dddd, MMMM d"), notice.TakenBackBy, When(utc, today, zone));
    }

    /// <summary>The time, with its day when that isn't today.</summary>
    private static string When(DateTimeOffset utc, DateOnly today, TimeZoneInfo zone)
    {
        var at = TimeZoneInfo.ConvertTime(utc, zone);
        return DateOnly.FromDateTime(at.DateTime) == today ? Dates.Format(at, "h:mm tt") : Dates.Format(at, "MMM d, h:mm tt");
    }

    private static string Time(TimeOnly time) => Dates.Format(time, "h:mm tt");
}
