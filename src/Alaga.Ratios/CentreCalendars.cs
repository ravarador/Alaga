using System.Text.Json.Serialization;
using Alaga.Ratios.Localization;

namespace Alaga.Ratios;

/// <summary>What is different about a day at a centre (gaps in the plan, task 7). Stored by name.</summary>
public enum CalendarKind
{
    /// <summary>Nobody comes: a holiday, a training day, a storm.</summary>
    Closed,

    /// <summary>The centre closes before its usual time.</summary>
    ClosesEarly,

    /// <summary>The children's schools are closed, so whoever comes before and after school comes for the whole day.</summary>
    NoSchool,

    /// <summary>Something to know about that changes nothing else: a picture day, a potluck.</summary>
    Event,
}

/// <summary>One day in a centre's calendar, or several in a row, about the whole centre or some of its rooms.</summary>
/// <param name="Title">Why, or what: "Christmas Day", "Staff training", "Picture day".</param>
/// <param name="StartsAt">When an event starts, in the centre's time.</param>
/// <param name="EndsAt">When the centre closes that day, or an event ends.</param>
/// <param name="RoomIds">The rooms it is about; none for the whole centre.</param>
/// <param name="IsUnplanned">For a closing nobody saw coming, such as a storm.</param>
public sealed record CalendarEntry(
    Guid Id, CalendarKind Kind, DateOnly FirstDay, DateOnly LastDay, string Title,
    TimeOnly? StartsAt = null, TimeOnly? EndsAt = null, string? Note = null, IReadOnlyList<Guid>? RoomIds = null, bool IsUnplanned = false)
{
    [JsonIgnore]
    public bool IsForWholeCentre => RoomIds is not { Count: > 0 };

    public bool IsOn(DateOnly day) => FirstDay <= day && day <= LastDay;

    /// <summary>Whether it is about a room's children. With no room, only what is about the whole centre is.</summary>
    public bool IsAbout(Guid? roomId) => IsForWholeCentre || (roomId is { } room && RoomIds!.Contains(room));

    /// <summary>Whether a family reads the same in both, whichever rooms they are about.</summary>
    public bool ReadsLike(CalendarEntry other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return (Kind, FirstDay, LastDay, Title, StartsAt, EndsAt, Note) == (other.Kind, other.FirstDay, other.LastDay, other.Title, other.StartsAt, other.EndsAt, other.Note);
    }

    public bool IsAboutTheSameRooms(CalendarEntry other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return (RoomIds ?? []).ToHashSet().SetEquals(other.RoomIds ?? []);
    }
}

/// <summary>
/// The days a centre isn't as usual, and what that does to when its children come (gaps in the plan, task
/// 7): the tablets, Attendance, the staff schedule, Alberta's monthly claim and what families are told all
/// go by it.
/// </summary>
public sealed class CentreCalendar(IEnumerable<CalendarEntry> entries)
{
    public static readonly CentreCalendar Empty = new([]);

    /// <summary>All of it, by day; on one day a closing comes first.</summary>
    public IReadOnlyList<CalendarEntry> Entries { get; } =
        [.. entries.OrderBy(e => e.FirstDay).ThenBy(e => e.Kind).ThenBy(e => e.StartsAt).ThenBy(e => e.Title, StringComparer.CurrentCultureIgnoreCase)];

    /// <summary>What a day has for the whole centre, and for a room's children when there is one.</summary>
    public IEnumerable<CalendarEntry> On(DateOnly day, Guid? roomId = null) => Entries.Where(e => e.IsOn(day) && e.IsAbout(roomId)).OrderBy(e => e.Kind);

    /// <summary>Why a room is closed on a day, or without one the whole centre; null when it is open.</summary>
    public CalendarEntry? Closing(DateOnly day, Guid? roomId = null) => On(day, roomId).FirstOrDefault(e => e.Kind == CalendarKind.Closed);

    public bool IsClosed(DateOnly day, Guid? roomId = null) => Closing(day, roomId) is not null;

    /// <summary>When it closes on a day it closes early, the earliest if there are two; otherwise null.</summary>
    public TimeOnly? ClosesEarlyAt(DateOnly day, Guid? roomId = null) => On(day, roomId).Where(e => e.Kind == CalendarKind.ClosesEarly).Min(e => e.EndsAt);

    public bool HasNoSchool(DateOnly day, Guid? roomId = null) => On(day, roomId).Any(e => e.Kind == CalendarKind.NoSchool);

    /// <summary>
    /// The visits of a child who usually makes these on that day of the week: none on a closed day, one long
    /// one for a child who comes before and after school when there is no school, and none past an early closing.
    /// </summary>
    /// <remarks>
    /// Alaga doesn't know when a child who comes only after school, or only before it, comes on a day without
    /// school, so their usual time stays.
    /// </remarks>
    public IReadOnlyList<DayVisit> Visits(DateOnly day, Guid? roomId, IReadOnlyList<DayVisit> usual)
    {
        ArgumentNullException.ThrowIfNull(usual);
        if (usual.Count == 0 || IsClosed(day, roomId))
        {
            return [];
        }
        var visits = usual.Count > 1 && HasNoSchool(day, roomId) ? [new DayVisit(usual[0].From, usual[^1].Until)] : usual;
        return ClosesEarlyAt(day, roomId) is { } closes
            ? [.. visits.Where(v => v.From < closes).Select(v => v.Until > closes ? v with { Until = closes } : v)]
            : visits;
    }
}

