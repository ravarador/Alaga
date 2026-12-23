using Alaga.Ratios;

namespace Alaga.Shared.Classroom;

/// <summary>An outing as a classroom tablet knows it (gaps in the plan, task 5).</summary>
/// <param name="RoomIds">The rooms whose children go.</param>
/// <param name="Answers">What each child's family said last, by child: one who isn't in it hasn't been answered for.</param>
public sealed record ClassroomOuting(Guid Id, OutingPlan Plan, IReadOnlyList<Guid> RoomIds, IReadOnlyDictionary<Guid, OutingAnswer> Answers)
{
    /// <summary>How many days ahead a tablet shows an outing.</summary>
    public const int DaysAhead = 7;

    /// <summary>What a child's family said last, or null.</summary>
    public OutingAnswer? AnswerOf(Guid childId) => Answers.GetValueOrDefault(childId);

    /// <summary>
    /// Whether a child may go, by the tablet's own day: a year that ends while there is no connection has
    /// ended here too.
    /// </summary>
    public bool MayGo(Guid childId, DateOnly today) => OutingRules.StandingOn(Plan.Kind, AnswerOf(childId), today) == OutingStanding.MayGo;
}
