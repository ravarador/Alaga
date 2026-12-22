using System.Security.Claims;
using Alaga.Data;
using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Alaga.Web.Auditing;
using Alaga.Web.Children;
using Alaga.Web.Identity;
using Microsoft.EntityFrameworkCore;

namespace Alaga.UnitTests;

/// <summary>Milestone 1.1, task 2: the rules behind the children screens that need no database.</summary>
public class ChildRulesTests
{
    private static readonly DateOnly Today = new(2026, 12, 4);

    [Theory]
    [InlineData("2026-12-04", "0 days")]
    [InlineData("2026-12-03", "1 day")]
    [InlineData("2026-11-10", "24 days")]
    [InlineData("2026-11-04", "1 month")]
    [InlineData("2026-11-05", "29 days")]
    [InlineData("2025-06-04", "18 months")]
    [InlineData("2024-12-05", "23 months")]
    [InlineData("2024-12-04", "2 years")]
    [InlineData("2023-11-04", "3 years 1 month")]
    [InlineData("2022-10-01", "4 years 2 months")]
    public void AgeText_IsInMonthsUnderTwo_ThenYearsAndMonths(string dateOfBirth, string expected)
    {
        Assert.Equal(expected, ChildRules.AgeText(DateOnly.Parse(dateOfBirth), Today));
    }

    [Fact]
    public void AgeText_OnTheLastDayOfAShortMonth_CountsWholeMonthsOnly()
    {
        // Born January 31: on February 28 the child is not yet one month old.
        Assert.Equal("28 days", ChildRules.AgeText(new(2026, 1, 31), new(2026, 2, 28)));
        Assert.Equal("1 month", ChildRules.AgeText(new(2026, 1, 31), new(2026, 3, 1)));
    }

    [Fact]
    public void DateOfBirth_InTheFuture_IsRefused()
    {
        var refused = Assert.Throws<ChildrenRefusedException>(() => ChildRules.CheckDateOfBirth(Today.AddDays(1), Today, Provinces.Ontario));

        Assert.Equal("The date of birth can't be in the future.", refused.Message);
    }

    [Fact]
    public void DateOfBirth_ThirteenOrOlder_IsRefused_TwelveIsAllowed()
    {
        var refused = Assert.Throws<ChildrenRefusedException>(() => ChildRules.CheckDateOfBirth(Today.AddYears(-13), Today, Provinces.Ontario));
        Assert.Equal("Child care is for children under 13. Check the date of birth.", refused.Message);
        ChildRules.CheckDateOfBirth(Today.AddYears(-13).AddDays(1), Today, Provinces.Ontario);
        ChildRules.CheckDateOfBirth(Today, Today, Provinces.Ontario);
    }

    [Fact]
    public void InAlberta_AChildOfThirteen_IsTaken_ForASpecialNeed_AndOneOfFourteenIsnt()
    {
        ChildRules.CheckDateOfBirth(Today.AddYears(-13), Today, Provinces.Alberta);
        ChildRules.CheckDateOfBirth(Today.AddYears(-14).AddDays(1), Today, Provinces.Alberta);

        var refused = Assert.Throws<ChildrenRefusedException>(() => ChildRules.CheckDateOfBirth(Today.AddYears(-14), Today, Provinces.Alberta));

        Assert.Equal("Child care is for children under 13, or under 14 with a special need. Check the date of birth.", refused.Message);
        Assert.Throws<ChildrenRefusedException>(() => ChildRules.CheckDateOfBirth(Today.AddDays(1), Today, Provinces.Alberta));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void CleanName_RefusesABlankRequiredName_AndAllowsABlankOptionalOne(string? name)
    {
        var refused = Assert.Throws<ChildrenRefusedException>(() => ChildRules.CleanName(name, "the child's first name", 100));

        Assert.Equal("Enter the child's first name.", refused.Message);
        Assert.Equal("", ChildRules.CleanName(name, "the preferred name", 100, required: false));
    }

    [Fact]
    public void CleanName_TrimsAndRefusesTooLong()
    {
        Assert.Equal("Maya", ChildRules.CleanName("  Maya ", "the child's first name", 100));
        var refused = Assert.Throws<ChildrenRefusedException>(() => ChildRules.CleanName(new string('x', 101), "the child's first name", 100));
        Assert.Equal("The child's first name is too long. Keep it under 100 characters.", refused.Message);
    }

    [Fact]
    public void Badges_PutSevereAlertsFirst_ThenByName()
    {
        var badges = ChildrenService.BadgesFor(
        [
            ("Asthma", false, HealthAlertKind.MedicalCondition),
            ("Tree nuts", true, HealthAlertKind.Allergy),
            ("Eggs", false, HealthAlertKind.Allergy),
            ("Peanuts", true, HealthAlertKind.Allergy),
        ]);

        Assert.Equal(["Peanuts", "Tree nuts", "Asthma", "Eggs"], badges.Select(b => b.Name));
        Assert.Equal("Medical condition", badges[2].Kind);
    }
}

/// <summary>Milestone 1.1, task 2: who may see and change children's records.</summary>
public class ChildrenAccessTests
{
    private static readonly Guid CentreA = new("33333333-3333-4333-8333-333333333333");
    private static readonly Guid CentreB = new("44444444-4444-4444-8444-444444444444");