/// <summary>A day or several in a row as a director types them in.</summary>
/// <param name="LastDay">The last of several; null for one day.</param>
public sealed record CalendarInput(
    CalendarKind Kind, DateOnly? FirstDay, DateOnly? LastDay, string? Title,
    TimeOnly? StartsAt = null, TimeOnly? EndsAt = null, string? Note = null, bool IsUnplanned = false);

/// <summary>
/// What a day in the calendar needs. The limits are Alaga's, not a regulation's.
/// </summary>
/// <remarks>
/// Ontario: a centre's parent handbook has to give "the times when the services are offered and the holidays
/// observed" (O. Reg. 137/15, s. 45(1)(a)(ii), read on ontario.ca on December 23, 2026). In Alberta no rule
/// about closed days was found in the regulation or the licensing handbook, but an "unexpected program
/// closure" is a reportable incident (Child care licensing handbook, facility-based programs, September 2025),
/// and a program gets no advance on the Affordability Grant for a month with planned closures (Funding
/// Guide, June 2026, "Monthly claim advance").
/// </remarks>
public static class CalendarRules
{
    public const int MaxTitleLength = 100;

    public const int MaxNoteLength = 500;

    public const int MaxNameLength = 200;

    /// <summary>How long one closing can be: a preschool's whole summer.</summary>
    public const int MaxDays = 100;

    /// <summary>How far back a day can be added: a storm last month still counts for the claim.</summary>
    public const int MaxDaysBack = 366;

    /// <summary>How far ahead: the rest of this year and the next.</summary>
    public const int MaxYearsAhead = 2;

    /// <summary>A copy without blanks around the words, and without what its kind doesn't have.</summary>
    public static CalendarInput Tidy(CalendarInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        return input with
        {
            LastDay = input.LastDay ?? input.FirstDay,
            Title = input.Title?.Trim() ?? "",
            StartsAt = input.Kind == CalendarKind.Event ? input.StartsAt : null,
            EndsAt = input.Kind is CalendarKind.Event or CalendarKind.ClosesEarly ? input.EndsAt : null,
            Note = string.IsNullOrWhiteSpace(input.Note) ? null : input.Note.Trim(),
            IsUnplanned = input.IsUnplanned && input.Kind is CalendarKind.Closed or CalendarKind.ClosesEarly,
        };
    }

    /// <summary>What is missing or wrong in a tidied day, in words for the director, or null.</summary>
    /// <param name="opensAt">The centre's opening time, if it has one: it can only close early while it is open.</param>
    public static string? Check(CalendarInput input, DateOnly today, TimeOnly? opensAt = null, TimeOnly? closesAt = null)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (input.FirstDay is not { } first || input.LastDay is not { } last)
        {
            return Words.Of("Choose the day.");
        }
        if (last < first)
        {
            return Words.Of("The last day can't be before the first.");
        }
        if (last.DayNumber - first.DayNumber >= MaxDays)
        {
            return Words.Of("That can be {0} days at most. For a longer one, add the rest separately.", MaxDays);
        }
        if (first < today.AddDays(-MaxDaysBack))
        {
            return Words.Of("That day is more than a year ago.");
        }
        if (last > today.AddYears(MaxYearsAhead))
        {
            return Words.Of("Choose a day within two years from now.");
        }
        if (input.Kind == CalendarKind.ClosesEarly)
        {
            if (input.EndsAt is not { } closes)
            {
                return Words.Of("Enter when the centre closes that day.");
            }
            if (opensAt is { } from && closesAt is { } until && from < until && (closes <= from || closes >= until))
            {
                return Words.Of("The centre is open from {0} to {1}: enter a time in between.", Time(from), Time(until));
            }
        }
        if (input.Kind == CalendarKind.Event && input.EndsAt is { } ends)
        {
            if (input.StartsAt is not { } starts)
            {
                return Words.Of("Enter when the event starts as well.");
            }
            if (ends <= starts)
            {
                return Words.Of("The event has to end after it starts.");
            }
        }
        return input switch
        {
            { Title: null or "", Kind: CalendarKind.Event } => Words.Of("Say what the event is."),
            { Title: null or "" } => Words.Of("Say why, such as the name of the holiday."),
            { Title.Length: > MaxTitleLength } => Words.Of("Say it in {0} characters at most. The rest can go under Good to know.", MaxTitleLength),
            { Note.Length: > MaxNoteLength } => Words.Of("The note can be at most {0} characters.", MaxNoteLength),
            _ => null,
        };
    }

    private static string Time(TimeOnly time) => Dates.Format(time, "h:mm tt");
}

