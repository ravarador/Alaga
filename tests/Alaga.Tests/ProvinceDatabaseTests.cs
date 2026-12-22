using System.Security.Claims;
using Alaga.Data.Entities;
using Alaga.Data.Rules;
using Alaga.Data.Tenancy;
using Alaga.Ratios;
using Alaga.Web.Email;
using Alaga.Web.Enrollment;
using Alaga.Web.Identity;
using Alaga.Web.Setup;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace Alaga.Tests;

/// <summary>
/// Alberta plan, tasks 2, 3 and 6, against SQL Server: one organisation with a centre in Ontario and
/// one in Alberta, each with its own province's age groups, ratios, time zone and waitlist; which
/// provinces can be chosen; putting a wrong choice right; and the kind of care a family asks for.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class ProvinceDatabaseTests(AspireAppFixture fixture)
{
    private static readonly OfferedProvinces Both = OfferedProvinces.From("ON, AB");

    private async Task<Organisation> SavedOrganisationAsync(string name)
    {
        var organisation = new Organisation { Id = Guid.NewGuid(), Name = name, CreatedAtUtc = DateTimeOffset.UtcNow };
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        db.Add(organisation);
        await db.SaveChangesAsync();
        return organisation;
    }

    private static ClaimsPrincipal Owner(Organisation organisation) => SignedInDatabase.Person(organisation.Id, Role.Owner, centreId: null, "Olive Owner");

    private SetupService Setup(ClaimsPrincipal user, OfferedProvinces? offered = null) =>
        new(new SignedInDatabase(fixture, user), new CurrentUser { User = user }, TimeProvider.System, offered ?? Both);

    [Fact]
    public async Task Migrations_LoadAlbertasPack_BesideOntarios()
    {
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);

        var pack = await db.RulePacks.AsNoTracking().Include(p => p.RatioRules).SingleAsync(p => p.Id == AlbertaRules.Pack2021Id);

        Assert.Equal(("AB", new DateOnly(2021, 2, 1), null, 7, null), (pack.Province, pack.EffectiveFrom, pack.EffectiveTo, pack.TwoAdultsFromChildren, pack.TwoAdultsFromInfants));
        Assert.Equal(
            ["DayCare19MonthsTo2Years 1:6 max 12, at rest 1:12", "DayCare3Years 1:8 max 16, at rest 1:16", "DayCare4YearsAndOlder 1:10 max 20, at rest 1:20",
             "Infant12To18Months 1:4 max 8, at rest 1:8", "InfantUnder12Months 1:3 max 6, at rest 1:6", "OutOfSchoolCare 1:15 max 30, at rest :",
             "PreschoolCare3YearsAndOlder 1:12 max , at rest :", "PreschoolCareUnder3Years 1:6 max , at rest :"],
            pack.RatioRules.Select(r => $"{r.AgeGroup} {r.RatioText} max {r.MaxGroupSize}, at rest {r.ReducedStaff}:{r.ReducedChildren}").Order());

        // The rule book gives each province its own groups, and none before its first pack.
        var book = new RatioRuleBook(db);
        Assert.Equal(AlbertaRules.Ratios2021.Select(r => r.Id), (await book.AllAsync("AB", new DateOnly(2026, 12, 22))).Select(r => r.Id));
        Assert.Equal(OntarioRules.Ratios2015.Select(r => r.Id), (await book.AllAsync("ON", new DateOnly(2026, 12, 22))).Select(r => r.Id));
        Assert.Empty(await book.AllAsync("AB", new DateOnly(2021, 1, 31)));
    }

    /// <summary>Alberta plan, task 4: how each province's rules work is in its pack, so the guard needs no code of its own for it.</summary>
    [Fact]
    public async Task TheGuardsRules_ComeFromTheDatabase_ForEachProvince()
    {
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        foreach (var (pack, ratios) in new[] { (OntarioRules.Pack2015, OntarioRules.Ratios2015), (AlbertaRules.Pack2021, AlbertaRules.Ratios2021) })
        {
            var stored = await db.RulePacks.AsNoTracking().Include(p => p.RatioRules).SingleAsync(p => p.Id == pack.Id);
            var expected = GuardRuleBook.ToGuardRules(pack, ratios);
            var actual = GuardRuleBook.ToGuardRules(stored, stored.RatioRules);

            Assert.Equal(expected with { Rules = [] }, actual with { Rules = [] });
            Assert.Equal(expected.Rules.OrderBy(r => r.AgeGroup), actual.Rules.OrderBy(r => r.AgeGroup));
        }

        var alberta = GuardRuleBook.ToGuardRules(
            await db.RulePacks.AsNoTracking().SingleAsync(p => p.Id == AlbertaRules.Pack2021Id),
            await db.RatioRules.AsNoTracking().Where(r => r.RulePackId == AlbertaRules.Pack2021Id).ToListAsync());
        Assert.Equal(
            ("AB", ReducedRatios.RestOnly, 7, 7, new InfantsApartRule(3, new TimeOnly(8, 30), new TimeOnly(16, 30))),
            (alberta.Province, alberta.ReducedRatios, alberta.SupervisorAllDayBelow, alberta.SupervisorHalfDayBelow, alberta.InfantsApart));
        Assert.Equal((MixedAges.Majority, false, false), Methods(AgeGroup.DayCare3Years));
        Assert.Equal((MixedAges.Majority, true, false), Methods(AgeGroup.OutOfSchoolCare));
        Assert.Equal((MixedAges.Youngest, true, true), Methods(AgeGroup.PreschoolCareUnder3Years));

        (MixedAges, bool, bool) Methods(AgeGroup ageGroup)
        {
            var rule = alberta.For(ageGroup);
            return (rule.MixedAges, rule.SupervisorAlwaysCounts, rule.ParentVolunteersCount);
        }
    }

    [Fact]
    public async Task AnAlbertaDaycareRoom_MayHaveARestPeriod_WithinTheCentresHours()
    {
        var organisation = await SavedOrganisationAsync("Rest periods");
        var setup = Setup(Owner(organisation));
        var calgary = await setup.AddCentreAsync("Calgary", "AB");
        await setup.SetCentreHoursAsync(calgary, "America/Edmonton", new TimeOnly(7, 0), new TimeOnly(18, 0), isOpen24Hours: false);

        // Two and a half hours: longer than Ontario allows, and fine here.
        await setup.AddRoomAsync(calgary, "Poplar", AgeGroup.DayCare19MonthsTo2Years, 12, new TimeOnly(12, 30), 150);
        var room = Assert.Single(Assert.Single(await setup.LoadRoomsAsync()).Rooms);
        Assert.Equal("12:30 PM to 3:00 PM", room.RestPeriodText);

        var refused = await Assert.ThrowsAsync<SetupRefusedException>(() => setup.AddRoomAsync(calgary, "After school", AgeGroup.OutOfSchoolCare, 30, new TimeOnly(15, 30), 30));
        Assert.StartsWith("Only daycare rooms have a rest ratio", refused.Message);

        // The hours can't leave the rest period outside them.
        refused = await Assert.ThrowsAsync<SetupRefusedException>(
            () => setup.SetCentreHoursAsync(calgary, "America/Edmonton", new TimeOnly(7, 0), new TimeOnly(14, 0), isOpen24Hours: false));
        Assert.Equal("Poplar's rest period would fall outside these hours. Change it on the Rooms page first.", refused.Message);
    }

    [Fact]
    public async Task OneOrganisation_HasACentreInEachProvince_EachWithItsOwnRules()
    {
        var organisation = await SavedOrganisationAsync("Two provinces");
        var setup = Setup(Owner(organisation));

        Assert.Equal(["AB", "ON"], await setup.ProvincesAsync());
        var toronto = await setup.AddCentreAsync("Toronto", "ON");
        var calgary = await setup.AddCentreAsync("Calgary", "AB");

        // Each centre starts on its province's usual time zone.
        var centres = (await setup.LoadOrganisationAsync()).Centres.ToDictionary(c => c.Id);
        Assert.Equal(("ON", "America/Toronto", false), (centres[toronto].Province, centres[toronto].TimeZoneId, centres[toronto].HasRooms));
        Assert.Equal(("AB", "America/Edmonton", false), (centres[calgary].Province, centres[calgary].TimeZoneId, centres[calgary].HasRooms));

        await setup.AddRoomAsync(toronto, "Toddlers", AgeGroup.Toddler, 15);
        await setup.AddRoomAsync(calgary, "Bears", AgeGroup.DayCare19MonthsTo2Years, 14);

        // A room takes only its own province's age groups.
        var wrong = await Assert.ThrowsAsync<SetupRefusedException>(() => setup.AddRoomAsync(calgary, "Toddlers", AgeGroup.Toddler, 15));
        Assert.Equal("Choose an age group from the list for Alberta.", wrong.Message);
        wrong = await Assert.ThrowsAsync<SetupRefusedException>(() => setup.AddRoomAsync(toronto, "Bears", AgeGroup.DayCare19MonthsTo2Years, 12));
        Assert.Equal("Choose an age group from the list for Ontario.", wrong.Message);

        var rooms = (await setup.LoadRoomsAsync()).ToDictionary(c => c.CentreId);
        Assert.Equal(("ON", 6, AgeGroup.Toddler), (rooms[toronto].Province, rooms[toronto].AgeGroups.Count, rooms[toronto].UsualAgeGroup));
        Assert.Equal(("AB", 8, AgeGroup.InfantUnder12Months), (rooms[calgary].Province, rooms[calgary].AgeGroups.Count, rooms[calgary].UsualAgeGroup));
        var toddlers = Assert.Single(rooms[toronto].Rooms);
        Assert.Equal(("1:5", 15), (toddlers.Rule!.RatioText, toddlers.Rule.MaxGroupSize));
        Assert.Empty(toddlers.Warnings);
        var bears = Assert.Single(rooms[calgary].Rooms);
        Assert.Equal(("1:6", 12), (bears.Rule!.RatioText, bears.Rule.MaxGroupSize));
        Assert.Equal(["The capacity of 14 is more than the maximum of 12 for a group aged 19 months to under 3 years."], bears.Warnings);

        // Changing a room is held to the same list.
        await Assert.ThrowsAsync<SetupRefusedException>(() => setup.UpdateRoomAsync(bears.Id, "Bears", AgeGroup.Preschool, 12));
        await setup.UpdateRoomAsync(bears.Id, "Bears", AgeGroup.DayCare3Years, 14);
        Assert.Empty((await setup.LoadRoomsAsync()).Single(c => c.CentreId == calgary).Rooms.Single().Warnings);
    }

    [Fact]
    public async Task ACentre_CantBeInAProvinceTheSiteDoesntOffer_OrOneWithoutRules()
    {
        var organisation = await SavedOrganisationAsync("Not offered");
        // Without the setting, a site offers both provinces that have rules (task 6); this one leaves Alberta out.
        Assert.Equal(["AB", "ON"], await Setup(Owner(organisation), OfferedProvinces.Default).ProvincesAsync());
        var ontarioOnly = Setup(Owner(organisation), OfferedProvinces.From("ON"));
        Assert.Equal(["ON"], await ontarioOnly.ProvincesAsync());

        // British Columbia is offered here but has no rule pack, so it can't be chosen either.
        var withoutRules = Setup(Owner(organisation), OfferedProvinces.From("ON,BC"));
        Assert.Equal(["ON"], await withoutRules.ProvincesAsync());

        foreach (var (setup, province) in new[] { (ontarioOnly, "AB"), (withoutRules, "BC"), (ontarioOnly, ""), (ontarioOnly, null) })
        {
            var refused = await Assert.ThrowsAsync<SetupRefusedException>(() => setup.AddCentreAsync("Somewhere", province));
            Assert.Equal("Choose the centre's province.", refused.Message);
        }
        Assert.Empty((await ontarioOnly.LoadOrganisationAsync()).Centres);
    }

    [Fact]
    public async Task AWrongProvince_CanBePutRight_UntilTheCentreHasARoom()
    {
        var organisation = await SavedOrganisationAsync("Wrong province");
        var setup = Setup(Owner(organisation));
        var centre = await setup.AddCentreAsync("Bow River", "ON");
        await setup.SetCentreHoursAsync(centre, "America/Toronto", new TimeOnly(7, 0), new TimeOnly(18, 0), isOpen24Hours: false);

        await setup.SetCentreProvinceAsync(centre, "AB");

        // The hours stay as local times, now in Alberta's time zone.
        var saved = Assert.Single((await setup.LoadOrganisationAsync()).Centres);
        Assert.Equal(("AB", "America/Edmonton", "7:00 AM to 6:00 PM, Alberta time"), (saved.Province, saved.TimeZoneId, saved.HoursText));

        // Another organisation's owner doesn't find the centre, and a province not on offer is refused.
        var stranger = Setup(Owner(await SavedOrganisationAsync("Stranger")));
        Assert.Equal("That centre wasn't found.", (await Assert.ThrowsAsync<SetupRefusedException>(() => stranger.SetCentreProvinceAsync(centre, "ON"))).Message);
        Assert.Equal("Choose the centre's province.", (await Assert.ThrowsAsync<SetupRefusedException>(() => setup.SetCentreProvinceAsync(centre, "MB"))).Message);

        await setup.AddRoomAsync(centre, "Bears", AgeGroup.DayCare3Years, 16);
        var refused = await Assert.ThrowsAsync<SetupRefusedException>(() => setup.SetCentreProvinceAsync(centre, "ON"));
        Assert.Equal("Bow River has rooms, whose age groups follow its province's rules, so its province can't change.", refused.Message);
        saved = Assert.Single((await setup.LoadOrganisationAsync()).Centres);
        Assert.Equal(("AB", true), (saved.Province, saved.HasRooms));

        // The one change is in the audit log, under the owner's name.
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(organisation.Id));
        var changes = await db.AuditLog.AsNoTracking().Where(e => e.EntityType == "Centre" && e.Changes.Contains("\"Province\"") && e.Action == AuditAction.Modified).ToListAsync();
        var change = Assert.Single(changes);
        Assert.Equal("Olive Owner", change.ActorName);
        Assert.Contains("\"Province\":{\"old\":\"ON\",\"new\":\"AB\"}", change.Changes);
        Assert.Contains("\"TimeZoneId\":{\"old\":\"America/Toronto\",\"new\":\"America/Edmonton\"}", change.Changes);
    }

    [Fact]
    public async Task TheWaitlist_UsesTheCentresOwnAgeGroups_AndPrograms()
    {
        var organisation = await SavedOrganisationAsync("Two waitlists");
        var owner = Owner(organisation);
        var setup = Setup(owner);
        var toronto = await setup.AddCentreAsync("Waitlist Toronto", "ON");
        var calgary = await setup.AddCentreAsync("Waitlist Calgary", "AB");
        var afterSchool = await setup.AddCentreAsync("Waitlist after school", "AB");
        await setup.AddRoomAsync(afterSchool, "Homework club", AgeGroup.OutOfSchoolCare, 30);

        var outbox = new DevelopmentOutbox();
        var nobody = new ClaimsPrincipal(new ClaimsIdentity());
        var form = new InquiryService(
            new SignedInDatabase(fixture, nobody), await fixture.DatabaseOptionsAsync(), new CurrentUser { User = nobody },
            TimeProvider.System, outbox, new InquiryLimiter(), NullLogger<InquiryService>.Instance);
        var start = DateOnly.FromDateTime(DateTime.UtcNow).AddMonths(3);
        // The same two children ask at each centre: one of 20 months, one of 5 years, on the day they'd start.
        foreach (var centre in new[] { toronto, calgary, afterSchool })
        {
            foreach (var (child, months) in new[] { ("Ava", 20), ("Ben", 60) })
            {
                var sent = await form.SubmitAsync(centre, new InquiryInput(
                    child, "Test", start.AddMonths(-months), start, CareDays.Weekdays, $"{child}'s parent", $"{child}-{centre:N}@family.example".ToLowerInvariant(), null, null, Consent: true),
                    $"198.51.100.{Random.Shared.Next(1, 255)}", "https://alaga.example/");
                Assert.True(sent.Sent, string.Join(" ", sent.Problems));
            }
        }

        var waitlists = new WaitlistService(new SignedInDatabase(fixture, owner), await fixture.DatabaseOptionsAsync(), new CurrentUser { User = owner }, TimeProvider.System);
        async Task<IEnumerable<string>> GroupsAsync(Guid centre) =>
            (await waitlists.LoadAsync(centre)).Groups.Select(g => $"{g.Title}: {string.Join(", ", g.Entries.Select(e => e.ChildName))}");

        Assert.Equal(["Toddler: Ava Test", "Preschool: Ben Test"], await GroupsAsync(toronto));
        // No rooms yet: the centre counts as a daycare.
        Assert.Equal(["19 months to under 3 years: Ava Test", "4 years and older: Ben Test"], await GroupsAsync(calgary));
        Assert.Equal(["Out-of-school care: Ben Test", "No age group: Ava Test"], await GroupsAsync(afterSchool));

        // The family's own link says the same.
        var link = Assert.Single(outbox.Newest(), m => m.To == $"ben-{calgary:N}@family.example").Link!;
        var position = await waitlists.PositionAsync(link[(link.LastIndexOf('/') + 1)..]);
        Assert.Equal(("4 years and older", 1, 1), (position!.GroupTitle, position.Position, position.Waiting));
    }

    // ---- Task 6: the kind of care ----

    private async Task<InquiryService> FormAsync(DevelopmentOutbox outbox)
    {
        var nobody = new ClaimsPrincipal(new ClaimsIdentity());
        return new InquiryService(
            new SignedInDatabase(fixture, nobody), await fixture.DatabaseOptionsAsync(), new CurrentUser { User = nobody },
            TimeProvider.System, outbox, new InquiryLimiter(), NullLogger<InquiryService>.Instance);
    }

    private async Task<WaitlistService> WaitlistsAsync(ClaimsPrincipal user) =>
        new(new SignedInDatabase(fixture, user), await fixture.DatabaseOptionsAsync(), new CurrentUser { User = user }, TimeProvider.System);

    private static readonly DateOnly Start = DateOnly.FromDateTime(DateTime.UtcNow).AddMonths(3);

    private static Task<InquiryResult> AskAsync(InquiryService form, Guid centre, string child, int months, CareProgram? program) =>
        form.SubmitAsync(centre, new InquiryInput(
            child, "Test", Start.AddMonths(-months), Start, CareDays.Weekdays, $"{child}'s parent", $"{child}-{centre:N}@family.example".ToLowerInvariant(), null, null,
            Consent: true, Program: program), $"198.51.100.{Random.Shared.Next(1, 255)}", "https://alaga.example/");

    private static async Task<IEnumerable<string>> GroupsAsync(WaitlistService waitlists, Guid centre) =>
        (await waitlists.LoadAsync(centre)).Groups.Select(g => $"{g.Title}: {string.Join(", ", g.Entries.Select(e => $"{e.ChildName} ({e.Program})"))}");

    [Fact]
    public async Task AFamilyChoosesTheKindOfCare_AndTheChildWaitsInItsAgeGroup_UntilTheCentreChangesIt()
    {
        var organisation = await SavedOrganisationAsync("Three programs");
        var owner = Owner(organisation);
        var setup = Setup(owner);
        var calgary = await setup.AddCentreAsync("Programs Calgary", "AB");
        await setup.AddRoomAsync(calgary, "Bears", AgeGroup.DayCare4YearsAndOlder, 20);
        await setup.AddRoomAsync(calgary, "Homework club", AgeGroup.OutOfSchoolCare, 30);
        await setup.AddRoomAsync(calgary, "Robins", AgeGroup.PreschoolCare3YearsAndOlder, 12);
        var outbox = new DevelopmentOutbox();
        var form = await FormAsync(outbox);

        Assert.Equal([CareProgram.DayCare, CareProgram.OutOfSchoolCare, CareProgram.PreschoolCare], (await form.CentreAsync(calgary))!.Programs);
        Assert.Equal(["Choose the kind of care you'd like."], (await AskAsync(form, calgary, "Ava", 60, null)).Problems);
        // Three children of the same age, each wanting something else.
        Assert.True((await AskAsync(form, calgary, "Ava", 60, CareProgram.DayCare)).Sent);
        Assert.True((await AskAsync(form, calgary, "Ben", 60, CareProgram.OutOfSchoolCare)).Sent);
        Assert.True((await AskAsync(form, calgary, "Cal", 60, CareProgram.PreschoolCare)).Sent);

        var waitlists = await WaitlistsAsync(owner);
        Assert.Equal(
            ["Daycare: 4 years and older: Ava Test (DayCare)", "Out-of-school care: Ben Test (OutOfSchoolCare)", "Preschool care, 3 years and older: Cal Test (PreschoolCare)"],
            await GroupsAsync(waitlists, calgary));

        // Cal's family wants full days after all: the centre changes it, and Cal waits behind Ava.
        var cal = (await waitlists.LoadAsync(calgary)).Groups.SelectMany(g => g.Entries).Single(e => e.ChildName == "Cal Test").Id;
        Assert.Null(await waitlists.SetProgramAsync(cal, CareProgram.DayCare));
        Assert.Equal(
            ["Daycare: 4 years and older: Ava Test (DayCare), Cal Test (DayCare)", "Out-of-school care: Ben Test (OutOfSchoolCare)"],
            await GroupsAsync(waitlists, calgary));

        // The family's own link follows.
        var link = Assert.Single(outbox.Newest(), m => m.To == $"cal-{calgary:N}@family.example").Link!;
        var position = await waitlists.PositionAsync(link[(link.LastIndexOf('/') + 1)..]);
        Assert.Equal((CareProgram.DayCare, "4 years and older", 2, 2), (position!.Program, position.GroupTitle, position.Position, position.Waiting));

        // The log has who asked for what, and who changed it.
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(organisation.Id));
        var entries = await db.AuditLog.AsNoTracking().Where(e => e.EntityType == "Inquiry" && e.EntityId == cal.ToString()).OrderBy(e => e.Id).ToListAsync();
        Assert.Equal(["Inquiry form", "Olive Owner"], entries.Select(e => e.ActorName));
        Assert.Contains("\"Program\":{\"new\":\"PreschoolCare\"}", entries[0].Changes, StringComparison.Ordinal);
        Assert.Contains("\"Program\":{\"old\":\"PreschoolCare\",\"new\":\"DayCare\"}", entries[1].Changes, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OnlyTheCentresOwnKindsOfCare_CanBeSet_AndOnlyByItsManagers()
    {
        var organisation = await SavedOrganisationAsync("Two programs");
        var owner = Owner(organisation);
        var setup = Setup(owner);
        var calgary = await setup.AddCentreAsync("Two programs Calgary", "AB");
        await setup.AddRoomAsync(calgary, "Bears", AgeGroup.DayCare4YearsAndOlder, 20);
        await setup.AddRoomAsync(calgary, "Homework club", AgeGroup.OutOfSchoolCare, 30);
        var form = await FormAsync(new DevelopmentOutbox());
        Assert.True((await AskAsync(form, calgary, "Ava", 60, CareProgram.DayCare)).Sent);
        var waitlists = await WaitlistsAsync(owner);
        var ava = Assert.Single(Assert.Single((await waitlists.LoadAsync(calgary)).Groups).Entries).Id;

        Assert.Equal("Choose a kind of care from the list.", await waitlists.SetProgramAsync(ava, CareProgram.PreschoolCare));

        // An educator of the centre, and another organisation's owner, change nothing.
        var educator = SignedInDatabase.Person(organisation.Id, Role.Educator, calgary, "Eli Educator");
        Assert.Equal(WaitlistService.NotAllowed, await (await WaitlistsAsync(educator)).SetProgramAsync(ava, CareProgram.OutOfSchoolCare));
        var stranger = Owner(await SavedOrganisationAsync("Strangers to programs"));
        Assert.Equal(WaitlistService.NotFound, await (await WaitlistsAsync(stranger)).SetProgramAsync(ava, CareProgram.OutOfSchoolCare));
        Assert.Equal(["Daycare: 4 years and older: Ava Test (DayCare)"], await GroupsAsync(waitlists, calgary));

        // The database knows only the three.
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(organisation.Id));
        await Assert.ThrowsAnyAsync<System.Data.Common.DbException>(() =>
            db.Database.ExecuteSqlAsync($"UPDATE [Inquiries] SET [Program] = 'Camp' WHERE [Id] = {ava}"));
    }

    [Fact]
    public async Task ACentreWithOneKindOfCare_KeepsItWithoutAsking_AndOntarioHasNone()
    {
        var organisation = await SavedOrganisationAsync("One program");
        var owner = Owner(organisation);
        var setup = Setup(owner);
        var calgary = await setup.AddCentreAsync("One program Calgary", "AB");
        await setup.AddRoomAsync(calgary, "Bears", AgeGroup.DayCare4YearsAndOlder, 20);
        var toronto = await setup.AddCentreAsync("One program Toronto", "ON");
        var form = await FormAsync(new DevelopmentOutbox());

        Assert.Empty((await form.CentreAsync(calgary))!.Programs);
        Assert.Empty((await form.CentreAsync(toronto))!.Programs);
        Assert.True((await AskAsync(form, calgary, "Ava", 60, null)).Sent);
        // Sent by hand to a form that doesn't ask: Ontario's rules have no programs, so nothing is kept.
        Assert.True((await AskAsync(form, toronto, "Ben", 60, CareProgram.OutOfSchoolCare)).Sent);

        var waitlists = await WaitlistsAsync(owner);
        Assert.Equal(["4 years and older: Ava Test (DayCare)"], await GroupsAsync(waitlists, calgary));
        Assert.Equal(["Preschool: Ben Test ()"], await GroupsAsync(waitlists, toronto));
        Assert.Empty((await waitlists.LoadAsync(toronto)).Programs);

        // The centre opens a room for school-aged children: Ava still waits for daycare.
        await setup.AddRoomAsync(calgary, "Homework club", AgeGroup.OutOfSchoolCare, 30);
        Assert.Equal(["Daycare: 4 years and older: Ava Test (DayCare)"], await GroupsAsync(waitlists, calgary));
    }
}
