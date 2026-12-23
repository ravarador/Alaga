using Alaga.Data.Tenancy;
using Alaga.Ratios;

namespace Alaga.Data.Entities;

/// <summary>
/// An activity away from the centre that families are asked about (gaps in the plan, task 5): once, on
/// one day, or a place the children go to regularly. What it says is what parents sign, so it never
/// changes: a director ends it, and when something about it changed, writes a new one that takes its
/// place and asks every family again. A trigger enforces that.
/// </summary>
public class Outing : ITenantOwned
{
    public Guid Id { get; set; }

    public Guid OrganisationId { get; set; }

    public Guid CentreId { get; set; }

    public OutingKind Kind { get; set; }

    /// <summary>Where they go: "Calgary Zoo".</summary>
    public required string Place { get; set; }

    /// <summary>What they do there.</summary>
    public required string Activity { get; set; }

    /// <summary>The day, in the centre's calendar; null for a regular one.</summary>
    public DateOnly? Day { get; set; }

    public TimeOnly? LeavesAt { get; set; }

    public TimeOnly? BackAt { get; set; }

    /// <summary>For a regular one, how often they go and for how long.</summary>
    public string? HowOften { get; set; }

    public required string Transportation { get; set; }

    public required string Supervision { get; set; }

    /// <summary>How a parent reaches the staff while they are out.</summary>
    public required string Contact { get; set; }

    public string? Note { get; set; }

    /// <summary>The rooms whose children go.</summary>
    public List<OutingRoom> Rooms { get; } = [];

    /// <summary>The one this took the place of, whose consents no longer count.</summary>
    public Guid? ReplacesId { get; set; }

    public DateTimeOffset CreatedAtUtc { get; set; }

    public required string CreatedByName { get; set; }

    public Guid? CreatedByUserId { get; set; }

    /// <summary>When the families who hadn't answered were last reminded.</summary>
    public DateTimeOffset? RemindedAtUtc { get; set; }

    /// <summary>When a director called it off, ended it, or put another in its place.</summary>
    public DateTimeOffset? EndedAtUtc { get; set; }

    public string? EndedByName { get; set; }

    /// <summary>What a parent signs.</summary>
    public OutingPlan ToPlan() =>
        new(Kind, Place, Activity, Day, LeavesAt, BackAt, HowOften, Transportation, Supervision, Contact, Note);
}

/// <summary>A room whose children go on an outing.</summary>
public class OutingRoom : ITenantOwned
{
    public Guid Id { get; set; }

    public Guid OrganisationId { get; set; }

    /// <summary>The outing's centre, which is the room's too.</summary>
    public Guid CentreId { get; set; }

    public Guid OutingId { get; set; }

    public Guid RoomId { get; set; }
}

/// <summary>
/// What a child's parent said about an outing: the child may go, or stays at the centre (gaps in the
/// plan, task 5). Signed in the app by typing their name, or on paper and typed in by a director. Rows
/// are never changed or deleted: whatever the parent signs next is a new one, and the latest stands.
/// </summary>
public class OutingConsent : ITenantOwned
{
    public const int MaxRelationshipLength = 100;

    public Guid Id { get; set; }

    public Guid OrganisationId { get; set; }

    public Guid OutingId { get; set; }

    public Guid ChildId { get; set; }

    public bool MayGo { get; set; }

    /// <summary>The name they signed with, as typed.</summary>
    public required string SignedByName { get; set; }

    /// <summary>Who they are to the child, when they signed in the app: "Mother".</summary>
    public string? SignedByRelationship { get; set; }

    /// <summary>The day they signed, in the centre's calendar.</summary>
    public DateOnly SignedOn { get; set; }

    /// <summary>The parent's account, when they signed in the app. No foreign key: the consent outlives it.</summary>
    public Guid? SignedByUserId { get; set; }

    public DateTimeOffset RecordedAtUtc { get; set; }

    /// <summary>The director who typed in a form signed on paper; null when the parent signed in the app.</summary>
    public string? RecordedByName { get; set; }

    public Guid? RecordedByUserId { get; set; }

    public OutingAnswer ToAnswer() => new(MayGo, SignedOn, RecordedAtUtc, SignedByName, SignedByRelationship, RecordedByName);
}
