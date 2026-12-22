using System.Security.Claims;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Web.Auditing;
using Alaga.Web.Identity;
using Alaga.Web.Safety;
using Alaga.Web.Schedule;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Step = Alaga.Data.Entities.ReportableIncidentStepKind;

namespace Alaga.Tests;

/// <summary>
/// Alberta plan, task 9, against SQL Server: a Calgary director starts an incident to report, sees
/// that the report waits, and records each step the province asks for once; a step that doesn't apply
/// can be said not to, and still be done later. From March 1, 2027 the steps go on to the posted safety
/// plan and every family. Educators, another centre's director, another organisation and Ontario's
/// centres have none of it, and the database keeps everything as it was recorded.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class ReportableIncidentDatabaseTests(AspireAppFixture fixture)
{
    private static readonly TimeZoneInfo Calgary = TimeZoneInfo.FindSystemTimeZoneById("America/Edmonton");

    // Wednesday, December 9, 2026, and a Tuesday after the new rules start.
    private static readonly DateOnly Day = new(2026, 12, 9);

    private static readonly DateOnly NewDay = new(2027, 3, 2);

    private sealed record Place(Organisation Organisation, Centre Centre, Centre West, Centre Toronto);

    private async Task<Place> SavedPlaceAsync(string name)
    {
        var now = DateTimeOffset.UtcNow;
        var organisation = new Organisation { Id = Guid.NewGuid(), Name = name, CreatedAtUtc = now };
        Centre At(string part, string province, string zone) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, Name = $"{name} {part}", Province = province, TimeZoneId = zone, CreatedAtUtc = now,
        };
        var place = new Place(organisation, At("main", Provinces.Alberta, Calgary.Id), At("west", Provinces.Alberta, Calgary.Id), At("Toronto", Provinces.Ontario, "America/Toronto"));
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        db.AddRange(organisation, place.Centre, place.West, place.Toronto);
        await db.SaveChangesAsync();
        return place;
    }

    private ReportableIncidentService Incidents(ClaimsPrincipal user, TimeProvider time) =>
        new(new SignedInDatabase(fixture, user), new CurrentUser { User = user }, time);

    private static ClaimsPrincipal Director(Place place) => SignedInDatabase.Person(place.Organisation.Id, Role.Director, place.Centre.Id, "Dana Director");

    /// <summary>A clock the test sets.</summary>
    private sealed class SettableTime(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;

        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static SettableTime At(DateOnly day, int hour, int minute = 0) => new(TimesheetRules.UtcOf(day, new TimeOnly(hour, minute), Calgary));

    private static StartIncidentInput Broke(ReportableIncidentKind kind, DateOnly day) => new(
        kind, PoliceInvolved: false, DisruptedCare: false, day, new TimeOnly(10, 15), day, new TimeOnly(10, 20),
        "Leo fell from the climber and broke his arm.", "Called 911 and his mother.");

    private static IncidentStepInput Did(Step kind, DateOnly day, int hour, string? reference = null, string? note = null) => new(kind, day, new TimeOnly(hour, 0), reference, note);

    [Fact]
    public async Task TheDirector_StartsOne_SeesThatTheReportWaits_AndRecordsEachStepOnce()
    {
        var place = await SavedPlaceAsync("Incident steps");
        var clock = At(Day, 14, 30);
        var director = Incidents(Director(place), clock);
        var list = (await director.ListAsync(place.Centre.Id))!;
        Assert.Empty(list.Incidents);
        Assert.Equal((Day, new TimeOnly(14, 30)), (list.Today, list.Now));

        Assert.Equal(["Say what happened."], (await director.StartAsync(place.Centre.Id, Broke(ReportableIncidentKind.Injury, Day) with { WhatHappened = "" })).Problems);
        // Whether it disrupted care isn't kept for a kind that is critical by itself.
        var (id, problems) = await director.StartAsync(place.Centre.Id,
            Broke(ReportableIncidentKind.Injury, Day) with { WhatHappened = "  Leo fell from the climber and broke his arm. ", DisruptedCare = true });
        Assert.Empty(problems);

        var detail = (await director.DetailAsync(id!.Value))!;
        Assert.Equal(("Leo fell from the climber and broke his arm.", "Dana Director"), (detail.WhatHappened, detail.StartedByName));
        Assert.Equal((true, false, false), (detail.IsCritical, detail.HasNewRules, detail.Facts.DisruptedCare));
        Assert.Equal(IncidentUrgency.ReportNow, detail.Standing.Urgency);
        Assert.Equal([Step.ParentsTold, Step.Reported, Step.WrittenReport, Step.SafetyPlanAskedFor], detail.Checklist.Select(i => i.Kind));
        Assert.All(detail.Checklist, i => Assert.Null(i.Recorded));

        // Each step once, not before it happened, and only what is on the checklist.
        Assert.Equal(["That's before the incident happened."], await director.RecordStepAsync(id.Value, Did(Step.ParentsTold, Day, 9)));
        Assert.Empty(await director.RecordStepAsync(id.Value, Did(Step.ParentsTold, Day, 11)));
        Assert.Empty(await director.RecordStepAsync(id.Value, Did(Step.Reported, Day, 12, " INC-42 ")));
        Assert.Equal([ReportableIncidentService.AlreadyRecorded], await director.RecordStepAsync(id.Value, Did(Step.Reported, Day, 13)));
        foreach (var kind in new[] { Step.PoliceTold, Step.ChildInterventionTold, Step.SafetyPlanApproved, Step.SafetyPlanPosted, Step.EveryParentTold })
        {
            Assert.Equal([ReportableIncidentService.NotOnTheChecklist], await director.RecordStepAsync(id.Value, Did(kind, Day, 13)));
        }
        Assert.Equal([ReportableIncidentService.NotOnTheChecklist], await director.RecordNotNeededAsync(id.Value, Step.WrittenReport));
        Assert.Empty(await director.RecordStepAsync(id.Value, Did(Step.Update, Day, 13, note: "Leo is home.")));
        Assert.Empty(await director.RecordStepAsync(id.Value, Did(Step.Update, Day, 14, note: "The officer visits tomorrow.")));

        // No safety plan is needed; then the officer asks for one after all, and approves it.
        Assert.Empty(await director.RecordNotNeededAsync(id.Value, Step.SafetyPlanAskedFor));
        Assert.Equal([ReportableIncidentService.AlreadyRecorded], await director.RecordNotNeededAsync(id.Value, Step.SafetyPlanAskedFor));
        Assert.Equal(1, Assert.Single((await director.ListAsync(place.Centre.Id))!.Incidents).ItemsLeft);
        clock.Now += TimeSpan.FromDays(1);
        Assert.Empty(await director.RecordStepAsync(id.Value, Did(Step.SafetyPlanAskedFor, Day.AddDays(1), 9)));
        Assert.Equal([ReportableIncidentService.AlreadyRecorded], await director.RecordNotNeededAsync(id.Value, Step.SafetyPlanAskedFor));
        Assert.Empty(await director.RecordStepAsync(id.Value, Did(Step.SafetyPlanApproved, Day.AddDays(1), 10)));
        // Two people record the written report at once: one is kept.
        var both = await Task.WhenAll(
            director.RecordStepAsync(id.Value, Did(Step.WrittenReport, Day.AddDays(1), 11)), director.RecordStepAsync(id.Value, Did(Step.WrittenReport, Day.AddDays(1), 12)));
        Assert.Equal([ReportableIncidentService.AlreadyRecorded], both.SelectMany(p => p));

        detail = (await director.DetailAsync(id.Value))!;
        Assert.Equal(IncidentUrgency.Reported, detail.Standing.Urgency);
        Assert.Equal("INC-42", detail.Checklist[1].Recorded!.Reference);
        Assert.All(detail.Checklist, i => Assert.False(i.Recorded!.NotNeeded));
        Assert.Equal(["Leo is home.", "The officer visits tomorrow."], detail.Updates.Select(u => u.Note));

        // A closure isn't critical, until the police come into it.
        var closureId = (await director.StartAsync(place.Centre.Id, Broke(ReportableIncidentKind.Closure, Day.AddDays(1)))).Id!.Value;
        Assert.False((await director.DetailAsync(closureId))!.IsCritical);
        Assert.Empty(await director.RecordNotNeededAsync(closureId, Step.ParentsTold));
        Assert.Empty(await director.RecordStepAsync(closureId, Did(Step.PoliceInvolved, Day.AddDays(1), 13)));
        var closure = (await director.DetailAsync(closureId))!;
        Assert.True(closure.IsCritical);
        Assert.Equal([Step.PoliceInvolved], closure.Updates.Select(u => u.Kind));
        list = (await director.ListAsync(place.Centre.Id))!;
        Assert.Equal([(closureId, 3), (id.Value, 0)], list.Incidents.Select(i => (i.Id, i.ItemsLeft)));
        var untouchedId = (await director.StartAsync(place.Centre.Id, Broke(ReportableIncidentKind.Other, Day))).Id!.Value;

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        var audit = await db.AuditLog.Where(e => e.EntityType == "ReportableIncident" || e.EntityType == "ReportableIncidentStep").ToListAsync();
        Assert.Equal(
            [
                "Incident to report started: Accident or injury that needed emergency care or a night in hospital",
                "Incident to report started: Something else that may seriously affect a child's health or safety",
                "Incident to report started: Unexpected closure of the program",
                "Incident to report: Licensing asked for a safety plan or another measure",
                "Incident to report: Licensing asked for no safety plan or other measure",
                "Incident to report: No child was involved",
                "Incident to report: Parents told",
                "Incident to report: Reported to Child Care Licensing",
                "Incident to report: Safety plan or measure approved",
                "Incident to report: The police became involved",
                "Incident to report: Update",
                "Incident to report: Update",
                "Incident to report: Written report sent",
            ],
            audit.Select(e => AuditWords.Describe(e.EntityType, e.Action, e.Changes, null).Summary).Order(StringComparer.Ordinal));

        // Nothing recorded can be changed or deleted, and a second report can't be slipped in.
        var step = await db.ReportableIncidentSteps.SingleAsync(s => s.ReportableIncidentId == id.Value && s.Kind == Step.Reported);
        foreach (var (sql, key) in new[]
        {
            ("UPDATE ReportableIncidents SET WhatHappened = 'Changed' WHERE Id = {0}", untouchedId),
            ("DELETE FROM ReportableIncidents WHERE Id = {0}", untouchedId),
            ("UPDATE ReportableIncidentSteps SET Note = 'Changed' WHERE Id = {0}", step.Id),
            ("DELETE FROM ReportableIncidentSteps WHERE Id = {0}", step.Id),
        })
        {
            var error = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlRawAsync(sql, key));
            Assert.Equal(51000, error.Number);
        }
        db.ReportableIncidentSteps.Add(new ReportableIncidentStep
        {
            Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, CentreId = place.Centre.Id, ReportableIncidentId = id.Value,
            Kind = Step.Reported, DoneAtUtc = clock.Now, RecordedAtUtc = clock.Now, RecordedByName = "Twice",
        });
        var duplicate = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Equal(2601, Assert.IsType<SqlException>(duplicate.InnerException).Number);
    }

    [Fact]
    public async Task FromMarch2027_TheApprovedPlanIsPosted_AndEveryFamilyIsTold()
    {
        var place = await SavedPlaceAsync("Incident new rules");
        var director = Incidents(Director(place), At(NewDay, 16));
        var id = (await director.StartAsync(place.Centre.Id, Broke(ReportableIncidentKind.AbuseOrNeglect, NewDay))).Id!.Value;
        var detail = (await director.DetailAsync(id))!;
        Assert.Equal((true, true), (detail.IsCritical, detail.HasNewRules));
        Assert.Equal([Step.ParentsTold, Step.Reported, Step.WrittenReport, Step.ChildInterventionTold, Step.PoliceTold, Step.SafetyPlanAskedFor], detail.Checklist.Select(i => i.Kind));

        foreach (var kind in new[] { Step.ParentsTold, Step.Reported, Step.WrittenReport, Step.ChildInterventionTold, Step.PoliceTold, Step.SafetyPlanAskedFor, Step.EveryParentTold })
        {
            Assert.Empty(await director.RecordStepAsync(id, Did(kind, NewDay, 11)));
        }
        // A plan is posted, and the families told of it, only once licensing approves it.
        foreach (var kind in new[] { Step.SafetyPlanPosted, Step.EveryParentToldOfPosting })
        {
            Assert.Equal([ReportableIncidentService.ApprovalFirst], await director.RecordStepAsync(id, Did(kind, NewDay, 12)));
        }
        Assert.Equal(3, Assert.Single((await director.ListAsync(place.Centre.Id))!.Incidents).ItemsLeft);
        foreach (var kind in new[] { Step.SafetyPlanApproved, Step.SafetyPlanPosted, Step.EveryParentToldOfPosting })
        {
            Assert.Empty(await director.RecordStepAsync(id, Did(kind, NewDay, 13)));
        }
        var done = Assert.Single((await director.ListAsync(place.Centre.Id))!.Incidents);
        Assert.Equal((0, IncidentUrgency.Reported), (done.ItemsLeft, done.Standing.Urgency));
    }

    [Fact]
    public async Task OnlyTheCentresManagers_SeeAndRecordIncidents_AndOntariosCentresHaveNone()
    {
        var place = await SavedPlaceAsync("Incident guarded");
        var other = await SavedPlaceAsync("Incident elsewhere");
        var clock = At(Day, 14, 30);
        var id = (await Incidents(Director(place), clock).StartAsync(place.Centre.Id, Broke(ReportableIncidentKind.Injury, Day))).Id!.Value;
        foreach (var user in new[]
        {
            SignedInDatabase.Person(place.Organisation.Id, Role.Educator, place.Centre.Id),
            SignedInDatabase.Person(place.Organisation.Id, Role.Director, place.West.Id),
            SignedInDatabase.Person(other.Organisation.Id, Role.Director, other.Centre.Id),
        })
        {
            var incidents = Incidents(user, clock);
            Assert.Null(await incidents.ListAsync(place.Centre.Id));
            Assert.Null(await incidents.DetailAsync(id));
            Assert.Equal([ReportableIncidentService.CentreNotFound], (await incidents.StartAsync(place.Centre.Id, Broke(ReportableIncidentKind.Injury, Day))).Problems);
            Assert.Equal([ReportableIncidentService.NotFound], await incidents.RecordStepAsync(id, Did(Step.Reported, Day, 12)));
            Assert.Equal([ReportableIncidentService.NotFound], await incidents.RecordNotNeededAsync(id, Step.SafetyPlanAskedFor));
        }
        // The organisation's owner sees every centre's; its Toronto centre has serious occurrences instead.
        var owner = Incidents(SignedInDatabase.Person(place.Organisation.Id, Role.Owner, null), clock);
        Assert.NotNull(await owner.DetailAsync(id));
        Assert.Null(await owner.ListAsync(place.Toronto.Id));
        Assert.Equal([ReportableIncidentService.CentreNotFound], (await owner.StartAsync(place.Toronto.Id, Broke(ReportableIncidentKind.Injury, Day))).Problems);

        await using var otherDb = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(other.Organisation.Id));
        Assert.Equal(0, await otherDb.ReportableIncidents.CountAsync(i => i.Id == id));
        otherDb.ReportableIncidentSteps.Add(new ReportableIncidentStep
        {
            Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, CentreId = place.Centre.Id, ReportableIncidentId = id,
            Kind = Step.Update, DoneAtUtc = clock.Now, Note = "Outsider", RecordedAtUtc = clock.Now, RecordedByName = "Outsider",
        });
        await Assert.ThrowsAsync<TenantViolationException>(() => otherDb.SaveChangesAsync());
    }
}