    private static ClaimsPrincipal WithRoles(params (Role Role, Guid? CentreId)[] roles) =>
        new(new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString()),
                .. roles.Select(r => new Claim(AlagaClaims.Role, AlagaClaims.RoleValue(r.Role, r.CentreId))),
            ],
            authenticationType: "Identity.Application"));

    [Fact]
    public void Owner_ManagesEveryCentresChildren()
    {
        var owner = WithRoles((Role.Owner, null));

        Assert.True(ChildrenAccess.CanManage(owner, CentreA));
        Assert.True(ChildrenAccess.CanManage(owner, CentreB));
    }

    [Fact]
    public void Director_ManagesOnlyTheirCentre()
    {
        var director = WithRoles((Role.Director, CentreA));

        Assert.True(ChildrenAccess.CanManage(director, CentreA));
        Assert.False(ChildrenAccess.CanManage(director, CentreB));
        Assert.False(ChildrenAccess.CanSee(director, CentreB));
    }

    [Fact]
    public void Educator_SeesTheirCentresChildren_ButDoesntChangeThem()
    {
        var educator = WithRoles((Role.Educator, CentreA));

        Assert.True(ChildrenAccess.CanSee(educator, CentreA));
        Assert.False(ChildrenAccess.CanManage(educator, CentreA));
        Assert.False(ChildrenAccess.CanSee(educator, CentreB));
    }

    [Fact]
    public void BillingAdmin_NeverSeesChildren()
    {
        var billing = WithRoles((Role.BillingAdmin, null));

        Assert.False(ChildrenAccess.CanSee(billing, CentreA));
        Assert.False(ChildrenAccess.IsOnlyParent(billing));
    }

    [Fact]
    public void Parent_SeesNoCentresList_AndIsOnlyAParent_UnlessTheyAreAlsoStaff()
    {
        var parent = WithRoles((Role.Parent, CentreA));
        var parentAndEducator = WithRoles((Role.Parent, CentreA), (Role.Educator, CentreA));

        Assert.False(ChildrenAccess.CanSee(parent, CentreA));
        Assert.True(ChildrenAccess.IsOnlyParent(parent));
        Assert.False(ChildrenAccess.IsOnlyParent(parentAndEducator));
    }

    [Fact]
    public async Task Director_CantAddAChildToAnotherCentre_AndTheDatabaseIsntTouched()
    {
        var children = Service(WithRoles((Role.Director, CentreA)));

        var refused = await Assert.ThrowsAsync<ChildrenRefusedException>(() => children.AddChildAsync(
            new ChildInput(CentreB, null, "Maya", "Santos", null, new DateOnly(2025, 2, 1), null)));

        Assert.Equal("You can't change children's records at that centre.", refused.Message);
    }

    [Fact]
    public async Task Educator_CantAddAChild()
    {
        var children = Service(WithRoles((Role.Educator, CentreA)));

        await Assert.ThrowsAsync<ChildrenRefusedException>(() => children.AddChildAsync(
            new ChildInput(CentreA, null, "Maya", "Santos", null, new DateOnly(2025, 2, 1), null)));
    }

    [Fact]
    public void Today_IsTheDateAtTheCentre_NotInUtc()
    {
        // 2:00 UTC on December 5 is still 9 pm on December 4 in Toronto (UTC-5 in winter).
        var time = new FixedTime(new DateTimeOffset(2026, 12, 5, 2, 0, 0, TimeSpan.Zero));
        var children = new ChildrenService(new NoDatabase(), new CurrentUser(), time, TestPhotos.Links(time), new TestPhotos.MemoryStore());

        Assert.Equal(new DateOnly(2026, 12, 4), children.TodayAt("America/Toronto"));
        Assert.Equal(new DateOnly(2026, 12, 5), children.TodayAt("Europe/London"));
    }

    private static ChildrenService Service(ClaimsPrincipal user) =>
        new(new NoDatabase(), new CurrentUser { User = user }, TimeProvider.System, TestPhotos.Links(), new TestPhotos.MemoryStore());

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    /// <summary>Fails the test if the service opens the database.</summary>
    private sealed class NoDatabase : IDbContextFactory<AlagaDbContext>
    {
        public AlagaDbContext CreateDbContext() =>
            throw new InvalidOperationException("The service opened the database before refusing.");
    }
}

