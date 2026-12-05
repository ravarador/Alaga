using Alaga.Data.Tenancy;

namespace Alaga.Data.Entities;

/// <summary>
/// A supply alert sent to a child's family as soon as it was recorded (Milestone 1.3, task 5),
/// such as "diapers running low". One row per alert entry, so an alert is never sent twice; a
/// correction of an alert is an entry of its own and is sent as an update. The alert shows on the
/// guardians' page from then on, and each guardian with an email address gets it by email.
/// </summary>
public class SupplyAlertSend : ITenantOwned
{
    public Guid Id { get; set; }

    public Guid OrganisationId { get; set; }

    public Guid CentreId { get; set; }

    public Guid ChildId { get; set; }

    /// <summary>The supply alert entry that was sent.</summary>
    public Guid ReportEntryId { get; set; }

    public DateTimeOffset SentAtUtc { get; set; }

    /// <summary>How many guardians it was emailed to.</summary>
    public int EmailCount { get; set; }
}
