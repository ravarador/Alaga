using Alaga.Data;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Data.Rules;
using Alaga.Ratios;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Tests;

/// <summary>
/// Milestone 0.3, task 1: after the migrations run in the real SQL Server, Ontario's ratios are
/// loaded, rooms save with their ratio rule, and the database enforces the room rules.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class RoomsAndRatiosDatabaseTests(AspireAppFixture fixture)
{
    private static readonly DateOnly Today = new(2026, 11, 5);

    // System scope: these tests set up rows in many organisations. TenantIsolationTests covers the scopes.
    private Task<AlagaDbContext> OpenDatabaseAsync() => fixture.OpenDatabaseAsync(TenantScope.System);

    private static Organisation NewOrganisation(string name) =>
        new() { Id = Guid.NewGuid(), Name = name, CreatedAtUtc = DateTimeOffset.UtcNow };

    private static Centre NewCentre(Organisation organisation, string name) =>
        new() { Id = Guid.NewGuid(), OrganisationId = organisation.Id, Name = name, CreatedAtUtc = DateTimeOffset.UtcNow };

    private static Room NewRoom(Centre centre, string name, AgeGroup ageGroup, int capacity, Guid? organisationId = null) => new()
    {
        Id = Guid.NewGuid(),
        OrganisationId = organisationId ?? centre.OrganisationId,
        CentreId = centre.Id,
        Name = name,
        AgeGroup = ageGroup,
        LicensedCapacity = capacity,
        CreatedAtUtc = DateTimeOffset.UtcNow,
    };

    [Fact]
    public async Task Migrations_LoadOntarioScheduleOne()
    {
        await using var db = await OpenDatabaseAsync();

        var pack = await db.RulePacks.Include(p => p.RatioRules).SingleAsync(p => p.Id == OntarioRules.Pack2015Id);

        Assert.Equal("ON", pack.Province);
        Assert.Equal(new DateOnly(2015, 8, 31), pack.EffectiveFrom);
        Assert.Equal(
            ["Infant 3:10 max 10, 1 of 3 staff qualified", "JuniorSchoolAge 1:20 max 20, 1 of 1 staff qualified",
             "Kindergarten 1:13 max 26, 1 of 2 staff qualified", "Preschool 1:8 max 24, 2 of 3 staff qualified",
             "PrimaryJuniorSchoolAge 1:15 max 30, 1 of 2 staff qualified", "Toddler 1:5 max 15, 1 of 3 staff qualified"],
            pack.RatioRules.Select(r => $"{r.AgeGroup} {r.RatioText} max {r.MaxGroupSize}, {r.QualifiedStaffText} qualified").Order());
    }

    // Milestone 0.3 checklist: a "Toddler 2" room shows 1:5 and a maximum group of 15, and a
    // capacity of 20 warns that the maximum group is 15.
    [Fact]
    public async Task Toddler2Room_ShowsOneToFive_AndWarnsAtTwenty()
    {
        var organisation = NewOrganisation("Sunrise Childcare");
        var centre = NewCentre(organisation, "Sunrise Main Street");
        var room = NewRoom(centre, "Toddler 2", AgeGroup.Toddler, 12);

        await using (var db = await OpenDatabaseAsync())
        {
            db.AddRange(organisation, centre, room);
            await db.SaveChangesAsync();
        }

        await using (var db = await OpenDatabaseAsync())
        {
            var saved = await db.Rooms.SingleAsync(r => r.Id == room.Id);
            var rule = await new RatioRuleBook(db).ForRoomAsync(saved, Today);

            Assert.NotNull(rule);
            Assert.Equal("1:5", rule.RatioText);
            Assert.Equal(15, rule.MaxGroupSize);
            Assert.Empty(RoomCheck.Warnings(saved.LicensedCapacity, rule));

            saved.LicensedCapacity = 20;
            await db.SaveChangesAsync();

            Assert.Equal(
                ["The capacity of 20 is more than the maximum group of 15 for toddler rooms."],
                RoomCheck.Warnings(saved.LicensedCapacity, rule));
        }

        await using (var db = await OpenDatabaseAsync())
        {
            // A warning, not a block: the capacity of 20 was saved.
            Assert.Equal(20, (await db.Rooms.SingleAsync(r => r.Id == room.Id)).LicensedCapacity);
            var stored = await db.Database
                .SqlQuery<string>($"SELECT [AgeGroup] AS [Value] FROM Rooms WHERE Id = {room.Id}")
                .SingleAsync();
            Assert.Equal("Toddler", stored);
        }
    }

    [Fact]
    public async Task Room_ForAnotherOrganisationsCentre_IsRefused()
    {
        var mine = NewOrganisation("Mine");
        var theirs = NewOrganisation("Theirs");
        var theirCentre = NewCentre(theirs, "Their centre");

        await using var db = await OpenDatabaseAsync();
        db.AddRange(mine, theirs, theirCentre);
        await db.SaveChangesAsync();

        db.Rooms.Add(NewRoom(theirCentre, "Sneaky room", AgeGroup.Preschool, 16, organisationId: mine.Id));

        var error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Contains("FK_Rooms_Centres_OrganisationId_CentreId", error.InnerException?.Message);
    }

    [Fact]
    public async Task TwoRoomsWithOneName_InOneCentre_AreRefused()
    {
        var organisation = NewOrganisation("Duplicate rooms");
        var centre = NewCentre(organisation, "Only centre");
        var other = NewCentre(organisation, "Other centre");

        await using var db = await OpenDatabaseAsync();
        db.AddRange(organisation, centre, other, NewRoom(centre, "Infant 1", AgeGroup.Infant, 10));
        await db.SaveChangesAsync();

        // The same name in another centre is fine.
        db.Rooms.Add(NewRoom(other, "Infant 1", AgeGroup.Infant, 10));
        await db.SaveChangesAsync();

        db.Rooms.Add(NewRoom(centre, "Infant 1", AgeGroup.Infant, 10));
        var error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Contains("IX_Rooms_CentreId_Name", error.InnerException?.Message);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-3)]
    public async Task Room_WithNoCapacity_IsRefused(int capacity)
    {
        var organisation = NewOrganisation("Zero capacity");
        var centre = NewCentre(organisation, "Zero centre");

        await using var db = await OpenDatabaseAsync();
        db.AddRange(organisation, centre, NewRoom(centre, "Empty", AgeGroup.Preschool, capacity));

        var error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Contains("CK_Rooms_LicensedCapacity", error.InnerException?.Message);
    }

    [Fact]
    public async Task RuleBook_PicksThePackInForceOnTheDay()
    {
        // A made-up province, so the real Ontario pack is never touched.
        var province = "Q" + (char)('A' + Random.Shared.Next(26));
        RulePack Pack(DateOnly from, DateOnly? to, int children) => new()
        {
            Id = Guid.NewGuid(),
            Province = province,
            Name = $"Test pack from {from}",
            EffectiveFrom = from,
            EffectiveTo = to,
            Source = "test",
            TwoAdultsFromChildren = 6,
            TwoAdultsFromInfants = 4,
            AdultsMustBeStaff = false,
            ReducedRatios = ReducedRatios.ArrivalDepartureAndRest,
            SupervisorAllDayBelow = 5,
            SupervisorHalfDayBelow = 7,
            OnDutyRules = false,
            RatioRules =
            {
                new RatioRule
                {
                    Id = Guid.NewGuid(), AgeGroup = AgeGroup.Toddler, MinAgeMonths = 18, MaxAgeMonths = 30,
                    Staff = 1, Children = children, MaxGroupSize = 15, QualifiedStaff = 1, QualifiedStaffOf = 3,
                },
            },
        };

        await using var db = await OpenDatabaseAsync();
        await db.RulePacks.Where(p => p.Province == province).ExecuteDeleteAsync();
        db.RulePacks.AddRange(
            Pack(new DateOnly(2020, 1, 1), new DateOnly(2026, 12, 31), 5),
            Pack(new DateOnly(2027, 1, 1), null, 6));
        await db.SaveChangesAsync();

        var book = new RatioRuleBook(db);
        try
        {
            Assert.Null(await book.FindAsync(province, AgeGroup.Toddler, new DateOnly(2019, 12, 31)));
            Assert.Equal("1:5", (await book.FindAsync(province, AgeGroup.Toddler, new DateOnly(2026, 12, 31)))?.RatioText);
            Assert.Equal("1:6", (await book.FindAsync(province, AgeGroup.Toddler, new DateOnly(2027, 1, 1)))?.RatioText);
            Assert.Null(await book.FindAsync(province, AgeGroup.Infant, new DateOnly(2027, 1, 1)));
        }
        finally
        {
            await db.RulePacks.Where(p => p.Province == province).ExecuteDeleteAsync();
        }
    }

    [Fact]
    public async Task RulePack_EndingBeforeItStarts_IsRefused()
    {
        await using var db = await OpenDatabaseAsync();
        db.RulePacks.Add(new RulePack
        {
            Id = Guid.NewGuid(),
            Province = "ZZ",
            Name = "Backwards",
            EffectiveFrom = new DateOnly(2027, 1, 1),
            EffectiveTo = new DateOnly(2026, 1, 1),
            Source = "test",
            TwoAdultsFromChildren = 6,
            TwoAdultsFromInfants = 4,
            AdultsMustBeStaff = false,
            ReducedRatios = ReducedRatios.ArrivalDepartureAndRest,
            SupervisorAllDayBelow = 5,
            SupervisorHalfDayBelow = 7,
            OnDutyRules = false,
        });

        var error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Contains("CK_RulePacks_EffectiveDates", error.InnerException?.Message);
    }

    /// <summary>Milestone 1.2, task 2: the guard's rule-pack data is in the migrated 2015 pack.</summary>
    [Fact]
    public async Task Migrations_LoadTheGuardsRulePackData()
    {
        await using var db = await OpenDatabaseAsync();
        var pack = await db.RulePacks.AsNoTracking().Include(p => p.RatioRules).SingleAsync(p => p.Id == OntarioRules.Pack2015Id);

        var rules = GuardRuleBook.ToGuardRules(pack, pack.RatioRules);

        Assert.Equal((6, 4), (rules.TwoAdultsFromChildren, rules.TwoAdultsFromInfants));
        Assert.Equal(new FamilyGroupRule(15, 6, 6, 3, 10, 12), rules.Family);
        Assert.Equal((1, 8, 20), Reduced(AgeGroup.Toddler));
        Assert.Equal((1, 12, 20), Reduced(AgeGroup.Preschool));
        Assert.Equal((1, 20, 25), Reduced(AgeGroup.Kindergarten));
        Assert.Equal((1, 23, 25), Reduced(AgeGroup.PrimaryJuniorSchoolAge));
        Assert.Equal((null, null, 25), Reduced(AgeGroup.JuniorSchoolAge));
        Assert.Equal((null, null, null), Reduced(AgeGroup.Infant));

        // Nothing the pack already held changed.
        Assert.All(pack.RatioRules, stored =>
        {
            var original = OntarioRules.Ratios2015.Single(r => r.Id == stored.Id);
            Assert.Equal(
                (original.Staff, original.Children, original.MaxGroupSize, original.MinAgeMonths, original.MaxAgeMonths, original.QualifiedStaff, original.QualifiedStaffOf),
                (stored.Staff, stored.Children, stored.MaxGroupSize, stored.MinAgeMonths, stored.MaxAgeMonths, stored.QualifiedStaff, stored.QualifiedStaffOf));
        });

        (int?, int?, int?) Reduced(AgeGroup ageGroup)
        {
            var rule = rules.For(ageGroup);
            return (rule.ReducedStaff, rule.ReducedChildren, rule.MixedAgePercent);
        }
    }

    [Theory]
    [InlineData(1, 4, "CK_RatioRules_Reduced")] // Stricter than 1:5 isn't a reduced ratio.
    [InlineData(1, null, "CK_RatioRules_Reduced")] // Half a ratio.
    [InlineData(null, 8, "CK_RatioRules_Reduced")]
    public async Task RatioRule_WithABadReducedRatio_IsRefused(int? reducedStaff, int? reducedChildren, string constraint)
    {
        await using var db = await OpenDatabaseAsync();
        var province = "Q" + (char)('A' + Random.Shared.Next(26));
        db.RulePacks.Add(new RulePack
        {
            Id = Guid.NewGuid(),
            Province = province,
            Name = "Bad reduced ratio",
            EffectiveFrom = new DateOnly(1999, 1, 1),
            Source = "test",
            TwoAdultsFromChildren = 6,
            TwoAdultsFromInfants = 4,
            AdultsMustBeStaff = false,
            ReducedRatios = ReducedRatios.ArrivalDepartureAndRest,
            SupervisorAllDayBelow = 5,
            SupervisorHalfDayBelow = 7,
            OnDutyRules = false,
            RatioRules =
            {
                new RatioRule
                {
                    Id = Guid.NewGuid(), AgeGroup = AgeGroup.Toddler, MinAgeMonths = 18, MaxAgeMonths = 30,
                    Staff = 1, Children = 5, MaxGroupSize = 15, QualifiedStaff = 1, QualifiedStaffOf = 3,
                    ReducedStaff = reducedStaff, ReducedChildren = reducedChildren,
                },
            },
        });

        try
        {
            var error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            Assert.Contains(constraint, error.InnerException?.Message);
        }
        finally
        {
            await db.RulePacks.Where(p => p.Province == province).ExecuteDeleteAsync();
        }
    }

    /// <summary>Alberta plan, task 4: the rules that differ by province.</summary>
    [Theory]
    [InlineData(5, 4, null, null, null, "CK_RulePacks_Supervisor")] // The half day can't end before the full day.
    [InlineData(0, 7, null, null, null, "CK_RulePacks_Supervisor")]
    [InlineData(7, 7, 3, null, null, "CK_RulePacks_InfantsApart")] // No hours.
    [InlineData(7, 7, null, 8, 16, "CK_RulePacks_InfantsApart")] // No number.
    [InlineData(7, 7, 3, 16, 8, "CK_RulePacks_InfantsApart")] // Backwards.
    public async Task RulePack_WithRulesThatCantWork_IsRefused(int allDay, int halfDay, int? infants, int? startsAt, int? endsAt, string constraint)
    {
        await using var db = await OpenDatabaseAsync();
        var province = "W" + (char)('A' + Random.Shared.Next(26));
        db.RulePacks.Add(new RulePack
        {
            Id = Guid.NewGuid(),
            Province = province,
            Name = "Can't work",
            EffectiveFrom = new DateOnly(1999, 1, 1),
            Source = "test",
            TwoAdultsFromChildren = 7,
            TwoAdultsFromInfants = null,
            AdultsMustBeStaff = true,
            ReducedRatios = ReducedRatios.RestOnly,
            SupervisorAllDayBelow = allDay,
            SupervisorHalfDayBelow = halfDay,
            OnDutyRules = false,
            InfantsApartFrom = infants,
            InfantsApartStartsAt = startsAt is { } from ? new TimeOnly(from, 0) : null,
            InfantsApartEndsAt = endsAt is { } until ? new TimeOnly(until, 0) : null,
        });

        try
        {
            var error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            Assert.Contains(constraint, error.InnerException?.Message);
        }
        finally
        {
            await db.RulePacks.Where(p => p.Province == province).ExecuteDeleteAsync();
        }
    }

    [Fact]
    public async Task RulePack_WithPartOfAFamilyGroupRule_IsRefused()
    {
        await using var db = await OpenDatabaseAsync();
        var province = "Y" + (char)('A' + Random.Shared.Next(26));
        db.RulePacks.Add(new RulePack
        {
            Id = Guid.NewGuid(),
            Province = province,
            Name = "Half a family rule",
            EffectiveFrom = new DateOnly(1999, 1, 1),
            Source = "test",
            TwoAdultsFromChildren = 6,
            TwoAdultsFromInfants = 4,
            AdultsMustBeStaff = false,
            ReducedRatios = ReducedRatios.ArrivalDepartureAndRest,
            SupervisorAllDayBelow = 5,
            SupervisorHalfDayBelow = 7,
            OnDutyRules = false,
            FamilyMaxChildren = 15,
        });

        try
        {
            var error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            Assert.Contains("CK_RulePacks_Family", error.InnerException?.Message);
        }
        finally
        {
            await db.RulePacks.Where(p => p.Province == province).ExecuteDeleteAsync();
        }
    }
}
