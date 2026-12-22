using Alaga.Data.Tenancy;

namespace Alaga.Data.Entities;

/// <summary>
/// The incidents Alberta asks a licence holder to report (Alberta plan, task 9): the list in the
/// Child care licensing handbook (September 2025), Part 3 "Reporting incidents", with an injury and
/// an illness apart because only an injury is a critical incident by the Act's definition; "police
/// involvement", which the province's reporting page and the Act's definition add; and anything
/// else that may seriously affect a child's health or safety (Alta. Reg. 143/2008, Schedule 1,
/// s. 7(1)). Kept by name in the database, so the order here can change.
/// </summary>
public enum ReportableIncidentKind
{
    Death,

    /// <summary>An unexpected absence of a child from the program.</summary>
    MissingChild,

    /// <summary>Physical, sexual or emotional abuse, or neglect, or an allegation of it.</summary>
    AbuseOrNeglect,

    /// <summary>An accident or injury for which the program asks for emergency health care, or that keeps the child in hospital overnight.</summary>
    Injury,

    /// <summary>A serious illness for which the program asks for emergency health care, or that keeps the child in hospital overnight.</summary>
    Illness,

    /// <summary>An error in giving medication that leaves a child seriously injured or ill.</summary>
    MedicationError,

    /// <summary>An evacuation caused by an event that could affect the children's health or safety, not a drill or a false alarm.</summary>
    Evacuation,

    /// <summary>An unexpected closure of the program.</summary>
    Closure,

    /// <summary>An intruder on the premises who affects the children's well-being or safety.</summary>
    Intruder,

    /// <summary>A child removed from the program by a non-custodial parent or guardian.</summary>
    TakenWithoutCustody,

    /// <summary>A child does something that would be a criminal offence.</summary>
    OffenceByChild,

    /// <summary>A child left on the premises outside the program's hours.</summary>
    LeftAfterHours,

    /// <summary>Police involvement with a child or with the program.</summary>
    PoliceInvolvement,

    /// <summary>Anything else that may seriously affect a child's health or safety.</summary>
    Other,
}

/// <summary>
/// An incident at an Alberta centre that must be reported to the province (Alberta plan, task 9):
/// what kind it is, when it happened, when the licence holder became aware of it, what happened and
/// what was done straight away. What follows (the report, the parents, the police, the safety plan,
/// updates) is kept as <see cref="ReportableIncidentStep"/> rows beside it. Past events, so the
/// times are UTC. Rows are never changed or deleted: a correction is an update.
/// </summary>
public class ReportableIncident : ITenantOwned
{
    public const int MaxWhatHappenedLength = 4000;

    public const int MaxActionTakenLength = 2000;

    public const int MaxNameLength = 200;

    public Guid Id { get; set; }

    public Guid OrganisationId { get; set; }

    public Guid CentreId { get; set; }

    public ReportableIncidentKind Kind { get; set; }

    /// <summary>The police were already involved when it was recorded. If they come in later, that is a step.</summary>
    public bool PoliceInvolved { get; set; }

    /// <summary>It closed or disrupted the program while children were there, or put them at risk. Asked for the kinds where it isn't plain.</summary>
    public bool DisruptedCare { get; set; }

    public DateTimeOffset OccurredAtUtc { get; set; }

    /// <summary>When the licence holder became aware of it: the province's duties run from here.</summary>
    public DateTimeOffset AwareAtUtc { get; set; }

    public required string WhatHappened { get; set; }

    public required string ActionTaken { get; set; }

    public DateTimeOffset StartedAtUtc { get; set; }

    public required string StartedByName { get; set; }
}

/// <summary>What was done about a reportable incident, one row each.</summary>
public enum ReportableIncidentStepKind
{
    /// <summary>The parents of the children involved were told.</summary>
    ParentsTold,

    /// <summary>First reported to Child Care Licensing.</summary>
    Reported,

    /// <summary>The full written incident report was sent.</summary>
    WrittenReport,

    /// <summary>Reported to Child Intervention or the police, for a child believed to be at risk.</summary>
    ChildInterventionTold,

    /// <summary>Reported to a police officer as a possible criminal offence.</summary>
    PoliceTold,

    /// <summary>The police became involved after the incident was recorded.</summary>
    PoliceInvolved,

    /// <summary>The licensing officer asked for a safety plan, or for another measure (the Act, s. 8.1).</summary>
    SafetyPlanAskedFor,

    /// <summary>The licensing officer approved the safety plan or measure.</summary>
    SafetyPlanApproved,

    /// <summary>The parents of every child were told what type of critical incident happened.</summary>
    EveryParentTold,

    /// <summary>The approved safety plan or measure was put in place and posted at the centre.</summary>
    SafetyPlanPosted,

    /// <summary>The parents of every child were told that the safety plan or measure is posted.</summary>
    EveryParentToldOfPosting,

    /// <summary>An update: more of what happened, or what was done since. Any number.</summary>
    Update,
}

/// <summary>
/// One thing done about a reportable incident (Alberta plan, task 9): when it was done, any
/// reference (a report number, an officer's name), a note, and who recorded it. A step that doesn't
/// always apply can be recorded as not needed, and as done if it turns out to be. Each kind but
/// <see cref="ReportableIncidentStepKind.Update"/> is recorded once either way. Rows are never
/// changed or deleted.
/// </summary>
public class ReportableIncidentStep : ITenantOwned
{
    public const int MaxReferenceLength = 100;

    public const int MaxNoteLength = 2000;

    public Guid Id { get; set; }

    public Guid OrganisationId { get; set; }

    public Guid CentreId { get; set; }

    public Guid ReportableIncidentId { get; set; }

    public ReportableIncidentStepKind Kind { get; set; }

    /// <summary>The step doesn't apply to this incident: nobody did it, and <see cref="DoneAtUtc"/> is when that was decided.</summary>
    public bool NotNeeded { get; set; }

    public DateTimeOffset DoneAtUtc { get; set; }

    public string? Reference { get; set; }

    public string? Note { get; set; }

    public DateTimeOffset RecordedAtUtc { get; set; }

    public required string RecordedByName { get; set; }
}
