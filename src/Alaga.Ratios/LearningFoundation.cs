namespace Alaga.Data.Entities;

/// <summary>
/// What an observation or a planned activity is tagged with: the foundations or goals of the
/// learning framework of the centre's province. Ontario's are the four foundations of "How does
/// learning happen? Ontario's pedagogy for the early years" (ontario.ca, read Dec 6, 2026).
/// Alberta's are the four holistic play-based goals of "Flight: Alberta's Early Learning and Care
/// Framework" (flightframework.ca, read Dec 22, 2026); both name well-being. Which ones a centre is
/// offered is in <c>ObservationRules.For</c>.
/// It lives in this library, which has no other dependencies, so the classroom app shares it
/// with the data model, as <see cref="AgeGroup"/> does.
/// </summary>
[Flags]
public enum LearningFoundation
{
    None = 0,
    Belonging = 1,
    WellBeing = 2,
    Engagement = 4,
    Expression = 8,

    /// <summary>Alberta's.</summary>
    PlayAndPlayfulness = 16,

    /// <summary>Alberta's.</summary>
    CommunicationAndLiteracies = 32,

    /// <summary>Alberta's.</summary>
    DiversityAndSocialResponsibility = 64,
}
