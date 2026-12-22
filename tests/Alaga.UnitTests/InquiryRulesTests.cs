using Alaga.Data.Entities;
using Alaga.Data.Rules;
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
        Assert.Empty(InquiryService.Check(Good(), Today, []));

    [Fact]
    public void AnEmpty_Inquiry_SaysWhatIsMissing_InTheFormsOrder()
    {
        var problems = InquiryService.Check(new InquiryInput(null, " ", null, null, CareDays.None, "", null, null, null, false), Today, []);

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
        var problems = InquiryService.Check(Good() with { ChildDateOfBirth = DateOnly.Parse(born) }, Today, []);

        Assert.Equal(accepted, problems.Count == 0);
    }

    [Theory]
    [InlineData("2027-03-15", true)]
    [InlineData("2027-03-14", false)]
    [InlineData("2030-03-15", true)]
    [InlineData("2030-03-16", false)]
    public void TheStartDate_IsFromTodayToThreeYearsAhead(string start, bool accepted) =>
        Assert.Equal(accepted, InquiryService.Check(Good() with { WantedStartDate = DateOnly.Parse(start) }, Today, []).Count == 0);

    [Theory]
    [InlineData("claire@example")]
    [InlineData("claire")]
    [InlineData("Claire <claire@example.ca>")]
    [InlineData("claire@@example.ca")]
    public void AnEmail_ThatIsntOneAddress_IsRefused(string email) =>
        Assert.Contains("Enter your email address, so the centre can reply.", InquiryService.Check(Good() with { ParentEmail = email }, Today, []));

    [Fact]
    public void ADayThatIsntAWeekday_IsRefused() =>
        Assert.Contains("Choose at least one day of the week.", InquiryService.Check(Good() with { Days = (CareDays)64 | CareDays.Monday }, Today, []));

    // Alberta plan, task 6: a centre with more than one kind of care asks which one the family wants.
    private static List<RatioRule> Alberta(params AgeGroup[] rooms) => WaitlistRules.RulesAt(
        AlbertaRules.Ratios2021.Select(r => new RatioRule
        {
            Id = r.Id, RulePackId = r.RulePackId, RulePack = AlbertaRules.Pack2021, AgeGroup = r.AgeGroup,
            MinAgeMonths = r.MinAgeMonths, MaxAgeMonths = r.MaxAgeMonths, Staff = r.Staff, Children = r.Children,
        }), rooms);

    // Five years old on the day they'd start: all three kinds take them.
    private static InquiryInput FiveYearOld(CareProgram? program) => Good() with { ChildDateOfBirth = new DateOnly(2022, 6, 1), Program = program };

    [Fact]
    public void ACentreWithSeveralKindsOfCare_AsksWhich()
    {
        var rules = Alberta(AgeGroup.DayCare3Years, AgeGroup.OutOfSchoolCare);

        Assert.Equal(["Choose the kind of care you'd like."], InquiryService.Check(FiveYearOld(null), Today, rules));
        // One the centre doesn't give can't be chosen on the form, only sent by hand.
        Assert.Equal(["Choose the kind of care you'd like."], InquiryService.Check(FiveYearOld(CareProgram.PreschoolCare), Today, rules));
        Assert.Empty(InquiryService.Check(FiveYearOld(CareProgram.DayCare), Today, rules));
        Assert.Empty(InquiryService.Check(FiveYearOld(CareProgram.OutOfSchoolCare), Today, rules));
    }

    [Fact]
    public void ACentreWithOneKindOfCare_DoesntAsk()
    {
        Assert.Empty(InquiryService.Check(FiveYearOld(null), Today, Alberta(AgeGroup.DayCare3Years, AgeGroup.Infant12To18Months)));
        Assert.Empty(InquiryService.Check(FiveYearOld(null), Today, Alberta())); // No rooms yet: a daycare.
        // Ontario's rules have no programs, whatever the rooms.
        Assert.Empty(InquiryService.Check(FiveYearOld(null), Today, OntarioRules.Ratios2015.ToList()));
    }

    [Fact]
    public void AKindOfCare_ThatDoesntTakeAChildOfThatAge_IsRefused_WhenAnotherWould()
    {
        var toddler = Good() with { Program = CareProgram.OutOfSchoolCare }; // 27 months on the day they'd start.
        const string Refused = "Out-of-school care isn't for a child of that age on the day you'd start. Choose another kind of care, or check the dates.";

        Assert.Equal([Refused], InquiryService.Check(toddler, Today, Alberta(AgeGroup.DayCare3Years, AgeGroup.OutOfSchoolCare)));

        // Nothing else to choose: a child of ten at a centre with daycare and preschool care still gets on the list.
        var older = Good() with { ChildDateOfBirth = new DateOnly(2017, 6, 1), Program = CareProgram.DayCare };
        Assert.Empty(InquiryService.Check(older, Today, Alberta(AgeGroup.DayCare3Years, AgeGroup.PreschoolCareUnder3Years)));
        // Without the dates there is nothing to compare: those are asked for first.
        Assert.DoesNotContain(Refused, InquiryService.Check(toddler with { WantedStartDate = null }, Today, Alberta(AgeGroup.DayCare3Years, AgeGroup.OutOfSchoolCare)));
    }

    [Fact]
    public void LongText_IsRefused_WithItsLimit()
    {
        var problems = InquiryService.Check(Good() with
        {
            ChildFirstName = new string('a', Inquiry.MaxNameLength + 1),
            ParentPhone = new string('1', Inquiry.MaxPhoneLength + 1),
            Notes = new string('n', Inquiry.MaxNotesLength + 1),
        }, Today, []);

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
