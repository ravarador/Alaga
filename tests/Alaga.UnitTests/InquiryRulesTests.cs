using Alaga.Data.Entities;
using Alaga.Web.Enrollment;

namespace Alaga.UnitTests;

/// <summary>Milestone 2.5, task 1: what the public inquiry form accepts, and its per-sender limit.</summary>
public sealed class InquiryRulesTests
{
    private static readonly DateOnly Today = new(2027, 3, 15);

    private static InquiryInput Good() => new(
        "Noah", "Tremblay", new DateOnly(2025, 6, 1), new DateOnly(2027, 9, 1), CareDays.Monday | CareDays.Wednesday,
        "Claire Tremblay", "claire@example.ca", "416 555 0100", "He naps after lunch.", Consent: true);

    [Fact]
    public void AComplete_Inquiry_HasNoProblems() =>
        Assert.Empty(InquiryService.Check(Good(), Today));

    [Fact]
    public void AnEmpty_Inquiry_SaysWhatIsMissing_InTheFormsOrder()
    {
        var problems = InquiryService.Check(new InquiryInput(null, " ", null, null, CareDays.None, "", null, null, null, false), Today);

        Assert.Equal(
        [
            "Enter your child's first and last name.",
            "Enter your child's date of birth, or the expected one.",
            "Enter the date you'd like care to start.",
            "Choose at least one day of the week.",
            "Enter your name.",
            "Enter your email address, so the centre can reply.",
            "Tick the box to let the centre keep these details and contact you.",
        ], problems);
    }

    [Theory]
    [InlineData("2028-03-15", true)] // Expected a year from now: yes.
    [InlineData("2028-03-16", false)] // Further: no.
    [InlineData("2014-03-16", true)] // 12 years old: a "child" under the Act.
    [InlineData("2014-03-15", false)] // 13 today: no longer.
    public void TheDateOfBirth_CoversChildrenUnder13_AndOnesExpectedWithinAYear(string born, bool accepted)
    {
        var problems = InquiryService.Check(Good() with { ChildDateOfBirth = DateOnly.Parse(born) }, Today);

        Assert.Equal(accepted, problems.Count == 0);
    }

    [Theory]
    [InlineData("2027-03-15", true)]
    [InlineData("2027-03-14", false)]
    [InlineData("2030-03-15", true)]
    [InlineData("2030-03-16", false)]
    public void TheStartDate_IsFromTodayToThreeYearsAhead(string start, bool accepted) =>
        Assert.Equal(accepted, InquiryService.Check(Good() with { WantedStartDate = DateOnly.Parse(start) }, Today).Count == 0);

    [Theory]
    [InlineData("claire@example")]
    [InlineData("claire")]
    [InlineData("Claire <claire@example.ca>")]
    [InlineData("claire@@example.ca")]
    public void AnEmail_ThatIsntOneAddress_IsRefused(string email) =>
        Assert.Contains("Enter your email address, so the centre can reply.", InquiryService.Check(Good() with { ParentEmail = email }, Today));

    [Fact]
    public void ADayThatIsntAWeekday_IsRefused() =>
        Assert.Contains("Choose at least one day of the week.", InquiryService.Check(Good() with { Days = (CareDays)64 | CareDays.Monday }, Today));

    [Fact]
    public void LongText_IsRefused_WithItsLimit()
    {
        var problems = InquiryService.Check(Good() with
        {
            ChildFirstName = new string('a', Inquiry.MaxNameLength + 1),
            ParentPhone = new string('1', Inquiry.MaxPhoneLength + 1),
            Notes = new string('n', Inquiry.MaxNotesLength + 1),
        }, Today);

        Assert.Equal(3, problems.Count);
        Assert.All(problems, p => Assert.Contains("at most", p, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(CareDays.Weekdays, "Monday to Friday")]
    [InlineData(CareDays.Monday | CareDays.Wednesday | CareDays.Friday, "Monday, Wednesday, Friday")]
    [InlineData(CareDays.Thursday, "Thursday")]
    public void TheDays_ReadAsTheCentreSaysThem(CareDays days, string said) =>
        Assert.Equal(said, InquiryService.Describe(days));

    [Fact]
    public void OneSender_GetsFiveAnHour_OthersAreNotHeldUp()
    {
        using var limiter = new InquiryLimiter();

        for (var i = 0; i < InquiryLimiter.PerHour; i++)
        {
            Assert.True(limiter.TryTake("203.0.113.7"));
        }

        Assert.False(limiter.TryTake("203.0.113.7"));
        Assert.True(limiter.TryTake("198.51.100.20"));
    }
}
