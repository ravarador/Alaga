using System.Text.Json;
using System.Text.Json.Serialization;
using Alaga.Data.Tenancy;
using Alaga.Ratios;

namespace Alaga.Data.Entities;

/// <summary>
/// A day, or several in a row, on which a centre isn't as usual: closed, closing early, without school,
/// or with an event (gaps in the plan, task 7). A director can change one, and take it out; the row stays
/// then, because families who were told about it have to hear that it is off. The audit log keeps what it
/// said before.
/// </summary>
public class CalendarDay : ITenantOwned
{
    private static readonly JsonSerializerOptions Json = new()
    {
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public Guid Id { get; set; }

    public Guid OrganisationId { get; set; }

    public Guid CentreId { get; set; }

    public CalendarKind Kind { get; set; }

    /// <summary>The first day, in the centre's calendar.</summary>
    public DateOnly FirstDay { get; set; }

    /// <summary>The last day; the first one again for a single day.</summary>
    public DateOnly LastDay { get; set; }

    /// <summary>When an event starts, in the centre's time.</summary>
    public TimeOnly? StartsAt { get; set; }

    /// <summary>When the centre closes that day, or an event ends.</summary>
    public TimeOnly? EndsAt { get; set; }

    /// <summary>Why, or what. A holiday from Alaga's list by its English name, which shows in the reader's language.</summary>
    public required string Title { get; set; }

    public string? Note { get; set; }

    /// <summary>For a closing nobody saw coming, such as a storm.</summary>
    public bool IsUnplanned { get; set; }

    /// <summary>The rooms it is about; none for the whole centre.</summary>
    public List<CalendarDayRoom> Rooms { get; } = [];

    public DateTimeOffset CreatedAtUtc { get; set; }

    public required string CreatedByName { get; set; }

    /// <summary>When what it says was last changed, or null.</summary>
    public DateTimeOffset? ChangedAtUtc { get; set; }

    public string? ChangedByName { get; set; }

    /// <summary>When families were last told about it, or that it is off.</summary>
    public DateTimeOffset? ToldAtUtc { get; set; }

    /// <summary>
    /// What they were told then, as JSON (<see cref="ToldEntry"/>). Whoever was told has to hear of a change,
    /// even when it is about other rooms now. Null when families know nothing of it, or that it is off.
    /// </summary>
    public string? ToldAs { get; set; }

    /// <summary>When a director took it out of the calendar.</summary>
    public DateTimeOffset? RemovedAtUtc { get; set; }

    public string? RemovedByName { get; set; }

    /// <summary>What families were last told.</summary>
    public CalendarEntry? ToldEntry() => ToldAs is null ? null : JsonSerializer.Deserialize<CalendarEntry>(ToldAs, Json);

    /// <summary>Notes that families know what it says now, or that it is off.</summary>
    public void Tell(DateTimeOffset at) => (ToldAtUtc, ToldAs) = (at, RemovedAtUtc is null ? JsonSerializer.Serialize(ToEntry(), Json) : null);

    /// <summary>What it says.</summary>
    public CalendarEntry ToEntry() =>
        new(Id, Kind, FirstDay, LastDay, Title, StartsAt, EndsAt, Note, Rooms.Count == 0 ? null : [.. Rooms.Select(r => r.RoomId)], IsUnplanned);
}

/// <summary>A room a day in the calendar is about, when it isn't about the whole centre.</summary>
public class CalendarDayRoom : ITenantOwned
{
    public Guid Id { get; set; }

    public Guid OrganisationId { get; set; }

    /// <summary>The day's centre, which is the room's too.</summary>
    public Guid CentreId { get; set; }

    public Guid CalendarDayId { get; set; }

    public Guid RoomId { get; set; }
}
