using Alaga.Data.Entities;
using Alaga.Ratios;
using Alaga.Web.Observations;

namespace Alaga.UnitTests;

/// <summary>Milestone 3.1, task 4: how a room's evidence report counts a month's observations.</summary>
public sealed class RoomEvidenceTests
{
    private static readonly (Guid Id, string Name) Ava = (Guid.NewGuid(), "Ava Lind");
    private static readonly (Guid Id, string Name) Ben = (Guid.NewGuid(), "Ben Lind");
    private static readonly (Guid Id, string Name) Cal = (Guid.NewGuid(), "Cal Lind");
    private static readonly Guid OtherRoomChild = Guid.NewGuid();

    [Fact]
    public void AnObservation_CountsOnceForTheRoom_OnceForEachFoundation_AndForEachChildInIt()
    {
        var month = new DateOnly(2027, 10, 1);
        var (total, foundations, children) = RoomEvidence.Count(month, [Cal, Ava, Ben],
        [
            new(new DateOnly(2027, 10, 4), LearningFoundation.Belonging | LearningFoundation.Engagement, [Ava.Id, Ben.Id]),
            new(new DateOnly(2027, 10, 31), LearningFoundation.Engagement, [Ava.Id, OtherRoomChild]),
            // Not counted: the month before, the month after, and only another room's child.
            new(new DateOnly(2027, 9, 30), LearningFoundation.Expression, [Cal.Id]),
            new(new DateOnly(2027, 11, 1), LearningFoundation.Expression, [Cal.Id]),
            new(new DateOnly(2027, 10, 10), LearningFoundation.WellBeing, [OtherRoomChild]),
        ], Provinces.Ontario);

        Assert.Equal(2, total);
        Assert.Equal(["Belonging 1", "Well-being 0", "Engagement 2", "Expression 0"], foundations.Select(f => $"{f.Name} {f.Observations}"));
        Assert.Equal(["Ava Lind 2", "Ben Lind 1", "Cal Lind 0"], children.Select(c => $"{c.Name} {c.Observations}"));
    }

    [Fact]
    public void TheMonth_IsTheOneTheDayIsIn()
    {
        Assert.Equal(new DateOnly(2027, 2, 1), RoomEvidence.MonthOf(new DateOnly(2027, 2, 28)));
        var report = new RoomEvidenceReport(Guid.NewGuid(), "Busy Bees", "Main", Provinces.Ontario, new DateOnly(2027, 2, 1), new DateOnly(2027, 2, 28), 0, [],
            [new EvidenceChild(Ava.Id, Ava.Name, 1), new EvidenceChild(Cal.Id, Cal.Name, 0)]);
        Assert.Equal(["Cal Lind"], report.WithNone.Select(c => c.Name));
    }
}
