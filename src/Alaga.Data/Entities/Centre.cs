using Alaga.Data.Rules;
using Alaga.Data.Tenancy;

namespace Alaga.Data.Entities;

/// <summary>
/// One licensed childcare centre belonging to an organisation. Its province picks the rule pack
/// that sets its rooms' ratios. Its opening hours (Milestone 1.2, task 1) set when reduced ratios
/// may apply.
/// </summary>
public class Centre : ITenantOwned
{
    public Guid Id { get; set; }

    public Guid OrganisationId { get; set; }

    public Organisation Organisation { get; set; } = null!;

    public required string Name { get; set; }

    /// <summary>The two-letter province code whose rules apply, for example "ON".</summary>
    public string Province { get; set; } = Provinces.Ontario;

    /// <summary>
    /// The centre's time zone, as an IANA id such as "America/Toronto". Opening and closing times
    /// are local times in it, so they stay right across daylight saving changes.
    /// </summary>
    public string TimeZoneId { get; set; } = OpeningHours.DefaultTimeZoneId;

    /// <summary>When the centre opens each day it runs, local time. Null until the owner sets it.</summary>
    public TimeOnly? OpensAt { get; set; }

    /// <summary>When it closes, local time, later the same day.</summary>
    public TimeOnly? ClosesAt { get; set; }

    /// <summary>A 24-hour centre: no opening or closing time, and reduced ratios only at rest (s. 8(4)).</summary>
    public bool IsOpen24Hours { get; set; }

    public const int MaxWaitlistPolicyLength = 4000;

    /// <summary>
    /// How the centre decides the order its waitlist is offered places in, as its written policy
    /// says (O. Reg. 137/15, s. 75.1(2)(a)). Shown to families on the inquiry form and their
    /// position page (Milestone 2.5, task 2).
    /// </summary>
    public string? WaitlistPolicy { get; set; }

    /// <summary>
    /// When each day's daily reports go to families, local time in <see cref="TimeZoneId"/>
    /// (Milestone 1.3, task 4). Null when the centre sends them only by hand.
    /// </summary>
    public TimeOnly? ReportSendTime { get; set; }

    /// <summary>
    /// The centre sends the province no monthly claim, so nobody is reminded of one (Alberta plan,
    /// task 11). Used only where there is a claim to send.
    /// </summary>
    public bool ClaimRemindersOff { get; set; }

    /// <summary>
    /// The centre has no agreement for its province's grant, so the province's limits on parent fees don't
    /// bind it (Alberta plan, task 12). Used only where there is a grant.
    /// </summary>
    public bool HasNoGrant { get; set; }

    public const int MaxHowToPayLength = 500;

    /// <summary>
    /// What every invoice says below the total: how families pay, and the centre's address (Alberta plan,
    /// task 14). Used only where Alaga makes invoices.
    /// </summary>
    public string? HowToPay { get; set; }

    /// <summary>
    /// Parents may check their own children in and out here, on their phone, with the code that a tablet
    /// shows at the door (gaps in the plan, task 3). Off until a director turns it on.
    /// </summary>
    public bool ParentsCheckIn { get; set; }

    /// <summary>
    /// Within how many business days a parent who raises a concern has a first answer, as the centre's own
    /// policy says (gaps in the plan, task 11; <see cref="Alaga.Ratios.ParentConcernRules"/>).
    /// </summary>
    public int ConcernAnswerDays { get; set; } = Alaga.Ratios.ParentConcernRules.DefaultAnswerDays;

    public DateTimeOffset CreatedAtUtc { get; set; }

    public List<Room> Rooms { get; } = [];
}
