namespace Alaga.Data.Entities;

/// <summary>
/// The four foundations of "How does learning happen? Ontario's pedagogy for the early years"
/// (ontario.ca, read Dec 6, 2026). An observation shows one or more.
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
}
