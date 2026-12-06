using Alaga.Data.Tenancy;

namespace Alaga.Data.Entities;

/// <summary>
/// The four foundations of "How does learning happen? Ontario's pedagogy for the early years"
/// (ontario.ca, read Dec 6, 2026). An observation shows one or more.
/// </summary>
[Flags]
public enum LearningFoundation
{
    None = 0,
    Belonging = 1,
    WellBeing = 2,
    Engagement = 4,
    Expression = 8,
}

/// <summary>
/// What an educator saw one or more children do (Milestone 3.1, task 1): the day, the text, the
/// foundations it shows, an optional photo of those children, and whether the families see it. It
/// builds each child's portfolio. Staff may change the text, foundations and sharing later; the
/// audit log keeps what it said before.
/// </summary>
public class Observation : ITenantOwned
{
    public const int MaxTextLength = 2000;

    public const int MaxNameLength = 200;

    public Guid Id { get; set; }

    public Guid OrganisationId { get; set; }

    public Guid CentreId { get; set; }

    /// <summary>The day it was seen, local to the centre.</summary>
    public DateOnly ObservedOn { get; set; }

    public string Text { get; set; } = "";

    public LearningFoundation Foundations { get; set; }

    /// <summary>A photo of the children in it, if any. Cleared if the photo is removed.</summary>
    public Guid? PhotoId { get; set; }

    /// <summary>True when the families of the children in it see it in their child's portfolio.</summary>
    public bool SharedWithFamily { get; set; }

    public DateTimeOffset RecordedAtUtc { get; set; }

    public Guid? RecordedByUserId { get; set; }

    public string RecordedByName { get; set; } = "";

    public List<ObservationChild> Children { get; set; } = [];
}

/// <summary>One child in an observation.</summary>
public class ObservationChild : ITenantOwned
{
    public Guid Id { get; set; }

    public Guid OrganisationId { get; set; }

    public Guid ObservationId { get; set; }

    public Observation Observation { get; set; } = null!;

    public Guid ChildId { get; set; }
}
