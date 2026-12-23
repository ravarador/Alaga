using System.Security.Claims;
using System.Text;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Ratios;
using Alaga.Web.Auditing;
using Alaga.Web.Identity;
using Alaga.Web.Inspection;
using Alaga.Web.Staff;
using Microsoft.EntityFrameworkCore;
using UglyToad.PdfPig;

namespace Alaga.Tests;

/// <summary>
/// Gaps in the plan, task 1: staff training on policies against SQL Server. The director records a
/// training, a change of a policy and a policy of the centre's own; who still has what to do follows, also
/// from a training at another centre of the organisation. A training can be taken back once, and nothing
/// recorded can be changed or deleted. From January 1, 2027, Inspection lists who isn't trained in an
/// Ontario centre, and never in an Alberta one. Nobody but the centre's managers sees or records any of it.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class StaffTrainingDatabaseTests(AspireAppFixture fixture)
{
    private sealed record Place(Organisation Organisation, Centre Centre, Centre West, StaffMember Grace, StaffMember Liam, StaffMember Sam, StaffMember Amara);

    /// <summary>December 23, 2026, 10:00 in Toronto.</summary>
    private static readonly DateTimeOffset Now = new(2026, 12, 23, 15, 0, 0, TimeSpan.Zero);

    private static readonly DateOnly Today = new(2026, 12, 23);

    private static readonly IReadOnlyList<string> Every = TrainingRules.ListedIn(Provinces.Ontario).Select(p => p.Key).ToList();

    /// <summary>A second later each time it is read, as what a centre said last about a policy is what stands.</summary>
    private sealed class SteppingTime(DateTimeOffset start) : TimeProvider
    {
        private int reads;

        public override DateTimeOffset GetUtcNow() => start.AddSeconds(Interlocked.Increment(ref reads));
    }

    /// <summary>A centre with a supervisor, an educator and a student on placement, and another one with an educator.</summary>
    private async Task<Place> SavedPlaceAsync(string name, string province = Provinces.Ontario)
    {
        var now = DateTimeOffset.UtcNow;
        var organisation = new Organisation { Id = Guid.NewGuid(), Name = name, CreatedAtUtc = now };
        Centre Centre(string which) => new() { Id = Guid.NewGuid(), OrganisationId = organisation.Id, Name = $"{name} {which}", Province = province, CreatedAtUtc = now };
        var (centre, west) = (Centre("main"), Centre("west"));
        StaffMember Member(Centre at, string fullName, StaffKind kind) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = at.Id, FullName = fullName, Kind = kind,
            StartDate = new DateOnly(2024, 1, 8), CreatedAtUtc = now,
        };
        var place = new Place(organisation, centre, west, Member(centre, "Grace Mensah", StaffKind.Supervisor), Member(centre, "Liam Fraser", StaffKind.Employee),
            Member(centre, "Sam Rivera", StaffKind.StudentOrVolunteer), Member(west, "Amara Osei", StaffKind.Employee));
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        db.AddRange(organisation, centre, west, place.Grace, place.Liam, place.Sam, place.Amara);
        await db.SaveChangesAsync();
        return place;
    }

    private TrainingService Training(ClaimsPrincipal user, DateTimeOffset? now = null) =>
        new(new SignedInDatabase(fixture, user), new CurrentUser { User = user }, new SteppingTime(now ?? Now));

    private static ClaimsPrincipal Director(Place place, Guid? centreId = null) =>
        SignedInDatabase.Person(place.Organisation.Id, Role.Director, centreId ?? place.Centre.Id, "Dana Director");

    private static async Task<string> StandingAsync(TrainingService training, Place place, StaffMember member) =>
        TrainingRules.Text((await training.ForCentreAsync(place.Centre.Id))!.People.Single(p => p.StaffId == member.Id));

    [Fact]
    public async Task ATraining_CountsForEveryoneInIt_UntilItIsTakenBack()
    {
        var place = await SavedPlaceAsync("Training recorded");
        var director = Training(Director(place));
        var empty = (await director.ForCentreAsync(place.Centre.Id))!;
        Assert.Equal((Today, 17, 0), (empty.Today, empty.Policies.Count, empty.Trainings.Count));
        Assert.Equal(["Grace Mensah", "Liam Fraser", "Sam Rivera"], empty.People.Select(p => p.FullName));
        Assert.Equal("2 of 2 staff members have training to do.", TrainingRules.Text(empty.People));

        Assert.Equal(["Tick who was trained."], await director.RecordAsync(place.Centre.Id, new TrainingInput(Today, null, [], ["sleep"])));
        Assert.Empty(await director.RecordAsync(place.Centre.Id, new TrainingInput(new(2026, 11, 3), " Staff meeting ", [place.Grace.Id, place.Liam.Id], Every)));
        Assert.Empty(await director.RecordAsync(place.Centre.Id, new TrainingInput(new(2026, 12, 1), null, [place.Sam.Id, place.Liam.Id], ["fire", "sleep"])));

        var recorded = (await director.ForCentreAsync(place.Centre.Id))!;
        Assert.Equal("Everyone is trained on every policy.", TrainingRules.Text(recorded.People));
        Assert.Equal(["December 1, 2026", "November 3, 2026"], recorded.Trainings.Select(t => TrainingRules.Day(t.HeldOn)));
        // In the order of the list, whatever order they were ticked in.
        Assert.Equal(["Sleep supervision", "Fire safety and evacuation"], recorded.Trainings[0].Policies);
        Assert.Equal(["Liam Fraser", "Sam Rivera"], recorded.Trainings[0].People);
        Assert.Equal(("Staff meeting", "Dana Director"), (recorded.Trainings[1].How, recorded.Trainings[1].RecordedByName));
        var liam = recorded.People.Single(p => p.StaffId == place.Liam.Id);
        Assert.Equal((new DateOnly(2026, 12, 1), new DateOnly(2026, 11, 3)),
            (liam.States.Single(s => s.Policy.Key == "sleep").TrainedOn!.Value, liam.States.Single(s => s.Policy.Key == "medication").TrainedOn!.Value));
        Assert.Equal((2, 2), recorded.TrainedOn(recorded.Policies.Single(p => p.Key == "sleep")));

        // The meeting was recorded by mistake.
        Assert.Null(await director.TakeBackAsync(recorded.Trainings[1].Id));
        Assert.Null(await director.TakeBackAsync(recorded.Trainings[1].Id));
        var after = (await director.ForCentreAsync(place.Centre.Id))!;
        Assert.Equal("Dana Director", after.Trainings[1].TakenBackByName);
        Assert.InRange(after.Trainings[1].TakenBackAtUtc!.Value, Now, Now.AddMinutes(1));
        Assert.Equal("15 of 17 policies to do", TrainingRules.Text(after.People.Single(p => p.StaffId == place.Liam.Id)));
        Assert.Equal("17 of 17 policies to do", TrainingRules.Text(after.People.Single(p => p.StaffId == place.Grace.Id)));

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        var id = recorded.Trainings[1].Id.ToString();
        var audit = await db.AuditLog.Where(e => e.EntityType == "StaffTraining" && e.EntityId == id).OrderBy(e => e.Id).ToListAsync();
        Assert.Equal([AuditAction.Added, AuditAction.Modified], audit.Select(e => e.Action));
        var added = AuditWords.Describe("StaffTraining", AuditAction.Added, audit[0].Changes, "November 3, 2026|Sleep supervision, Fire safety and evacuation");
        Assert.Equal("Training on policies recorded: November 3, 2026", added.Summary);
        Assert.Equal(["How: Staff meeting", "About: Sleep supervision, Fire safety and evacuation"], added.Details);
        Assert.Equal("Training on policies removed: November 3, 2026", AuditWords.Describe("StaffTraining", AuditAction.Modified, audit[1].Changes, "November 3, 2026|Sleep supervision").Summary);

        // Shown in the director's audit log by who, when and what.
        var log = new AuditLogReader(new SignedInDatabase(fixture, Director(place)), new CurrentUser { User = Director(place) });
        var lines = (await log.PageAsync(null)).Lines.Select(l => l.Summary).ToList();
        Assert.Contains("Training on policies recorded: December 1, 2026", lines);
        Assert.Contains("Training on policies removed: November 3, 2026", lines);
        Assert.Contains("Trained on policies: Sam Rivera", lines);
    }

    [Fact]
    public async Task AChangedPolicy_AsksForTrainingAgain_AndACentreKeepsPoliciesOfItsOwn()
    {
        var place = await SavedPlaceAsync("Training policies");
        var director = Training(Director(place));
        Assert.Empty(await director.RecordAsync(place.Centre.Id, new TrainingInput(new(2026, 11, 3), null, [place.Grace.Id, place.Liam.Id], Every)));

        // The sleep policy changed on December 10 in a way staff have to know; Liam is told, Grace isn't yet.
        Assert.Empty(await director.SayAsync(place.Centre.Id, new PolicyInput("sleep", null, true, new(2026, 12, 10), true, 12, " Checks every 10 minutes ")));
        Assert.Empty(await director.RecordAsync(place.Centre.Id, new TrainingInput(new(2026, 12, 10), null, [place.Liam.Id], ["sleep"])));
        var changed = (await director.ForCentreAsync(place.Centre.Id))!;
        var sleep = changed.Policies.Single(p => p.Key == "sleep");
        Assert.Equal((new DateOnly(2026, 12, 10), 12, "Checks every 10 minutes", true), (sleep.ChangedOn!.Value, sleep.RepeatMonths!.Value, sleep.Note, sleep.ChangeNeedsTraining));
        Assert.Equal((1, 2), changed.TrainedOn(sleep));
        Assert.Equal("Sleep supervision: trained November 3, 2026, before the change of December 10, 2026",
            changed.People.Single(p => p.StaffId == place.Grace.Id).ToDo.Select(s => $"{s.Policy.Name}: {TrainingRules.Text(s)}").Single());
        Assert.Equal("trained on every policy", await StandingAsync(director, place, place.Liam));

        // The same change, on second thought nothing staff need training on.
        Assert.Empty(await director.SayAsync(place.Centre.Id, new PolicyInput("sleep", null, true, new(2026, 12, 10), false, 12, null)));
        Assert.Equal("trained on every policy", await StandingAsync(director, place, place.Grace));

        // A policy the centre doesn't have isn't asked of anybody, and one of its own is.
        Assert.Equal(["Say why the centre has no such policy."], await director.SayAsync(place.Centre.Id, new PolicyInput("waiting-list", null, false, null, false, null, null)));
        Assert.Empty(await director.SayAsync(place.Centre.Id, new PolicyInput("waiting-list", null, false, null, false, null, "We keep no waiting list")));
        Assert.Empty(await director.SayAsync(place.Centre.Id, new PolicyInput(null, " Snow days ", true, null, false, null, null)));
        Assert.Equal(["Snow days is already on the list."], await director.SayAsync(place.Centre.Id, new PolicyInput(null, "Snow days", true, null, false, null, null)));
        var own = (await director.ForCentreAsync(place.Centre.Id))!;
        var snow = own.Policies.Single(p => p.Listed is null);
        Assert.Equal("Snow days", snow.Name);
        Assert.Equal("1 of 17 policies to do", TrainingRules.Text(own.People.Single(p => p.StaffId == place.Grace.Id)));
        Assert.Equal(["The staff or the policies have changed since you opened the page. Open it again."],
            await director.RecordAsync(place.Centre.Id, new TrainingInput(Today, null, [place.Grace.Id], ["waiting-list"])));
        Assert.Empty(await director.RecordAsync(place.Centre.Id, new TrainingInput(Today, null, [place.Grace.Id, place.Liam.Id], [snow.Key])));
        Assert.Equal("trained on every policy", await StandingAsync(director, place, place.Grace));

        // Taken off the list, it keeps its name where it was trained.
        Assert.Empty(await director.SayAsync(place.Centre.Id, new PolicyInput(snow.Key, null, false, null, false, null, null)));
        var removed = (await director.ForCentreAsync(place.Centre.Id))!;
        Assert.DoesNotContain(removed.Policies, p => p.Key == snow.Key);
        Assert.Equal(["Snow days"], removed.Trainings[0].Policies);
        Assert.Equal(["That policy is no longer on the list. Open the page again."],
            await director.SayAsync(place.Centre.Id, new PolicyInput(snow.Key, null, true, null, false, null, null)));

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        var said = await db.AuditLog.Where(e => e.EntityType == "CentrePolicy").OrderBy(e => e.Id).ToListAsync();
        Assert.Equal(5, said.Count);
        var first = AuditWords.Describe("CentrePolicy", AuditAction.Added, said[0].Changes, null);
        Assert.Equal("Policy, for staff training: Sleep supervision", first.Summary);
        Assert.Equal(["Last changed December 10, 2026: Checks every 10 minutes", "Training counts from December 10, 2026", "Training again: every year"], first.Details);
        Assert.Equal(["Not kept at this centre: We keep no waiting list"], AuditWords.Describe("CentrePolicy", AuditAction.Added, said[2].Changes, null).Details);
        var last = AuditWords.Describe("CentrePolicy", AuditAction.Added, said[4].Changes, null);
        Assert.Equal(("Policy, for staff training: Snow days", "No longer on the list"), (last.Summary, last.Details.Single()));
    }

    [Fact]
    public async Task WhatSomebodyLearnedAtAnotherCentre_Counts_AndThoseWhoLeftAreNoLongerAsked()
    {
        var place = await SavedPlaceAsync("Training elsewhere");
        var owner = Training(SignedInDatabase.Person(place.Organisation.Id, Role.Owner, null, "Olive Owner"));
        Assert.Equal([place.Centre.Id, place.West.Id], (await owner.CentresAsync()).Select(c => c.Id));
        Assert.Empty(await owner.RecordAsync(place.West.Id, new TrainingInput(new(2026, 11, 3), "Orientation", [place.Amara.Id], ["fire", "sleep"])));

        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.System))
        {
            // Amara moves to the main centre, Liam leaves today, and Grace's replacement starts in January.
            await db.Staff.Where(s => s.Id == place.Amara.Id).ExecuteUpdateAsync(s => s.SetProperty(m => m.CentreId, place.Centre.Id));
            await db.Staff.Where(s => s.Id == place.Liam.Id).ExecuteUpdateAsync(s => s.SetProperty(m => m.EndDate, Today.AddDays(-1)));
            await db.Staff.Where(s => s.Id == place.Grace.Id).ExecuteUpdateAsync(s => s.SetProperty(m => m.StartDate, new DateOnly(2027, 1, 4)));
        }
        var main = (await owner.ForCentreAsync(place.Centre.Id))!;
        Assert.Equal(["Amara Osei", "Grace Mensah", "Sam Rivera"], main.People.Select(p => p.FullName));
        Assert.Equal("15 of 17 policies to do", TrainingRules.Text(main.People[0]));
        Assert.Equal("starts January 4, 2027; trained on 0 of 17 policies", TrainingRules.Text(main.People[1]));
        Assert.Equal("1 of 1 staff members has training to do.", TrainingRules.Text(main.People));
        Assert.Empty(main.Trainings);
        // The training stays with the centre that held it, under the name of somebody who has moved on.
        Assert.Equal(["Amara Osei"], (await owner.ForCentreAsync(place.West.Id))!.Trainings.Single().People);
        Assert.Equal(place.Centre.Id, (await owner.ForStaffAsync(place.Amara.Id))!.CentreId);
    }

    [Fact]
    public async Task FromJanuary1_2027_InspectionListsWhoIsntTrained_InOntarioOnly()
    {
        var place = await SavedPlaceAsync("Training inspected");
        var director = Director(place);
        Assert.Empty(await Training(director).RecordAsync(place.Centre.Id, new TrainingInput(new(2026, 11, 3), null, [place.Grace.Id], Every)));
        Assert.Empty(await Training(director).RecordAsync(place.Centre.Id, new TrainingInput(new(2026, 11, 3), null, [place.Liam.Id], [.. Every.Except(["fire", "sleep"])])));

        async Task<InspectionDashboard> OnAsync(ClaimsPrincipal who, Place where, DateTimeOffset now, DateOnly day) =>
            (await new InspectionService(new SignedInDatabase(fixture, who), new CurrentUser { User = who }, new SteppingTime(now)).DashboardAsync(where.Centre.Id, day, day))!;
        // 11:30 PM on New Year's Eve in Toronto, and half an hour later.
        var before = await OnAsync(director, place, new(2027, 1, 1, 4, 30, 0, TimeSpan.Zero), new(2026, 12, 31));
        Assert.Null(before.Training);
        var after = await OnAsync(director, place, new(2027, 1, 1, 5, 0, 0, TimeSpan.Zero), new(2027, 1, 1));
        var gap = after.Training!.Single();
        Assert.Equal((place.Liam.Id, "2 policies to do: Sleep supervision, Fire safety and evacuation."), (gap.StaffId, InspectionRules.TrainingGapText(gap)));

        // One line for the person, whatever is missing.
        Assert.Empty(await Training(director).RecordAsync(place.Centre.Id, new TrainingInput(Today, null, [place.Liam.Id], ["fire", "sleep"])));
        var trained = await OnAsync(director, place, new(2027, 1, 1, 5, 0, 0, TimeSpan.Zero), new(2027, 1, 1));
        Assert.Empty(trained.Training!);
        Assert.Equal(after.Count - 1, trained.Count);

        // The home page and the Staff page: what is to do, and whether the province asks for it.
        var summary = (await Training(director).SummariesAsync()).Single();
        Assert.Equal((place.Centre.Id, "Everyone is trained on every policy.", false, false), (summary.CentreId, summary.Text, summary.HasToDo, summary.IsRequired));
        Assert.True((await Training(director, new(2027, 1, 2, 15, 0, 0, TimeSpan.Zero)).SummariesAsync()).Single().IsRequired);

        var alberta = await SavedPlaceAsync("Training Alberta", Provinces.Alberta);
        Assert.Null((await OnAsync(Director(alberta), alberta, new(2027, 1, 2, 15, 0, 0, TimeSpan.Zero), new(2027, 1, 2))).Training);
        var albertaSummary = (await Training(Director(alberta), new(2027, 1, 2, 15, 0, 0, TimeSpan.Zero)).SummariesAsync()).Single();
        Assert.Equal(("2 of 2 staff members have training to do.", true, false), (albertaSummary.Text, albertaSummary.HasToDo, albertaSummary.IsRequired));
        Assert.Equal(4, (await Training(Director(alberta)).ForCentreAsync(alberta.Centre.Id))!.Policies.Count);
    }

    [Fact]
    public async Task NothingRecorded_CanBeChangedOrDeleted()
    {
        var place = await SavedPlaceAsync("Training kept");
        var director = Training(Director(place));
        Assert.Empty(await director.RecordAsync(place.Centre.Id, new TrainingInput(Today, null, [place.Grace.Id], ["sleep"])));
        Assert.Empty(await director.SayAsync(place.Centre.Id, new PolicyInput("sleep", null, true, Today, true, null, null)));

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        async Task RefusedAsync(string sql, string why) =>
            Assert.Contains(why, (await Assert.ThrowsAnyAsync<Exception>(() => db.Database.ExecuteSqlRawAsync(sql, place.Centre.Id))).Message);
        await RefusedAsync("UPDATE [StaffTrainings] SET [HeldOn] = '2026-01-01' WHERE [CentreId] = {0}", "can't be changed");
        await RefusedAsync("DELETE FROM [StaffTrainingPeople] WHERE [CentreId] = {0}", "can't be changed or deleted");
        await RefusedAsync("UPDATE [StaffTrainingPeople] SET [StaffMemberId] = [StaffMemberId] WHERE [CentreId] = {0}", "can't be changed or deleted");
        await RefusedAsync("UPDATE [CentrePolicies] SET [RepeatMonths] = 12 WHERE [CentreId] = {0}", "can't be changed or deleted");
        await RefusedAsync("DELETE FROM [CentrePolicies] WHERE [CentreId] = {0}", "can't be changed or deleted");

        // Taken back once, with a name, and then never again.
        await RefusedAsync("UPDATE [StaffTrainings] SET [TakenBackAtUtc] = SYSUTCDATETIME() WHERE [CentreId] = {0}", "CK_StaffTrainings_TakenBack");
        Assert.Equal(1, await db.Database.ExecuteSqlRawAsync("UPDATE [StaffTrainings] SET [TakenBackAtUtc] = SYSUTCDATETIME(), [TakenBackByName] = N'Dana' WHERE [CentreId] = {0}", place.Centre.Id));
        await RefusedAsync("UPDATE [StaffTrainings] SET [TakenBackAtUtc] = NULL, [TakenBackByName] = NULL WHERE [CentreId] = {0}", "taken back once");
        Assert.Equal((1, 1, 1), (await db.StaffTrainings.CountAsync(), await db.StaffTrainingPeople.CountAsync(), await db.CentrePolicies.CountAsync()));
    }

    [Fact]
    public async Task AnEducator_AnotherCentresDirector_AndAnotherOrganisation_CanNeitherSeeNorRecord()
    {
        var place = await SavedPlaceAsync("Training guarded");
        var other = await SavedPlaceAsync("Training outsiders");
        Assert.Empty(await Training(Director(place)).RecordAsync(place.Centre.Id, new TrainingInput(Today, null, [place.Grace.Id], ["sleep"])));
        Assert.Empty(await Training(Director(place)).SayAsync(place.Centre.Id, new PolicyInput("sleep", null, true, Today, true, null, null)));
        var trainingId = (await Training(Director(place)).ForCentreAsync(place.Centre.Id))!.Trainings.Single().Id;

        foreach (var outsider in new[]
        {
            SignedInDatabase.Person(place.Organisation.Id, Role.Educator, place.Centre.Id), Director(place, place.West.Id),
            SignedInDatabase.Person(other.Organisation.Id, Role.Owner, null),
        })
        {
            var training = Training(outsider);
            Assert.DoesNotContain(await training.CentresAsync(), c => c.Id == place.Centre.Id);
            Assert.DoesNotContain(await training.SummariesAsync(), c => c.CentreId == place.Centre.Id);
            Assert.Null(await training.ForCentreAsync(place.Centre.Id));
            Assert.Null(await training.ForStaffAsync(place.Grace.Id));
            Assert.Null(await training.PdfAsync(place.Centre.Id));
            Assert.Equal([TrainingService.CentreNotFound], await training.RecordAsync(place.Centre.Id, new TrainingInput(Today, null, [place.Grace.Id], ["fire"])));
            Assert.Equal([TrainingService.CentreNotFound], await training.SayAsync(place.Centre.Id, new PolicyInput("fire", null, true, Today, true, null, null)));
            Assert.Equal("That training wasn't found.", await training.TakeBackAsync(trainingId));
        }
        // Somebody of another centre isn't in this one's training.
        Assert.Equal(["The staff or the policies have changed since you opened the page. Open it again."],
            await Training(Director(place)).RecordAsync(place.Centre.Id, new TrainingInput(Today, null, [place.Amara.Id], ["fire"])));
        Assert.Single((await Training(Director(place)).ForCentreAsync(place.Centre.Id))!.Trainings);

        // The database itself hides the rows from another organisation, and refuses its own.
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(other.Organisation.Id));
        foreach (var table in new[] { "StaffTrainings", "StaffTrainingPeople", "CentrePolicies" })
        {
            Assert.Equal([0], await db.Database.SqlQueryRaw<int>($"SELECT COUNT(*) AS [Value] FROM [{table}] WHERE [CentreId] = {{0}}", place.Centre.Id).ToListAsync());
        }
        db.CentrePolicies.Add(new CentrePolicy
        {
            Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, CentreId = place.Centre.Id, PolicyKey = "fire", IsUsed = true, RecordedAtUtc = Now, RecordedByName = "Outsider",
        });
        await Assert.ThrowsAsync<TenantViolationException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task TheRecord_IsAPdfWithEveryonesTraining()
    {
        var place = await SavedPlaceAsync("Training PDF");
        var director = Training(Director(place));
        Assert.Empty(await director.RecordAsync(place.Centre.Id, new TrainingInput(new(2026, 11, 3), "Staff meeting", [place.Grace.Id], ["sleep"])));
        var file = (await director.PdfAsync(place.Centre.Id))!;
        Assert.Equal("staff-training-2026-12-23.pdf", file.FileName);
        Assert.Equal("%PDF-", Encoding.ASCII.GetString(file.Content, 0, 5));
        using var document = PdfDocument.Open(file.Content);
        var text = string.Join(" ", document.GetPages().SelectMany(p => p.GetWords()).Select(w => w.Text));
        Assert.Contains("Staff training on policies and procedures", text);
        Assert.Contains("Grace Mensah, supervisor: 16 of 17 policies to do", text);
        Assert.Contains("November 3, 2026: Staff meeting", text);
    }
}
