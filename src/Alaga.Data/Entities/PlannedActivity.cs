using Alaga.Data.Tenancy;

namespace Alaga.Data.Entities;

/// <summary>
/// An activity planned for a room on a day (Milestone 3.2, task 1): the weekly planner. It can show
/// foundations of "How does learning happen?" it means to support. Once it is done (task 2), it goes
/// into the reports of the children who took part.
/// </summary>
public class PlannedActivity : ITenantOwned
{
    public const int MaxTitleLength = 200;

    public const int MaxDescriptionLength = 1000;

    public const int MaxNameLength = 200;

    public Guid Id { get; set; }

    public Guid OrganisationId { get; set; }

    public Guid CentreId { get; set; }

    public Guid RoomId { get; set; }

    /// <summary>The day it is planned for, local to the centre.</summary>
    public DateOnly Day { get; set; }

    public string Title { get; set; } = "";

    public string? Description { get; set; }

    /// <summary>The foundations it means to support; none is allowed.</summary>
    public LearningFoundation Foundations { get; set; }

    public DateTimeOffset PlannedAtUtc { get; set; }

    public string PlannedByName { get; set; } = "";

    /// <summary>
    /// When it was marked done (task 2), in UTC; it then has a report entry for each child who took
    /// part (<see cref="ReportEntry.PlannedActivityId"/>). Marked once: two people marking it at
    /// once can't both put it in the reports.
    /// </summary>
    public DateTimeOffset? DoneAtUtc { get; set; }

    /// <summary>Who marked it done.</summary>
    public string? DoneByName { get; set; }
}
