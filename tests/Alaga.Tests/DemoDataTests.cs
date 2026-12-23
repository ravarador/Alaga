using Alaga.Data;
using Alaga.Data.Auditing;
using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Alaga.Ratios;
using Microsoft.AspNetCore.Identity;
using Alaga.Data.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Tests;

/// <summary>
/// Milestone 0.2, task 2: a fresh development database starts with the demo organisation,
/// its centre and one test login per role, and adding them again changes nothing.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class DemoDataTests(AspireAppFixture fixture)
{
    private static readonly string[] DemoEmails = DemoData.Logins.Select(l => l.Email).ToArray();

    /// <summary>The same services the migration service uses for seeding, pointed at the test database.</summary>
    private async Task<ServiceProvider> CreateServicesAsync()
    {
        var connectionString = await fixture.App.GetConnectionStringAsync(AlagaDbContext.ConnectionName);
        var services = new ServiceCollection()
            .AddLogging()
            .AddSingleton(TimeProvider.System)
            .AddAlagaIdentitySchema()
            .AddSingleton<ITenantContext>(new FixedTenantContext(TenantScope.System))
            .AddSingleton<IAuditActor>(FixedAuditActor.System)
            .AddDbContext<AlagaDbContext>(options => options.UseSqlServer(connectionString))
            .AddScoped<DemoDataSeeder>();
        services.AddIdentityCore<AlagaUser>().AddEntityFrameworkStores<AlagaDbContext>();
        return services.BuildServiceProvider();
    }

    [Fact]
    public async Task FreshStart_HasDemoOrganisationAndCentre()
    {
        await using var services = await CreateServicesAsync();
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AlagaDbContext>();

        var centre = await db.Centres.Include(c => c.Organisation).SingleAsync(c => c.Id == DemoData.CentreId);

        Assert.Equal(DemoData.CentreName, centre.Name);
        Assert.Equal(DemoData.OrganisationId, centre.OrganisationId);
        Assert.Equal(DemoData.OrganisationName, centre.Organisation.Name);
        // Milestone 1.2: an 11-hour program opening at 7:00, in Eastern time.
        Assert.Equal(("America/Toronto", (TimeOnly?)new TimeOnly(7, 0), (TimeOnly?)new TimeOnly(18, 0)), (centre.TimeZoneId, centre.OpensAt, centre.ClosesAt));
    }

    [Theory]
    [InlineData("owner@demo.alaga.test", Role.Owner, false)]
    [InlineData("director@demo.alaga.test", Role.Director, true)]
    [InlineData("educator@demo.alaga.test", Role.Educator, true)]
    [InlineData("billing@demo.alaga.test", Role.BillingAdmin, false)]
    [InlineData("parent@demo.alaga.test", Role.Parent, true)]
    public async Task FreshStart_HasTestLogin(string email, Role role, bool forDemoCentre)
    {
        await using var services = await CreateServicesAsync();
        using var scope = services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<AlagaUser>>();
        var db = scope.ServiceProvider.GetRequiredService<AlagaDbContext>();

        var user = await userManager.FindByEmailAsync(email);

        Assert.NotNull(user);
        Assert.True(user.EmailConfirmed);
        Assert.True(await userManager.CheckPasswordAsync(user, DemoData.Password), "The demo password should sign this login in.");
        Assert.False(await userManager.CheckPasswordAsync(user, "wrong-password"));

        var assignment = Assert.Single(await db.RoleAssignments.Where(r => r.UserId == user.Id).ToListAsync());
        Assert.Equal(role, assignment.Role);
        Assert.Equal(DemoData.OrganisationId, assignment.OrganisationId);
        Assert.Equal(forDemoCentre ? DemoData.CentreId : null, assignment.CentreId);
    }

    [Fact]
    public async Task FreshStart_HasAFrenchSpeakingParent_AsChloesGuardian()
    {
        // Milestone 4.4: the checklist signs in as a parent whose account is in French.
        await using var services = await CreateServicesAsync();
        using var scope = services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<AlagaUser>>();
        var db = scope.ServiceProvider.GetRequiredService<AlagaDbContext>();

        var user = await userManager.FindByEmailAsync(DemoData.FrenchParent.Email);

        Assert.NotNull(user);
        Assert.Equal((DemoData.FrenchParent.DisplayName, "fr", true), (user.DisplayName, user.Language, user.EmailConfirmed));
        Assert.True(await userManager.CheckPasswordAsync(user, DemoData.Password));
        var assignment = Assert.Single(await db.RoleAssignments.Where(r => r.UserId == user.Id).ToListAsync());
        Assert.Equal((Role.Parent, DemoData.OrganisationId, (Guid?)DemoData.CentreId), (assignment.Role, assignment.OrganisationId, assignment.CentreId));
        var link = Assert.Single(await db.ChildContacts.Include(c => c.Contact).Where(c => c.Contact.UserId == user.Id).ToListAsync());
        Assert.Equal((DemoData.Chloe.Id, true, true, PickupPermission.MayPickUp), (link.ChildId, link.IsGuardian, link.IsEmergencyContact, link.Pickup));
    }

    [Fact]
    public async Task FreshStart_HasASupportPerson_WithNoCustomerOfTheirOwn()
    {
        // Milestone 4.5, task 1: the demo's support person reaches a centre only through a support session.
        await using var services = await CreateServicesAsync();
        using var scope = services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<AlagaUser>>();
        var db = scope.ServiceProvider.GetRequiredService<AlagaDbContext>();

        var user = await userManager.FindByEmailAsync(DemoData.SupportEmail);

        Assert.NotNull(user);
        Assert.Equal((DemoData.SupportName, true), (user.DisplayName, user.EmailConfirmed));
        Assert.True(await userManager.CheckPasswordAsync(user, DemoData.Password));
        Assert.Empty(await db.RoleAssignments.Where(r => r.UserId == user.Id).ToListAsync());
        Assert.True(await db.SupportStaff.AnyAsync(s => s.UserId == user.Id));
    }

    [Fact]
    public async Task FreshStart_HasSecondOrganisationWithItsOwnOwner()
    {
        await using var services = await CreateServicesAsync();
        using var scope = services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<AlagaUser>>();
        var db = scope.ServiceProvider.GetRequiredService<AlagaDbContext>();

        var centre = await db.Centres.Include(c => c.Organisation).SingleAsync(c => c.Id == DemoData.SecondCentreId);
        var owner = await userManager.FindByEmailAsync("owner@maple.alaga.test");

        Assert.Equal(DemoData.SecondOrganisationName, centre.Organisation.Name);
        Assert.NotNull(owner);
        var assignment = Assert.Single(await db.RoleAssignments.Where(r => r.UserId == owner.Id).ToListAsync());
        Assert.Equal(Role.Owner, assignment.Role);
        Assert.Equal(DemoData.SecondOrganisationId, assignment.OrganisationId);
        Assert.Null(assignment.CentreId);
    }

    [Fact]
    public async Task MembershipReader_ReturnsOnlyThatPersonsRoles()
    {
        await using var services = await CreateServicesAsync();
        using var scope = services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<AlagaUser>>();
        var director = await userManager.FindByEmailAsync("director@demo.alaga.test");
        Assert.NotNull(director);
        var reader = new MembershipReader(scope.ServiceProvider.GetRequiredService<DbContextOptions<AlagaDbContext>>());

        var membership = Assert.Single(await reader.ForUserAsync(director.Id));

        Assert.Equal(new Membership(DemoData.OrganisationId, DemoData.OrganisationName, Role.Director, DemoData.CentreId, DemoData.CentreName), membership);
        Assert.Empty(await reader.ForUserAsync(Guid.NewGuid()));
    }

    [Fact]
    public async Task SeedingAgain_AddsNothing()
    {
        await using var services = await CreateServicesAsync();

        var before = await CountAsync(services);
        using (var scope = services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<DemoDataSeeder>().SeedAsync();
        }
        var after = await CountAsync(services);

        Assert.Equal((1, 1, 5, 5), before);
        Assert.Equal(before, after);
    }

    [Fact]
    public async Task FreshStart_HasTheRoomsChildrenAndPinsTheMilestone12ChecklistNeeds()
    {
        await using var services = await CreateServicesAsync();
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AlagaDbContext>();

        // Nine toddlers in Busy Bees and four infants in Tiny Steps, each the right age for the room today.
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var children = await db.Children.Where(c => c.CentreId == DemoData.CentreId).ToListAsync();
        var toddlers = children.Where(c => c.RoomId == DemoData.ToddlerRoom.Id).ToList();
        var infants = children.Where(c => c.RoomId == DemoData.InfantRoom.Id).ToList();
        Assert.Equal(9, toddlers.Count);
        Assert.Equal(4, infants.Count);
        Assert.All(toddlers, c => Assert.InRange(c.DateOfBirth, today.AddMonths(-30).AddDays(1), today.AddMonths(-18)));
        Assert.All(infants, c => Assert.True(c.DateOfBirth > today.AddMonths(-18)));

        // Each demo PIN is stored hashed, and the web app's PIN hasher accepts it.
        var hasher = new PasswordHasher<StaffMember>();
        foreach (var member in DemoData.Staff)
        {
            var stored = await db.Staff.SingleAsync(s => s.Id == member.Id);
            if (member.Pin is null)
            {
                Assert.Null(stored.PinHash);
                continue;
            }
            Assert.NotNull(stored.PinHash);
            Assert.DoesNotContain(member.Pin, stored.PinHash);
            Assert.NotEqual(PasswordVerificationResult.Failed, hasher.VerifyHashedPassword(stored, stored.PinHash, member.Pin));
            Assert.Equal(PasswordVerificationResult.Failed, hasher.VerifyHashedPassword(stored, stored.PinHash, "0000"));
        }
    }

    [Fact]
    public async Task FreshStart_HasDemoChildren_WithAPeanutAllergyAndARestrictedContact()
    {
        await using var services = await CreateServicesAsync();
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AlagaDbContext>();

        var rooms = await db.Rooms.Where(r => r.CentreId == DemoData.CentreId).Select(r => r.Id).ToListAsync();
        Assert.Superset(DemoData.Rooms.Select(r => r.Id).ToHashSet(), rooms.ToHashSet());
        var maya = await db.Children
            .Include(c => c.HealthAlerts)
            .Include(c => c.Contacts).ThenInclude(l => l.Contact)
            .SingleAsync(c => c.Id == DemoData.Maya.Id);
        Assert.Equal(DemoData.ToddlerRoom.Id, maya.RoomId);
        var allergy = Assert.Single(maya.HealthAlerts);
        Assert.Equal(("Peanuts", true, HealthAlertKind.Allergy), (allergy.Name, allergy.IsSevere, allergy.Kind));
        var restricted = Assert.Single(maya.Contacts, l => l.Pickup == PickupPermission.MayNotPickUp);
        Assert.Equal(DemoData.RestrictedContactName, restricted.Contact.FullName);
        Assert.NotNull(restricted.PickupNote);

        // The demo parent login is Maya's guardian, ready for the parent's own page (task 6).
        var parent = Assert.Single(maya.Contacts, l => l.Contact.Email == "parent@demo.alaga.test");
        Assert.True(parent.IsGuardian);
        Assert.NotNull(parent.Contact.UserId);
    }

    [Fact]
    public async Task FreshStart_HasMayasPlan_ForHerParentToAgreeTo_AndSeedingAgainAddsNone()
    {
        // Gaps in the plan, task 6: the demo parent agrees to it, and Jordan and Sam still have to read it.
        await using var services = await CreateServicesAsync();
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AlagaDbContext>();
        await scope.ServiceProvider.GetRequiredService<DemoDataSeeder>().SeedAsync();

        var plan = Assert.Single(await db.IndividualPlans.Where(p => p.ChildId == DemoData.Maya.Id).ToListAsync());
        Assert.Equal((DemoData.MayaPlanId, DemoData.MayaPlan), (plan.Id, plan.ToContent()));
        Assert.False(await db.IndividualPlanAgreements.AnyAsync(a => a.PlanId == plan.Id));
        var haveRead = await db.IndividualPlanReadings.Where(r => r.PlanId == plan.Id).Select(r => r.StaffMemberId).ToListAsync();
        Assert.Equal(["Jordan Lee", "Sam Rivera"], DemoData.Staff.Where(s => !haveRead.Contains(s.Id)).Select(s => s.FullName));
    }

    [Fact]
    public async Task FreshStart_HasPhotoConsent_GivenForMost_DeclinedForLeo_AndNotAskedForKai()
    {
        // Milestone 1.4, task 5. A test may have recorded a later answer for a demo child, so this
        // reads the seeded answer: each child's first.
        await using var services = await CreateServicesAsync();
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AlagaDbContext>();
        var childIds = DemoData.Children.Select(c => c.Id).ToList();
        var first = (await db.PhotoConsents.Where(c => childIds.Contains(c.ChildId)).ToListAsync())
            .GroupBy(c => c.ChildId)
            .ToDictionary(g => g.Key, g => g.OrderBy(c => c.RecordedAtUtc).First());

        Assert.Equal((false, "Leo's father, by phone"), (first[DemoData.Leo.Id].IsGiven, first[DemoData.Leo.Id].GivenBy));
        Assert.Equal((true, "Demo Parent, on the enrolment form"), (first[DemoData.Maya.Id].IsGiven, first[DemoData.Maya.Id].GivenBy));
        Assert.False(first.ContainsKey(DemoData.Kai.Id));
        Assert.All(DemoData.Children.Where(c => c != DemoData.Leo && c != DemoData.Kai), c => Assert.True(first[c.Id].IsGiven, c.FirstName));
    }

    [Fact]
    public async Task SeedingAgain_AddsNoRoomsChildrenContactsOrConsentAnswers()
    {
        await using var services = await CreateServicesAsync();

        var before = await CountChildrenAsync(services);
        using (var scope = services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<DemoDataSeeder>().SeedAsync();
        }
        var after = await CountChildrenAsync(services);

        Assert.Equal((DemoData.Rooms.Count, DemoData.Children.Count, 3, 3, 2), (before.Rooms, before.Children, before.Contacts, before.Links, before.Alerts));
        Assert.True(before.Consents >= DemoData.Children.Count - 1, $"Each demo child but Kai has an answer: {before.Consents}.");
        Assert.Equal(before, after);
    }

    [Fact]
    public async Task FreshStart_HasTheWaitlist_AndPolicy_The25ChecklistRanks_AndSeedingAgainAddsNone()
    {
        await using var services = await CreateServicesAsync();
        var ids = DemoData.Waitlist.Select(i => i.Id).ToList();
        using (var scope = services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AlagaDbContext>();
            var inquiries = await db.Inquiries.Where(i => ids.Contains(i.Id)).OrderBy(i => i.ChildFirstName).ToListAsync();
            Assert.Equal(
                [("Elena", WaitlistPriority.None), ("Mila", WaitlistPriority.None), ("Theo", WaitlistPriority.Sibling)],
                inquiries.Select(i => (i.ChildFirstName, i.Priority)).ToList());
            Assert.All(inquiries, i => Assert.Equal((DemoData.CentreId, (DateTimeOffset?)null), (i.CentreId, i.ClosedAtUtc)));
            Assert.All(inquiries, i => Assert.EndsWith("@example.com", i.ParentEmail, StringComparison.Ordinal));
            // Each child waits in a different group: a baby, a toddler and a preschooler on their start dates.
            var centre = await db.Centres.SingleAsync(c => c.Id == DemoData.CentreId);
            Assert.False(string.IsNullOrWhiteSpace(centre.WaitlistPolicy));
        }

        using (var scope = services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<DemoDataSeeder>().SeedAsync();
        }
        using (var scope = services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AlagaDbContext>();
            Assert.Equal(3, await db.Inquiries.CountAsync(i => ids.Contains(i.Id)));
        }
    }

    [Fact]
    public async Task FreshStart_HasTheObservations_The31ChecklistNeeds_AndSeedingAgainAddsNone()
    {
        // Milestone 3.1, task 5: Maya has three shared and one not; Kai, Sofia, Amir and Mateo have none.
        await using var services = await CreateServicesAsync();
        var ids = DemoData.Observations.Select(o => o.Id).ToList();
        using (var scope = services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AlagaDbContext>();
            var observations = await db.Observations.Include(o => o.Children).Where(o => ids.Contains(o.Id)).ToListAsync();
            Assert.Equal(DemoData.Observations.Count, observations.Count);
            var mayas = observations.Where(o => o.Children.Any(l => l.ChildId == DemoData.Maya.Id)).ToList();
            Assert.Equal((4, 3), (mayas.Count, mayas.Count(o => o.SharedWithFamily)));
            Assert.All(observations, o => Assert.Equal(("Demo data", (Guid?)null, DemoData.CentreId), (o.RecordedByName, o.PhotoId, o.CentreId)));
            var observed = observations.SelectMany(o => o.Children).Select(l => l.ChildId).ToHashSet();
            Assert.All(new[] { DemoData.Kai, DemoData.Sofia, DemoData.Amir, DemoData.Mateo }, c => Assert.DoesNotContain(c.Id, observed));
        }

        using (var scope = services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<DemoDataSeeder>().SeedAsync();
        }
        using (var scope = services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AlagaDbContext>();
            Assert.Equal(DemoData.Observations.Count, await db.Observations.CountAsync(o => ids.Contains(o.Id)));
            Assert.Equal(DemoData.Observations.Sum(o => o.Children.Count), await db.ObservationChildren.CountAsync(l => ids.Contains(l.ObservationId)));
        }
    }

    [Fact]
    public async Task FreshStart_HasBusyBeesPlanForNextWeek_AndSeedingAgainAddsNone()
    {
        // Milestone 3.2, task 3: something each weekday next week, at the centre's local days.
        await using var services = await CreateServicesAsync();
        var ids = DemoData.PlannedActivities.Select(a => a.Id).ToList();
        using (var scope = services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AlagaDbContext>();
            var planned = await db.PlannedActivities.Where(a => ids.Contains(a.Id)).ToListAsync();
            Assert.Equal(DemoData.PlannedActivities.Count, planned.Count);
            // The week after the day the demo data was made, at the centre (not the day this test runs).
            var seededOn = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(planned.Min(a => a.PlannedAtUtc), TimeZoneInfo.FindSystemTimeZoneById("America/Toronto")).DateTime);
            var nextMonday = Alaga.Web.Planner.PlannerRules.MondayOf(seededOn).AddDays(7);
            Assert.All(planned, a => Assert.Equal((DemoData.CentreId, DemoData.ToddlerRoom.Id, "Demo data", (DateTimeOffset?)null), (a.CentreId, a.RoomId, a.PlannedByName, a.DoneAtUtc)));
            Assert.Equal(Enumerable.Range(0, 5).Select(i => nextMonday.AddDays(i)), planned.Select(a => a.Day).Distinct().Order());
            Assert.Equal(DemoData.PlannedActivities.Select(d => (d.Title, nextMonday.AddDays(d.Weekday))).Order(),
                planned.Select(a => (a.Title, a.Day)).Order());
        }

        using (var scope = services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<DemoDataSeeder>().SeedAsync();
        }
        using (var scope = services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AlagaDbContext>();
            Assert.Equal(DemoData.PlannedActivities.Count, await db.PlannedActivities.CountAsync(a => ids.Contains(a.Id)));
        }
    }

    [Fact]
    public async Task FreshStart_HasTheDemoStaffsCredentials_AndSeedingAgainAddsNone()
    {
        // Milestone 3.3, task 3: each demo credential once, with its days counted from the day the
        // demo data was made, at the centre (not the day this test runs).
        await using var services = await CreateServicesAsync();
        var ids = DemoData.StaffCredentials.Select(c => c.Id).ToList();
        using (var scope = services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AlagaDbContext>();
            var stored = await db.StaffCredentials.Where(c => ids.Contains(c.Id)).ToListAsync();
            Assert.Equal(DemoData.StaffCredentials.Count, stored.Count);
            var seededOn = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(stored.Min(c => c.RecordedAtUtc), TimeZoneInfo.FindSystemTimeZoneById("America/Toronto")).DateTime);
            Assert.Equal(
                DemoData.StaffCredentials.Select(d => (d.Id, d.StaffId, d.Kind, seededOn.AddDays(-d.IssuedDaysAgo), d.ExpiresInDays is { } e ? seededOn.AddDays(e) : (DateOnly?)null, d.Reference)).Order(),
                stored.Select(c => (c.Id, c.StaffMemberId, c.Kind, c.IssuedOn, c.ExpiresOn, c.Reference)).Order());
            Assert.All(stored, c => Assert.Equal((DemoData.OrganisationId, "Demo data"), (c.OrganisationId, c.RecordedByName)));
        }

        using (var scope = services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<DemoDataSeeder>().SeedAsync();
        }
        using (var scope = services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AlagaDbContext>();
            Assert.Equal(DemoData.StaffCredentials.Count, await db.StaffCredentials.CountAsync(c => ids.Contains(c.Id)));
        }
    }

    [Fact]
    public async Task FreshStart_HasEveryDemoChildsUsualWeek_AndSeedingAgainAddsNone()
    {
        // Milestone 3.4, task 1: each demo child's usual week once, from the day they started.
        await using var services = await CreateServicesAsync();
        var ids = DemoData.UsualWeeks.Select(w => w.Id).ToList();
        using (var scope = services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AlagaDbContext>();
            var stored = await db.ChildSchedules.Where(w => ids.Contains(w.Id)).ToListAsync();
            Assert.Equal(DemoData.UsualWeeks.Count, stored.Count);
            var started = await db.Children.Where(c => stored.Select(w => w.ChildId).Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.StartDate);
            Assert.All(stored, w => Assert.Equal((started[w.ChildId], DemoData.OrganisationId, "Demo data"), ((DateOnly?)w.StartsOn, w.OrganisationId, w.RecordedByName)));
            var maya = Alaga.Web.Children.ChildScheduleService.RowOf(stored.Single(w => w.ChildId == DemoData.Maya.Id));
            Assert.Equal("Monday to Friday, 8:00 AM to 4:30 PM", Alaga.Web.Children.UsualWeekRules.Describe(maya.Days));
            var kai = Alaga.Web.Children.ChildScheduleService.RowOf(stored.Single(w => w.ChildId == DemoData.Kai.Id));
            Assert.Equal("Monday, Wednesday and Friday, 8:00 AM to 4:00 PM", Alaga.Web.Children.UsualWeekRules.Describe(kai.Days));
        }

        using (var scope = services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<DemoDataSeeder>().SeedAsync();
        }
        using (var scope = services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AlagaDbContext>();
            Assert.Equal(DemoData.UsualWeeks.Count, await db.ChildSchedules.CountAsync(w => ids.Contains(w.Id)));
        }
    }

    [Fact]
    public async Task FreshStart_HasTheStaffsShifts_TheLastPayPeriodsPunches_AndJordansRequest_AndSeedingAgainAddsNone()
    {
        // Milestone 3.4, task 7: next week's shifts and the last pay period's, with its punches, and
        // Jordan's request for next Friday, each once, by its id, from the day the demo data was made.
        await using var services = await CreateServicesAsync();
        var shiftIds = new[] { -2, -1, 0 }
            .SelectMany(w => DemoData.ShiftPatterns.SelectMany(p => Enumerable.Range(0, 5).Select(d => DemoData.ShiftId(w, p.StaffIndex, d))))
            .ToList();
        var toronto = TimeZoneInfo.FindSystemTimeZoneById("America/Toronto");
        int punchCount;
        using (var scope = services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AlagaDbContext>();
            var shifts = await db.StaffShifts.Where(x => shiftIds.Contains(x.Id)).ToListAsync();
            Assert.Equal(90, shifts.Count);
            var seededOn = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(shifts.Min(x => x.PlannedAtUtc), toronto).DateTime);
            var monday = Alaga.Web.Planner.PlannerRules.MondayOf(seededOn);
            // Each week is Monday to Friday: the two weeks before the week it was made, and the week after.
            Assert.Equal(
                Enumerable.Range(0, 5).Select(d => monday.AddDays(d - 14))
                    .Concat(Enumerable.Range(0, 5).Select(d => monday.AddDays(d - 7)))
                    .Concat(Enumerable.Range(0, 5).Select(d => monday.AddDays(d + 7))),
                shifts.Select(x => x.Day).Distinct().Order());
            var grace = shifts.Single(x => x.Id == DemoData.ShiftId(0, 0, 0));
            Assert.Equal((DemoData.Staff[0].Id, DemoData.ToddlerRoom.Id, new TimeOnly(7, 0), new TimeOnly(15, 0), 30, monday.AddDays(7)),
                (grace.StaffMemberId, grace.RoomId, grace.StartsAt, grace.EndsAt, grace.BreakMinutes, grace.Day));
            Assert.Null(shifts.Single(x => x.Id == DemoData.ShiftId(0, 5, 0)).RoomId);

            // The four educators' punches for the ten weekdays, but for Liam's missed clock out.
            var punches = await db.TimePunches.Where(p => p.CentreId == DemoData.CentreId && p.TabletId == null).ToListAsync();
            punchCount = punches.Count;
            Assert.Equal(4 * 10 * 4 - 1, punches.Count(p => p.Id.ToString().StartsWith("0a1a6a00-0000-4000-8000-0009", StringComparison.Ordinal)));
            Assert.DoesNotContain(punches, p => p.Id == DemoData.PunchId(1, DemoData.MissedClockOutDay, (int)TimePunchKind.ClockOut));
            var graceIn = punches.Single(p => p.Id == DemoData.PunchId(0, 0, (int)TimePunchKind.ClockIn));
            Assert.Equal(new DateTimeOffset(monday.AddDays(-14).ToDateTime(new TimeOnly(6, 58)), toronto.GetUtcOffset(monday.AddDays(-14).ToDateTime(new TimeOnly(6, 58)))),
                graceIn.AtUtc);
            // The demo leaves nobody on the clock: each educator's last punch is a clock out.
            Assert.All(punches.GroupBy(p => p.StaffMemberId), g => Assert.Equal(TimePunchKind.ClockOut, g.MaxBy(p => p.AtUtc)!.Kind));

            var jordan = await db.TimeOffRequests.SingleAsync(r => r.Id == DemoData.JordanTimeOffId);
            Assert.Equal((DemoData.Staff[3].Id, monday.AddDays(11), monday.AddDays(11), "Medical appointment"),
                (jordan.StaffMemberId, jordan.FirstDay, jordan.LastDay, jordan.Note));
        }

        using (var scope = services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<DemoDataSeeder>().SeedAsync();
        }
        using (var scope = services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AlagaDbContext>();
            Assert.Equal(90, await db.StaffShifts.CountAsync(x => shiftIds.Contains(x.Id)));
            Assert.Equal(punchCount, await db.TimePunches.CountAsync(p => p.CentreId == DemoData.CentreId && p.TabletId == null));
            Assert.Equal(1, await db.TimeOffRequests.CountAsync(r => r.Id == DemoData.JordanTimeOffId));
        }
    }

    [Fact]
    public async Task FreshStart_HasTheSafetyRecords_The35ChecklistNeeds_AndSeedingAgainAddsNone()
    {
        // Milestone 3.5, task 7: two past serious occurrences with their checklist and notice, fire
        // drills with last month missed, a fire alarm test, the open gate hazard and a removed one.
        await using var services = await CreateServicesAsync();
        var toronto = TimeZoneInfo.FindSystemTimeZoneById("America/Toronto");
        var occurrenceIds = DemoData.Occurrences.Select(o => o.Id).ToList();
        var drillIds = Enumerable.Range(2, 5).Select(DemoData.DrillId).Append(DemoData.FireAlarmTestId).ToList();
        Guid[] hazardIds = [DemoData.GateHazardId, DemoData.CupboardHazardId];
        using (var scope = services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AlagaDbContext>();
            var occurrences = await db.SeriousOccurrences.Where(o => occurrenceIds.Contains(o.Id)).OrderByDescending(o => o.OccurredAtUtc).ToListAsync();
            Assert.Equal(
                [(SeriousOccurrenceCategory.MissingOrUnsupervised, "Missing, child found"), (SeriousOccurrenceCategory.UnplannedDisruption, "Flood")],
                occurrences.Select(o => (o.Category, o.Subcategory!)));
            var seededOn = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(occurrences[0].OccurredAtUtc, toronto).DateTime).AddDays(DemoData.Occurrences[0].DaysAgo);
            Assert.Equal(6, await db.SeriousOccurrenceSteps.CountAsync(s => occurrenceIds.Contains(s.SeriousOccurrenceId) && s.Kind != SeriousOccurrenceStepKind.Update));
            var late = await db.SeriousOccurrenceSteps.SingleAsync(s => s.SeriousOccurrenceId == DemoData.Occurrences[1].Id && s.Kind == SeriousOccurrenceStepKind.MinistryReported);
            Assert.Equal(TimeSpan.FromHours(26), late.DoneAtUtc - occurrences[1].AwareAtUtc);
            Assert.Equal(2, await db.SeriousOccurrenceNotices.CountAsync(n => occurrenceIds.Contains(n.SeriousOccurrenceId)));

            var drills = await db.SafetyDrills.Where(d => drillIds.Contains(d.Id)).ToListAsync();
            Assert.Equal(6, drills.Count);
            var monthStart = new DateOnly(seededOn.Year, seededOn.Month, 1);
            var fireDrillDays = drills.Where(d => d.Kind == SafetyDrillKind.FireDrill)
                .Select(d => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(d.HeldAtUtc, toronto).DateTime)).Order().ToList();
            Assert.Equal(Enumerable.Range(2, 5).Select(m => monthStart.AddMonths(-m).AddDays(9)).Order(), fireDrillDays);
            Assert.DoesNotContain(fireDrillDays, d => d >= monthStart.AddMonths(-1));

            var hazards = await db.Hazards.Where(h => hazardIds.Contains(h.Id)).ToListAsync();
            Assert.Equal(2, hazards.Count);
            Assert.False(hazards.Single(h => h.Id == DemoData.GateHazardId).IsCommon);
            // Still open: the demo adds no step to it (the 3.5 checklist, which may run first, tells the families).
            Assert.DoesNotContain(HazardStepKind.Removed, await db.HazardSteps.Where(s => s.HazardId == DemoData.GateHazardId).Select(s => s.Kind).ToListAsync());
            Assert.Equal(HazardStepKind.Removed, (await db.HazardSteps.SingleAsync(s => s.HazardId == DemoData.CupboardHazardId)).Kind);
        }

        using (var scope = services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<DemoDataSeeder>().SeedAsync();
        }
        using (var scope = services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AlagaDbContext>();
            Assert.Equal(2, await db.SeriousOccurrences.CountAsync(o => occurrenceIds.Contains(o.Id)));
            Assert.Equal(6, await db.SeriousOccurrenceSteps.CountAsync(s => occurrenceIds.Contains(s.SeriousOccurrenceId) && s.Kind != SeriousOccurrenceStepKind.Update));
            Assert.Equal(6, await db.SafetyDrills.CountAsync(d => drillIds.Contains(d.Id)));
            Assert.Equal(2, await db.Hazards.CountAsync(h => hazardIds.Contains(h.Id)));
        }
    }

    [Fact]
    public async Task FreshStart_HasTheRecords_The36ChecklistNeeds_AndSeedingAgainAddsNone()
    {
        // Milestone 3.6, task 4: Aria's unsigned incident and Isla's nap three days back, Jordan's
        // expired first aid, and every weekday of last month for Aria and Olivia in Busy Bees.
        await using var services = await CreateServicesAsync();
        var toronto = TimeZoneInfo.FindSystemTimeZoneById("America/Toronto");
        var sleepIds = Enumerable.Range(0, 6).Select(DemoData.SleepRecordId).ToList();
        var packIds = Enumerable.Range(1, 31).SelectMany(d => Enumerable.Range(0, 2).SelectMany(c => Enumerable.Range(0, 4).Select(k => DemoData.PackRecordId(d, c, k)))).ToList();
        int packAttendance, packEntries;
        using (var scope = services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AlagaDbContext>();
            var incident = await db.Incidents.SingleAsync(i => i.Id == DemoData.UnsignedIncidentId);
            Assert.Equal((DemoData.Aria.Id, (DateTimeOffset?)null, (int?)0), (incident.ChildId, incident.SignedAtUtc, incident.FamilyEmailCount));
            var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(incident.OccurredAtUtc, toronto).DateTime);
            var seededOn = day.AddDays(DemoData.InspectionDaysAgo);

            Assert.Equal(2, await db.AttendanceEvents.CountAsync(e => sleepIds.Contains(e.Id)));
            var nap = await db.ReportEntries.SingleAsync(e => e.Id == DemoData.SleepRecordId(1));
            Assert.Equal((DemoData.Isla.Id, day), (nap.ChildId, DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(nap.StartedAtUtc!.Value, toronto).DateTime)));
            var checks = await db.ReportEntries.Where(e => sleepIds.Contains(e.Id) && e.Kind == ReportEntryKind.SleepCheck).OrderBy(e => e.OccurredAtUtc).ToListAsync();
            Assert.Equal([TimeSpan.FromMinutes(15), TimeSpan.FromMinutes(40)], checks.Zip(checks.Skip(1), (a, b) => b.OccurredAtUtc - a.OccurredAtUtc));

            var jordan = await db.StaffCredentials.SingleAsync(c => c.Id == new Guid("0a1a6a00-0000-4000-8000-000000006013"));
            Assert.Equal(seededOn.AddDays(-10), jordan.ExpiresOn);

            var first = new DateOnly(seededOn.Year, seededOn.Month, 1).AddMonths(-1);
            var weekdays = Enumerable.Range(0, first.AddMonths(1).DayNumber - first.DayNumber).Select(first.AddDays)
                .Count(d => d.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday));
            var packEvents = await db.AttendanceEvents.Where(e => packIds.Contains(e.Id)).ToListAsync();
            packAttendance = packEvents.Count;
            packEntries = await db.ReportEntries.CountAsync(e => packIds.Contains(e.Id));
            Assert.All(packEvents, e => Assert.Equal(first.Month, TimeZoneInfo.ConvertTime(e.OccurredAtUtc, toronto).Month));
            Assert.All(packEvents.Where(e => e.Kind == AttendanceKind.ChildCheckedIn), e => Assert.Equal(DemoData.ToddlerRoom.Id, e.RoomId));
            // Each weekday: two check-ins and two check-outs; two lunches and Aria's nap.
            Assert.Equal((weekdays * 4, weekdays * 3), (packAttendance, packEntries));
        }

        using (var scope = services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<DemoDataSeeder>().SeedAsync();
        }
        using (var scope = services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AlagaDbContext>();
            Assert.Equal(1, await db.Incidents.CountAsync(i => i.Id == DemoData.UnsignedIncidentId));
            Assert.Equal(6, await db.AttendanceEvents.CountAsync(e => sleepIds.Contains(e.Id)) + await db.ReportEntries.CountAsync(e => sleepIds.Contains(e.Id)));
            Assert.Equal(packAttendance, await db.AttendanceEvents.CountAsync(e => packIds.Contains(e.Id)));
            Assert.Equal(packEntries, await db.ReportEntries.CountAsync(e => packIds.Contains(e.Id)));
        }
    }

    private static async Task<(int Rooms, int Children, int Contacts, int Links, int Alerts, int Consents)> CountChildrenAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AlagaDbContext>();
        var roomIds = DemoData.Rooms.Select(r => r.Id).ToList();
        var childIds = DemoData.Children.Select(c => c.Id).ToList();
        Guid[] contactIds = [DemoData.DemoParentContactId, DemoData.RestrictedContactId, DemoData.GrandmotherContactId];
        return (
            await db.Rooms.CountAsync(r => roomIds.Contains(r.Id)),
            await db.Children.CountAsync(c => childIds.Contains(c.Id)),
            await db.Contacts.CountAsync(c => contactIds.Contains(c.Id)),
            await db.ChildContacts.CountAsync(l => contactIds.Contains(l.ContactId)),
            await db.HealthAlerts.CountAsync(a => childIds.Contains(a.ChildId)),
            await db.PhotoConsents.CountAsync(c => childIds.Contains(c.ChildId)));
    }

    private static async Task<(int Organisations, int Centres, int Users, int Roles)> CountAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AlagaDbContext>();
        var demoUsers = db.Users.Where(u => DemoEmails.Contains(u.Email!));
        return (
            await db.Organisations.CountAsync(o => o.Id == DemoData.OrganisationId),
            await db.Centres.CountAsync(c => c.Id == DemoData.CentreId),
            await demoUsers.CountAsync(),
            await db.RoleAssignments.CountAsync(r => demoUsers.Any(u => u.Id == r.UserId)));
    }
}
