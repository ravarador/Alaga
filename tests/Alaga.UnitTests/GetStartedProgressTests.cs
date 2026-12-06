using Alaga.Web.Setup;

namespace Alaga.UnitTests;

/// <summary>Milestone 4.1, task 2: how the setup wizard reads an organisation's first centre.</summary>
public class GetStartedProgressTests
{
    private static readonly Guid Centre = Guid.NewGuid();

    [Fact]
    public void ANewOrganisation_StartsWithTheCentre()
    {
        var progress = new GetStartedProgress("Maple Grove", null, null, false, 0, 0, 0, 0);

        Assert.Equal((0, GetStartedStep.Centre as GetStartedStep?, false), (progress.Done, progress.Next, progress.AllDone));
        Assert.Equal("0 of 5 steps done", progress.DoneText);
    }

    [Fact]
    public void ACentreWithoutHours_IsNotDone()
    {
        Assert.False(new GetStartedProgress("Maple Grove", Centre, "Main", false, 0, 0, 0, 0).IsDone(GetStartedStep.Centre));
        Assert.True(new GetStartedProgress("Maple Grove", Centre, "Main", true, 0, 0, 0, 0).IsDone(GetStartedStep.Centre));
    }

    [Fact]
    public void TheNextStep_IsTheFirstNotDone_EvenWhenALaterOneIs()
    {
        var progress = new GetStartedProgress("Maple Grove", Centre, "Main", true, 2, 0, 3, 40);

        Assert.Equal((4, GetStartedStep.Staff as GetStartedStep?), (progress.Done, progress.Next));
    }

    [Fact]
    public void EveryStepDone_IsAllDone()
    {
        var progress = new GetStartedProgress("Maple Grove", Centre, "Main", true, 1, 1, 1, 1);

        Assert.True(progress.AllDone);
        Assert.Null(progress.Next);
        Assert.Equal("5 of 5 steps done", progress.DoneText);
    }
}
