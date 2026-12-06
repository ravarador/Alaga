using Alaga.Data.Entities;
using Alaga.Data.Rules;
using Alaga.Web.Components.Enrollment;
using Alaga.Web.Enrollment;

namespace Alaga.UnitTests;

/// <summary>
/// Milestone 2.5, task 2: which age group a waiting child is in, the waitlist's order, and the
/// family's private position link.
/// </summary>
public sealed class WaitlistRulesTests
{
    private static readonly DateOnly Start = new(2027, 9, 1);

    // Copies of Ontario's Schedule 1 rows with their pack, as the service loads them.
    private static List<RatioRule> Ontario() =>
        OntarioRules.Ratios2015.Select(r => Copy(r, OntarioRules.Pack2015)).ToList();

    private static RatioRule Copy(RatioRule rule, RulePack pack) => new()
    {
        Id = rule.Id, RulePackId = pack.Id, RulePack = pack, AgeGroup = rule.AgeGroup,
        MinAgeMonths = rule.MinAgeMonths, MaxAgeMonths = rule.MaxAgeMonths,
        Staff = rule.Staff, Children = rule.Children, MaxGroupSize = rule.MaxGroupSize,
    };

    [Theory]
    [InlineData(0, AgeGroup.Infant)]
    [InlineData(17, AgeGroup.Infant)]
    [InlineData(18, AgeGroup.Toddler)]
    [InlineData(29, AgeGroup.Toddler)]
    [InlineData(30, AgeGroup.Preschool)]
    [InlineData(50, AgeGroup.Preschool)] // Preschool and kindergarten overlap: the first in the regulation's order.
    [InlineData(71, AgeGroup.Preschool)]
    [InlineData(72, AgeGroup.Kindergarten)]
    [InlineData(84, AgeGroup.PrimaryJuniorSchoolAge)]
    [InlineData(155, AgeGroup.PrimaryJuniorSchoolAge)]
    public void AChild_WaitsInTheFirstGroup_ThatCoversTheirAge_OnTheDayTheydStart(int months, AgeGroup expected) =>
        Assert.Equal(expected, WaitlistRules.AgeGroupFor(Ontario(), Start.AddMonths(-months), Start));

    [Fact]
    public void AChild_13OrOlder_OnTheDayTheydStart_IsInNoGroup() =>
        Assert.Null(WaitlistRules.AgeGroupFor(Ontario(), Start.AddMonths(-156), Start));

    [Fact]
    public void TheAge_IsCountedOnTheStartDate_NotToday()
    {
        // 17 months on August 31, 18 on September 1.
        var born = new DateOnly(2026, 3, 1);
        Assert.Equal(AgeGroup.Infant, WaitlistRules.AgeGroupFor(Ontario(), born, new DateOnly(2027, 8, 31)));
        Assert.Equal(AgeGroup.Toddler, WaitlistRules.AgeGroupFor(Ontario(), born, new DateOnly(2027, 9, 1)));
    }

    [Fact]
    public void AChildNotBornYet_IsAnInfant() =>
        Assert.Equal(AgeGroup.Infant, WaitlistRules.AgeGroupFor(Ontario(), Start.AddDays(20), Start));

    [Fact]
    public void ANewerPack_InForceOnTheStartDate_DecidesTheGroup_AndAnOlderOneStillCoversEarlierDays()
    {
        var older = new RulePack
        {
            Id = Guid.NewGuid(), Province = Provinces.Ontario, Name = "Older", Source = "test",
            EffectiveFrom = new DateOnly(2015, 8, 31), EffectiveTo = new DateOnly(2029, 12, 31),
            TwoAdultsFromChildren = 6, TwoAdultsFromInfants = 4,
        };
        var newer = new RulePack
        {
            Id = Guid.NewGuid(), Province = Provinces.Ontario, Name = "Newer", Source = "test",
            EffectiveFrom = new DateOnly(2030, 1, 1), TwoAdultsFromChildren = 6, TwoAdultsFromInfants = 4,
        };
        var rules = OntarioRules.Ratios2015.Select(r => Copy(r, older)).ToList();
        // In the newer pack, toddlers are 18 to 36 months.
        rules.AddRange(OntarioRules.Ratios2015.Select(r => Copy(r, newer)));
        rules.Single(r => r.RulePack == newer && r.AgeGroup == AgeGroup.Toddler).MaxAgeMonths = 36;
        rules.Single(r => r.RulePack == newer && r.AgeGroup == AgeGroup.Preschool).MinAgeMonths = 36;

        var born = new DateOnly(2027, 5, 1);
        Assert.Equal(AgeGroup.Preschool, WaitlistRules.AgeGroupFor(rules, born, new DateOnly(2029, 12, 1))); // 31 months, older pack.
        Assert.Equal(AgeGroup.Toddler, WaitlistRules.AgeGroupFor(rules, born, new DateOnly(2030, 1, 1))); // 32 months, newer pack.
    }