/// <summary>The calendar in words: the same in the office, on the tablet, on a family's page and in emails.</summary>
public static class CalendarWords
{
    public static string Kind(CalendarKind kind) => kind switch
    {
        CalendarKind.Closed => Words.Of("Closed"),
        CalendarKind.ClosesEarly => Words.Of("Closes early"),
        CalendarKind.NoSchool => Words.Of("No school"),
        _ => Words.Of("Event"),
    };

    /// <summary>Why, or what. A holiday from Alaga's own list is kept in English, and shows in the reader's language.</summary>
    public static string Title(CalendarEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return Words.Of(entry.Title);
    }

    /// <summary>"Friday, December 25", or "Thursday, December 24 to Friday, January 1, 2027": with the year when it isn't this one.</summary>
    public static string When(CalendarEntry entry, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return entry.FirstDay == entry.LastDay ? DayOf(entry.FirstDay, today) : Words.Of("{0} to {1}", DayOf(entry.FirstDay, today), DayOf(entry.LastDay, today));
    }

    /// <summary>Beside its day: "Closed: Christmas Day", "Closes at 1:30 PM: Christmas Eve", or "Potluck, 5:00 PM to 7:00 PM".</summary>
    public static string What(CalendarEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return entry switch
        {
            { Kind: CalendarKind.Closed } => Words.Of("Closed: {0}", Title(entry)),
            { Kind: CalendarKind.ClosesEarly, EndsAt: { } closes } => Words.Of("Closes at {0}: {1}", Time(closes), Title(entry)),
            { Kind: CalendarKind.NoSchool } => Words.Of("No school: {0}", Title(entry)),
            { StartsAt: { } starts, EndsAt: { } ends } => Words.Of("{0}, {1} to {2}", Title(entry), Time(starts), Time(ends)),
            { StartsAt: { } starts } => Words.Of("{0}, {1}", Title(entry), Time(starts)),
            _ => Title(entry),
        };
    }

    /// <summary>For one that isn't about the whole centre: "Only for: Toddler Room".</summary>
    public static string OnlyFor(IEnumerable<string> roomNames) => Words.Of("Only for: {0}", string.Join(", ", roomNames));

    /// <summary>What is said about an entry, with its rooms when it isn't about the whole centre: "Closed: Staff training (Only for: Toddler Room)".</summary>
    /// <param name="rooms">The centre's rooms, in the order to name them.</param>
    public static string WithRooms(string text, CalendarEntry entry, IEnumerable<(Guid Id, string Name)> rooms)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return entry.IsForWholeCentre ? text : $"{text} ({OnlyFor(rooms.Where(r => entry.RoomIds!.Contains(r.Id)).Select(r => r.Name))})";
    }

    /// <summary>On the day itself: "Closed today: Christmas Day".</summary>
    public static string Today(CalendarEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return entry switch
        {
            { Kind: CalendarKind.Closed } => Words.Of("Closed today: {0}", Title(entry)),
            { Kind: CalendarKind.ClosesEarly, EndsAt: { } closes } => Words.Of("Closes at {0} today: {1}", Time(closes), Title(entry)),
            { Kind: CalendarKind.NoSchool } => Words.Of("No school today: {0}", Title(entry)),
            _ => Words.Of("Today: {0}", What(entry)),
        };
    }

    /// <summary>All of it in one line: "Closed on Friday, December 25: Christmas Day".</summary>
    public static string Line(CalendarEntry entry, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var (first, last, title) = (DayOf(entry.FirstDay, today), DayOf(entry.LastDay, today), Title(entry));
        return (entry, entry.FirstDay == entry.LastDay) switch
        {
            ({ Kind: CalendarKind.Closed }, true) => Words.Of("Closed on {0}: {1}", first, title),
            ({ Kind: CalendarKind.Closed }, _) => Words.Of("Closed from {0} to {1}: {2}", first, last, title),
            ({ Kind: CalendarKind.ClosesEarly, EndsAt: { } closes }, true) => Words.Of("Closes at {0} on {1}: {2}", Time(closes), first, title),
            ({ Kind: CalendarKind.ClosesEarly, EndsAt: { } closes }, _) => Words.Of("Closes at {0} from {1} to {2}: {3}", Time(closes), first, last, title),
            ({ Kind: CalendarKind.NoSchool }, true) => Words.Of("No school on {0}: {1}", first, title),
            ({ Kind: CalendarKind.NoSchool }, _) => Words.Of("No school from {0} to {1}: {2}", first, last, title),
            _ => Words.Of("{0}: {1}", When(entry, today), What(entry)),
        };
    }

    /// <summary>"Friday, December 25", with the year when it isn't this one.</summary>
    public static string DayOf(DateOnly day, DateOnly today) => Dates.Format(day, day.Year == today.Year ? "dddd, MMMM d" : "dddd, MMMM d, yyyy");

    private static string Time(TimeOnly time) => Dates.Format(time, "h:mm tt");
}
