using Alaga.Web.Children;

namespace Alaga.UnitTests;

/// <summary>Milestone 4.3, task 3: the rules for moving a child to another centre, and how a move reads.</summary>
public class ChildMoveRulesTests
{
    private static readonly Guid North = Guid.NewGuid();
    private static readonly Guid East = Guid.NewGuid();
    private static readonly Guid Cubs = Guid.NewGuid();
    private static readonly DateOnly Today = new(2026, 12, 6);

    [Fact]
    public void AMoveToAnotherCentre_FromToday_IsFine()
    {
        Assert.Empty(ChildMoveRules.Check(North, East, Cubs, Today, Today));
        Assert.Empty(ChildMoveRules.Check(North, East, Cubs, Today.AddDays(30), Today));
    }

    [Fact]
    public void EachMissingAnswer_IsNamed()
    {
        Assert.Equal(
            ["Choose the centre the child moves to.", "Choose the room at the new centre.", "Enter the first day at the new centre."],
            ChildMoveRules.Check(North, null, null, null, Today));
    }

    [Fact]
    public void TheSameCentre_OrADayPast_IsRefused()
    {
        Assert.Equal(["The child is already at that centre."], ChildMoveRules.Check(North, North, Cubs, Today, Today));
        Assert.Equal(["The first day at the new centre can't be in the past."], ChildMoveRules.Check(North, East, Cubs, Today.AddDays(-1), Today));
    }

    [Theory]
    [InlineData(-1, true)]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public void AMoveIsDue_OnItsDayAndAfter(int daysFromToday, bool due) =>
        Assert.Equal(due, ChildMoveRules.IsDue(Today.AddDays(daysFromToday), Today));

    [Fact]
    public void AMove_ReadsAsPlannedMadeOrCancelled()
    {
        var recorded = new DateTimeOffset(2026, 12, 1, 15, 0, 0, TimeSpan.Zero);
        var planned = new ChildMoveRow(Guid.NewGuid(), "North", "East", "Cubs", new DateOnly(2027, 1, 4), "Olivia Owner", recorded, null, null, null);
        Assert.True(planned.IsPending);
        Assert.Equal("Moving from North to East (Cubs) on January 4, 2027", planned.Text);

        var made = planned with { MovedAtUtc = recorded.AddDays(34) };
        Assert.False(made.IsPending);
        Assert.Equal("Moved from North to East (Cubs) on January 4, 2027", made.Text);

        var cancelled = planned with { CancelledAtUtc = recorded.AddDays(1), CancelledByName = "Rosa Regional" };
        Assert.False(cancelled.IsPending);
        Assert.Equal("Move from North to East on January 4, 2027 cancelled by Rosa Regional", cancelled.Text);
    }
}
