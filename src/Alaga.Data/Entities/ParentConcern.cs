using Alaga.Data.Tenancy;
using Alaga.Ratios;

namespace Alaga.Data.Entities;

/// <summary>
/// An issue or a concern that a parent raised with a centre (gaps in the plan, task 11): on their own page,
/// or some other way and written down by whoever runs the centre. Never changed or deleted, which a trigger
/// enforces: what comes of it is a <see cref="ParentConcernEntry"/>, and so is that it was a mistake.
/// </summary>
public class ParentConcern : ITenantOwned
{
    public Guid Id { get; set; }

    public Guid OrganisationId { get; set; }

    public Guid CentreId { get; set; }

    /// <summary>The child it is about, or null when it is about the centre in general.</summary>
    public Guid? ChildId { get; set; }

    public Child? Child { get; set; }

    /// <summary>
    /// Who raised it, when they are on file. No foreign key: the concern outlives a contact who is taken off
    /// the last child they were on file for.
    /// </summary>
    public Guid? ContactId { get; set; }

    /// <summary>Their name then.</summary>
    public required string RaisedByName { get; set; }

    /// <summary>How they raised it.</summary>
    public ConcernWay Way { get; set; }

    /// <summary>When they did.</summary>
    public DateTimeOffset RaisedAtUtc { get; set; }

    public required string Text { get; set; }

    /// <summary>Kept from everyone but the organisation's owner, because it is about someone who runs the centre.</summary>
    public bool OwnerOnly { get; set; }

    /// <summary>The day by which the parent was to have a first answer, as the centre's policy had it then.</summary>
    public DateOnly AnswerDueOn { get; set; }

    public DateTimeOffset RecordedAtUtc { get; set; }

    /// <summary>Who wrote it down; null when the parent did, on their page.</summary>
    public string? RecordedByName { get; set; }

    public Guid? RecordedByUserId { get; set; }

    /// <summary>What was added to it since.</summary>
    public List<ParentConcernEntry> Entries { get; } = [];
}

/// <summary>
/// What came of a parent's concern (gaps in the plan, task 11): what the centre did, what it answered, what
/// the parent wrote back, and that it is closed. Never changed or deleted.
/// </summary>
public class ParentConcernEntry : ITenantOwned
{
    public Guid Id { get; set; }

    public Guid OrganisationId { get; set; }

    public Guid ConcernId { get; set; }

    public ConcernEntryKind Kind { get; set; }

    public string? Text { get; set; }

    /// <summary>How an answer was given; null for anything else.</summary>
    public ConcernWay? Way { get; set; }

    /// <summary>The day it happened, in the centre's calendar.</summary>
    public DateOnly HappenedOn { get; set; }

    public DateTimeOffset RecordedAtUtc { get; set; }

    public required string ByName { get; set; }

    public Guid? ByUserId { get; set; }
}
