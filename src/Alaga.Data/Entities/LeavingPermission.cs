using Alaga.Data.Tenancy;
using Alaga.Ratios;

namespace Alaga.Data.Entities;

/// <summary>
/// A parent's permission for their child to leave the centre with nobody from the pickup list
/// (Alberta plan, task 18): for school, or on their own, from a local time; or that it has ended. Rows
/// are never changed or deleted: what a parent says next is a new row, and for each of the two the
/// latest one stands. A child with none leaves only with someone on their pickup list.
/// </summary>
/// <remarks>
/// In Ontario a child may be released only "to individuals specified by a child's parent" or "in
/// accordance with written permission from a child's parent to release the child from the program at a
/// specified time without supervision" (O. Reg. 137/15, s. 50(a), read on ontario.ca on December 22,
/// 2026), so a permission always has its time. No provision about it was found in Alberta's
/// regulation (Alta. Reg. 143/2008) or licensing handbook.
/// </remarks>
public class LeavingPermission : ITenantOwned
{
    public const int MaxHowLength = 200;

    public const int MaxNameLength = 200;

    public Guid Id { get; set; }

    public Guid OrganisationId { get; set; }

    /// <summary>The centre the child may leave: a permission doesn't follow a child who moves to another one.</summary>
    public Guid CentreId { get; set; }

    public Guid ChildId { get; set; }

    public LeavingFor LeavesFor { get; set; }

    /// <summary>True when the parent allows it; false when an earlier permission has ended.</summary>
    public bool IsGiven { get; set; }

    /// <summary>
    /// The local time: for school, about when the child leaves; on their own, the earliest they may.
    /// Null when the permission has ended.
    /// </summary>
    public TimeOnly? LeavesAt { get; set; }

    /// <summary>What staff should know: which school and bus, who walks with them, which days.</summary>
    public string? How { get; set; }

    /// <summary>Who in the family said so, and how, for example "Ana Santos, on the enrolment form".</summary>
    public string GivenBy { get; set; } = "";

    public DateTimeOffset RecordedAtUtc { get; set; }

    public string RecordedByName { get; set; } = "";
}
