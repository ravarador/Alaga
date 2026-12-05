using Alaga.Data.Tenancy;

namespace Alaga.Data.Entities;

/// <summary>
/// A child's daily report sent to their family (Milestone 1.3, task 4): by the centre's scheduled
/// send, or by someone pressing send. Once a day's report is sent, the child's guardians see that
/// day's report on their own page; the email goes to each guardian with an email address. A
/// report can be sent again, which adds another row; the scheduled send skips a report already sent.
/// </summary>
public class ReportSend : ITenantOwned
{
    public Guid Id { get; set; }

    public Guid OrganisationId { get; set; }

    public Guid CentreId { get; set; }

    public Guid ChildId { get; set; }

    /// <summary>The day the report is for, in the centre's own calendar.</summary>
    public DateOnly Date { get; set; }

    public DateTimeOffset SentAtUtc { get; set; }

    /// <summary>Sent by the centre's scheduled send rather than by a person.</summary>
    public bool IsScheduled { get; set; }

    /// <summary>Who pressed send, or null for the scheduled send.</summary>
    public Guid? SentByUserId { get; set; }

    /// <summary>How many entries the report had when it was sent.</summary>
    public int EntryCount { get; set; }

    /// <summary>How many guardians it was emailed to.</summary>
    public int EmailCount { get; set; }
}
