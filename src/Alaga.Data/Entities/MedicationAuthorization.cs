using Alaga.Data.Tenancy;

namespace Alaga.Data.Entities;

/// <summary>
/// A guardian's written authorization for the centre to give their child a medication (Milestone
/// 1.6, task 4; O. Reg. 137/15, s. 40(1)(d)): the medication, the amount, the times of day and the
/// dates it covers, signed by the guardian typing their name. It is never changed: a director can
/// only end it, and a different medication, amount or schedule is a new authorization. A trigger
/// enforces both, and every change is in the audit log.
/// </summary>
public class MedicationAuthorization : ITenantOwned
{
    public const int MaxNameLength = 200;

    public Guid Id { get; set; }

    public Guid OrganisationId { get; set; }

    public Guid CentreId { get; set; }

    public Guid ChildId { get; set; }

    public required string Medication { get; set; }

    /// <summary>How much to give each time, as the guardian wrote it.</summary>
    public required string Amount { get; set; }

    /// <summary>
    /// The times of day to give it, local to the centre's time zone, in order: "09:00,13:30"
    /// (see <see cref="Alaga.Ratios.MedicationRules.FormatTimes"/>).
    /// </summary>
    public required string Times { get; set; }

    public string? Instructions { get; set; }

    /// <summary>The first day it covers, in the centre's calendar.</summary>
    public DateOnly StartsOn { get; set; }

    /// <summary>The last day it covers.</summary>
    public DateOnly EndsOn { get; set; }

    public DateTimeOffset AuthorizedAtUtc { get; set; }

    /// <summary>The name the guardian typed to sign it, kept as typed.</summary>
    public required string AuthorizedByName { get; set; }

    /// <summary>The guardian's relationship to the child when they signed, for example "Mother".</summary>
    public string? AuthorizedByRelationship { get; set; }

    /// <summary>The guardian's contact record. No foreign key: the authorization outlives the contact.</summary>
    public Guid? AuthorizedByContactId { get; set; }

    /// <summary>The guardian's account. No foreign key: the authorization outlives the account.</summary>
    public Guid? AuthorizedByUserId { get; set; }

    /// <summary>When a director ended it, if they did. Ended, it covers no more days.</summary>
    public DateTimeOffset? EndedAtUtc { get; set; }

    /// <summary>Who ended it, kept as it was.</summary>
    public string? EndedByName { get; set; }

    public Guid? EndedByUserId { get; set; }
}