/// <summary>Milestone 1.1, task 2: the audit log names children's records in words.</summary>
public class ChildrenAuditWordsTests
{
    [Fact]
    public void AddedChild_IsNamedByFirstName_WithTheirDetails()
    {
        var changes = """
            {"FirstName":{"new":"Maya"},"LastName":{"new":"Santos"},"DateOfBirth":{"new":"2025-02-01"},
             "RoomId":{"new":"aaaaaaaa-0000-4000-8000-000000000001"},"PreferredName":{"new":null}}
            """;

        var (summary, details) = AuditWords.Describe("Child", AuditAction.Added, changes, currentName: null);

        Assert.Equal("Added child Maya", summary);
        Assert.Equal(["Last name: Santos", "Date of birth: 2025-02-01", "Goes by: none"], details);
    }

    [Fact]
    public void ChangedPickup_IsInWords()
    {
        var changes = """{"Pickup":{"old":"MayPickUp","new":"MayNotPickUp"},"IsGuardian":{"old":false,"new":true}}""";

        var (summary, details) = AuditWords.Describe("ChildContact", AuditAction.Modified, changes, currentName: "Daniel Santos");

        Assert.Equal("Changed pickup and contact details for Daniel Santos", summary);
        Assert.Equal(["Pickup: May pick up → May not pick up", "Guardian: no → yes"], details);
    }

    [Fact]
    public void RemovedHealthAlert_IsNamed()
    {
        var changes = """{"Name":{"old":"Peanuts"},"Kind":{"old":"Allergy"},"IsSevere":{"old":true}}""";

        var (summary, details) = AuditWords.Describe("HealthAlert", AuditAction.Deleted, changes, currentName: null);

        Assert.Equal("Removed health alert Peanuts", summary);
        Assert.Equal(["Kind: Allergy", "Severe: yes"], details);
    }
}

/// <summary>Milestone 1.1, task 2: the demo centre's rooms and children.</summary>
public class DemoChildrenTests
{
    [Fact]
    public void DemoChildren_HaveDistinctIds_AndRoomsThatExist()
    {
        Assert.Equal(DemoData.Children.Count, DemoData.Children.Select(c => c.Id).Distinct().Count());
        var rooms = DemoData.Rooms.Select(r => r.Id).ToHashSet();
        Assert.All(DemoData.Children, c => Assert.Contains(c.RoomId, rooms));
    }

    [Fact]
    public void DemoChildren_AreTheRightAgeForTheirRooms()
    {
        // Infants are under 18 months, toddlers 18 to 30 months, preschoolers 30 months to 6 years (AgeGroup).
        foreach (var child in DemoData.Children)
        {
            var room = DemoData.Rooms.Single(r => r.Id == child.RoomId);
            var (from, to) = room.AgeGroup switch
            {
                AgeGroup.Infant => (0, 18),
                AgeGroup.Toddler => (18, 30),
                AgeGroup.Preschool => (30, 72),
                _ => throw new InvalidOperationException($"No age range for {room.AgeGroup} in this test."),
            };
            Assert.InRange(child.AgeInMonths, from, to - 1);
        }
    }
}