    [Fact]
    public void BeforeAnyPack_NoGroupFits() =>
        Assert.Null(WaitlistRules.AgeGroupFor(Ontario(), new DateOnly(2014, 1, 1), new DateOnly(2015, 8, 30)));

    [Fact]
    public void TheOrder_IsPriorityFirst_ThenWhenTheyAsked()
    {
        var at = new DateTimeOffset(2027, 1, 10, 15, 0, 0, TimeSpan.Zero);
        var first = Waiting("First", at, WaitlistPriority.None);
        var second = Waiting("Second", at.AddHours(1), WaitlistPriority.None);
        var sibling = Waiting("Sibling", at.AddDays(5), WaitlistPriority.Sibling);
        var staff = Waiting("Staff", at.AddDays(2), WaitlistPriority.StaffChild);

        Assert.Equal(["Staff", "Sibling", "First", "Second"], WaitlistRules.InOrder([second, sibling, first, staff]).Select(i => i.ChildFirstName));
    }

    [Fact]
    public void TheOrder_OfTwoAskingAtTheSameMoment_IsSteady()
    {
        var at = new DateTimeOffset(2027, 1, 10, 15, 0, 0, TimeSpan.Zero);
        var a = Waiting("A", at, WaitlistPriority.None);
        var b = Waiting("B", at, WaitlistPriority.None);

        Assert.Equal(WaitlistRules.InOrder([a, b]).Select(i => i.Id), WaitlistRules.InOrder([b, a]).Select(i => i.Id));
    }

    [Theory]
    [InlineData(AgeGroup.Infant, "Infant")]
    [InlineData(AgeGroup.PrimaryJuniorSchoolAge, "Primary/junior school age")]
    [InlineData(null, "No age group")]
    public void AGroup_HasAHeading(AgeGroup? ageGroup, string expected) =>
        Assert.Equal(expected, WaitlistRules.Title(ageGroup));

    [Fact]
    public void EveryPriority_HasWords() =>
        Assert.All(Enum.GetValues<WaitlistPriority>(), p => Assert.False(string.IsNullOrWhiteSpace(WaitlistRules.Describe(p))));

    [Fact]
    public void APositionLink_IsRandom_AndOnlyItsHashIsKept()
    {
        var (token, hash) = WaitlistLinks.Create();
        var (other, _) = WaitlistLinks.Create();

        Assert.Equal(43, token.Length);
        Assert.NotEqual(token, other);
        Assert.Equal(32, hash.Length);
        Assert.Equal(hash, WaitlistLinks.HashOf(token));
        Assert.Equal($"https://alaga.example/waitlist/{token}", WaitlistLinks.Build("https://alaga.example/", token));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=")] // Padding isn't part of a link.
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA+")] // Nor is plain base64's "+".
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")] // One too long.
    public void ALinkThatIsntOurs_HasNoHash(string? token) =>
        Assert.Null(WaitlistLinks.HashOf(token));

    [Theory]
    [InlineData(1, "1st")]
    [InlineData(2, "2nd")]
    [InlineData(3, "3rd")]
    [InlineData(4, "4th")]
    [InlineData(11, "11th")]
    [InlineData(12, "12th")]
    [InlineData(13, "13th")]
    [InlineData(21, "21st")]
    [InlineData(102, "102nd")]
    [InlineData(111, "111th")]
    public void APlace_ReadsAsAnOrdinal(int place, string expected) =>
        Assert.Equal(expected, FamilyWaitlist.Ordinal(place));

    private static Inquiry Waiting(string name, DateTimeOffset at, WaitlistPriority priority) => new()
    {
        Id = Guid.NewGuid(), ChildFirstName = name, ChildLastName = "Test", ParentName = "Parent", ParentEmail = "p@example.ca",
        ReceivedAtUtc = at, Priority = priority,
    };

    [Fact]
    public void TheDemoWaitlist_HasOneChildInEachOfThreeGroups()
    {
        // Milestone 2.5, task 6: the demo data counts ages from the day it is added; any day will do.
        foreach (var today in new[] { new DateOnly(2027, 1, 31), new DateOnly(2027, 3, 1), Start })
        {
            var groups = Alaga.Data.Demo.DemoData.Waitlist
                .Select(i => WaitlistRules.AgeGroupFor(Ontario(), today.AddMonths(-i.AgeInMonths), today.AddMonths(i.StartsInMonths)))
                .ToList();
            Assert.Equal([AgeGroup.Infant, AgeGroup.Toddler, AgeGroup.Preschool], groups);
        }
    }
}
