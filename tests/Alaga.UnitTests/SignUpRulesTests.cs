using Alaga.Data.Entities;
using Alaga.Web.SignUp;

namespace Alaga.UnitTests;

/// <summary>Milestone 4.1, task 1: what the sign-up page needs before it sends a link.</summary>
public class SignUpRulesTests
{
    [Fact]
    public void AComplete_Page_HasNoProblems()
    {
        Assert.Empty(SignUpService.Check(new SignUpInput(" Maple Grove Child Care ", " Priya Shah ", " priya@maplegrove.ca ")));
    }

    [Fact]
    public void EachMissingAnswer_IsNamed_InTheOrderThePageAsks()
    {
        Assert.Equal(
            ["Enter your organisation's name.", "Enter your name.", "Enter your email address. We'll send the link to finish there."],
            SignUpService.Check(new SignUpInput("  ", null, "")));
    }

    [Theory]
    [InlineData("priya")]
    [InlineData("priya@localhost")]
    [InlineData("Priya Shah <priya@maplegrove.ca>")]
    [InlineData("priya@@maplegrove.ca")]
    public void AnAddressThatIsntOne_IsRefused(string email)
    {
        Assert.Equal(
            ["Enter your email address. We'll send the link to finish there."],
            SignUpService.Check(new SignUpInput("Maple Grove", "Priya", email)));
    }

    [Fact]
    public void NamesLongerThanTheColumns_AreRefused()
    {
        var problems = SignUpService.Check(new SignUpInput(
            new string('m', SignUpRequest.MaxOrganisationNameLength + 1), new string('p', SignUpRequest.MaxOwnerNameLength + 1),
            new string('a', SignUpRequest.MaxEmailLength) + "@maplegrove.ca"));

        Assert.Equal(
            [
                "The organisation's name can be at most 200 characters.",
                "Your name can be at most 200 characters.",
                "Enter your email address. We'll send the link to finish there.",
            ],
            problems);
    }

    [Fact]
    public void TheLongestNames_AreTaken()
    {
        Assert.Empty(SignUpService.Check(new SignUpInput(
            new string('m', SignUpRequest.MaxOrganisationNameLength), new string('p', SignUpRequest.MaxOwnerNameLength), "priya@maplegrove.ca")));
    }
}
