using Alaga.Data.Tenancy;

namespace Alaga.Data.Entities;

/// <summary>How a family answered an offer.</summary>
public enum OfferAnswer
{
    /// <summary>The family takes the place.</summary>
    Accepted,

    /// <summary>The family turns the place down; the child stays on the waitlist.</summary>
    Declined,

    /// <summary>The family turns the place down and takes the child off the waitlist.</summary>
    DeclinedAndLeft,
}

/// <summary>
/// A place offered to a child on the waitlist (Milestone 2.5, task 3): a room from a start date, on
/// some weekdays, to be answered by a date. The family answers with the private link in the offer's
/// email; an offer not answered by the end of its answer-by day at the centre lapses. The director
/// can withdraw an offer that hasn't been answered. Rows are never deleted.
/// </summary>
public class PlaceOffer : ITenantOwned
{
    public const int MaxNameLength = 200;

    public Guid Id { get; set; }

    public Guid OrganisationId { get; set; }

    public Guid CentreId { get; set; }

    public Centre Centre { get; set; } = null!;

    /// <summary>The child's inquiry, which is their place on the waitlist; it must be at the same centre.</summary>
    public Guid InquiryId { get; set; }

    public Inquiry Inquiry { get; set; } = null!;

    /// <summary>The room offered; it must be at the same centre.</summary>
    public Guid RoomId { get; set; }

    public Room Room { get; set; } = null!;

    /// <summary>The first day of care offered, a date at the centre.</summary>
    public DateOnly StartDate { get; set; }

    public CareDays Days { get; set; }

    /// <summary>The last day to answer, at the centre: the offer lapses when the day ends unanswered.</summary>
    public DateOnly AnswerBy { get; set; }

    public DateTimeOffset OfferedAtUtc { get; set; }

    public required string OfferedByName { get; set; }

    /// <summary>The SHA-256 of the secret in the family's link to answer, as for the waitlist link.</summary>
    public required byte[] AnswerLinkHash { get; set; }

    public OfferAnswer? Answer { get; set; }

    public DateTimeOffset? AnsweredAtUtc { get; set; }

    public DateTimeOffset? WithdrawnAtUtc { get; set; }

    public string? WithdrawnByName { get; set; }

    /// <summary>
    /// The child made from the signed enrollment forms on the start date (Milestone 2.5, task 5),
    /// or the child already at the centre with the same name and date of birth; null until then.
    /// It must be a child of the offer's organisation, and one offer at most points at a child.
    /// </summary>
    public Guid? ChildId { get; set; }

    public Child? Child { get; set; }
}
