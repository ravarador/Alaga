using Alaga.Data.Tenancy;

namespace Alaga.Data.Entities;

/// <summary>
/// The five kinds of serious occurrence in O. Reg. 137/15, s. 1(1), "serious occurrence", clauses
/// (a) to (e), in the order of the categories in the Child Care Centre Licensing Manual's appendix
/// "Reportable serious occurrences" (ontario.ca, read Dec 6, 2026).
/// </summary>
public enum SeriousOccurrenceCategory
{
    /// <summary>Category 1, s. 1(1)(a): the death of a child who received child care at the centre.</summary>
    Death,

    /// <summary>Category 2, s. 1(1)(b): abuse, neglect or an allegation of abuse or neglect of a child while receiving child care.</summary>
    AbuseOrNeglect,

    /// <summary>Category 3, s. 1(1)(c): a life-threatening injury to or illness of a child who receives child care.</summary>
    LifeThreateningInjuryOrIllness,

    /// <summary>Category 4, s. 1(1)(d): a child goes missing or is temporarily unsupervised.</summary>
    MissingOrUnsupervised,

    /// <summary>Category 5, s. 1(1)(e): an unplanned disruption of normal operations that poses a risk to the children.</summary>
    UnplannedDisruption,
}

/// <summary>
/// A serious occurrence at a centre (Milestone 3.5, task 1): what kind it is, when it happened,
/// when the licensee or supervisor became aware of it (the 24 hours to report it to the ministry
/// run from then, O. Reg. 137/15, s. 38(1)(b)), what happened and what was done straight away.
/// What follows (the report to the ministry, the children's aid society, the families, the posting,
/// updates) is kept as <see cref="SeriousOccurrenceStep"/> rows beside it. Past events, so the
/// times are UTC. Rows are never changed or deleted: a correction is an update.
/// </summary>
public class SeriousOccurrence : ITenantOwned
{
    public const int MaxSubcategoryLength = 100;

    public const int MaxWhatHappenedLength = 4000;

    public const int MaxActionTakenLength = 2000;

    public const int MaxNameLength = 200;

    public Guid Id { get; set; }

    public Guid OrganisationId { get; set; }

    public Guid CentreId { get; set; }

    public SeriousOccurrenceCategory Category { get; set; }

    /// <summary>The licensing manual's sub-category, where the category has them (for example "Fire").</summary>
    public string? Subcategory { get; set; }

    public DateTimeOffset OccurredAtUtc { get; set; }

    /// <summary>When the licensee or supervisor became aware of it: the 24 hours run from here.</summary>
    public DateTimeOffset AwareAtUtc { get; set; }

    public required string WhatHappened { get; set; }

    public required string ActionTaken { get; set; }

    public DateTimeOffset StartedAtUtc { get; set; }

    public required string StartedByName { get; set; }
}

/// <summary>What was done about a serious occurrence, one row each.</summary>
public enum SeriousOccurrenceStepKind
{
    /// <summary>Reported to the ministry (an inspector or program adviser), s. 38(1)(b). Once.</summary>
    MinistryReported,

    /// <summary>Reported to the children's aid society, for abuse or neglect. Once.</summary>
    ChildrenAidReported,

    /// <summary>The families of the children involved were told. Once.</summary>
    FamiliesTold,

    /// <summary>The summary of the report and the action taken was posted, s. 38(1)(c). Once.</summary>
    Posted,

    /// <summary>An update: more of what happened, or what was done since. Any number.</summary>
    Update,
}

/// <summary>
/// One thing done about a serious occurrence (Milestone 3.5, task 1): when it was done, any
/// reference (the ministry's report number, the children's aid worker), a note, and who recorded
/// it. Each kind but <see cref="SeriousOccurrenceStepKind.Update"/> is recorded once. Rows are
/// never changed or deleted.
/// </summary>
public class SeriousOccurrenceStep : ITenantOwned
{
    public const int MaxReferenceLength = 100;

    public const int MaxNoteLength = 2000;

    public Guid Id { get; set; }

    public Guid OrganisationId { get; set; }

    public Guid CentreId { get; set; }

    public Guid SeriousOccurrenceId { get; set; }

    public SeriousOccurrenceStepKind Kind { get; set; }

    public DateTimeOffset DoneAtUtc { get; set; }

    public string? Reference { get; set; }

    public string? Note { get; set; }

    public DateTimeOffset RecordedAtUtc { get; set; }

    public required string RecordedByName { get; set; }
}

/// <summary>
/// The summary of a serious occurrence's report and of the action taken, for posting at the
/// centre (Milestone 3.5, task 2; O. Reg. 137/15, s. 38(1)(c)). Written for anyone to read, so it
/// is kept apart from what happened, which may name children. The newest stands; earlier ones
/// are kept. Rows are never changed or deleted.
/// </summary>
public class SeriousOccurrenceNotice : ITenantOwned
{
    public const int MaxSummaryLength = 2000;

    public const int MaxActionTakenLength = 2000;

    public Guid Id { get; set; }

    public Guid OrganisationId { get; set; }

    public Guid CentreId { get; set; }

    public Guid SeriousOccurrenceId { get; set; }

    public required string Summary { get; set; }

    public required string ActionTaken { get; set; }

    public DateTimeOffset PreparedAtUtc { get; set; }

    public required string PreparedByName { get; set; }
}
