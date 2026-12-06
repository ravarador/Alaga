using System.Security.Claims;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Web.Auditing;
using Alaga.Web.Identity;
using Alaga.Web.Safety;
using Alaga.Web.Schedule;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Tests;

/// <summary>
/// Milestone 3.5, task 1: serious occurrences against SQL Server. The director starts one, sees
/// the 24 hours to report it count down, and records the report, the children's aid society, the
/// families, the posting and updates; each step once. Educators, another centre's director and
/// another organisation can't see or record them; the database keeps them as they were.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class SeriousOccurrenceDatabaseTests(AspireAppFixture fixture)
{
    private static readonly TimeZoneInfo Toronto = TimeZoneInfo.FindSystemTimeZoneById("America/Toronto");

    // Thursday, December 10, 2026: the occurrence at 10:15 AM, aware at 10:20 AM, now 2:30 PM.
    private static readonly DateOnly Day = new(2026, 12, 10);

    private sealed record Place(Organisation Organisation, Centre Centre, Centre West);

    private async Task<Place> SavedPlaceAsync(string name)
    {
        var now = DateTimeOffset.UtcNow;
        var organisation = new Organisation { Id = Guid.NewGuid(), Name = name, CreatedAtUtc = now };
        var centre = new Centre { Id = Guid.NewGuid(), OrganisationId = organisation.Id, Name = $"{name} main", CreatedAtUtc = now };
        var west = new Centre { Id = Guid.NewGuid(), OrganisationId = organisation.Id, Name = $"{name} west", CreatedAtUtc = now };
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        db.AddRange(organisation, centre, west);
        await db.SaveChangesAsync();
        return new Place(organisation, centre, west);
    }

    private SeriousOccurrenceService Occurrences(ClaimsPrincipal user, TimeProvider time) =>
        new(new SignedInDatabase(fixture, user), new CurrentUser { User = user }, time);

    private static ClaimsPrincipal Director(Place place) => SignedInDatabase.Person(place.Organisation.Id, Role.Director, place.Centre.Id, "Dana Director");

    /// <summary>A clock the test sets.</summary>
    private sealed class SettableTime(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;

        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static SettableTime At(int hour, int minute = 0) => new(TimesheetRules.UtcOf(Day, new TimeOnly(hour, minute), Toronto));

    private static StartOccurrenceInput Allegation() => new(
        SeriousOccurrenceCategory.AbuseOrNeglect, null, Day, new TimeOnly(10, 15), Day, new TimeOnly(10, 20),
        "A parent said a staff member grabbed their child's arm.", "The staff member was moved away from children.");

    [Fact]
    public async Task TheDirector_StartsOne_SeesTheCountdown_AndRecordsEachStepOnce()
    {
        var place = await SavedPlaceAsync("Occurrence steps");
        var clock = At(14, 30);
        var director = Occurrences(Director(place), clock);
        Assert.Equal([new SafetyCentre(place.Centre.Id, place.Centre.Name)], await director.CentresAsync());

        Assert.Equal(["Say what happened."], (await director.StartAsync(place.Centre.Id, Allegation() with { WhatHappened = "" })).Problems);
        var (id, problems) = await director.StartAsync(place.Centre.Id, Allegation() with { WhatHappened = "  A parent said a staff member grabbed their child's arm. " });
        Assert.Empty(problems);

        var detail = await director.DetailAsync(id!.Value);
        Assert.Equal("A parent said a staff member grabbed their child's arm.", detail!.WhatHappened);
        Assert.Equal(("Dana Director", CountdownState.Running), (detail.StartedByName, detail.Countdown.State));
        Assert.Equal("19 h 50 min left to report to the ministry: due by December 11, 2026 at 10:20 AM EST.", detail.Countdown.Text);
        Assert.Equal((Day, new TimeOnly(14, 30)), (detail.Today, detail.Now));
        Assert.Equal(4, detail.Checklist.Count);
        Assert.All(detail.Checklist, i => Assert.Null(i.Done));

        // The children's aid society, then the ministry: each once, and not before it happened.
        OccurrenceStepInput Step(SeriousOccurrenceStepKind kind, int hour, string? reference = null, string? note = null) =>
            new(kind, Day, new TimeOnly(hour, 0), reference, note);
        Assert.Equal(["That's before the occurrence happened."], await director.RecordStepAsync(id.Value, Step(SeriousOccurrenceStepKind.ChildrenAidReported, 9)));
        Assert.Empty(await director.RecordStepAsync(id.Value, Step(SeriousOccurrenceStepKind.ChildrenAidReported, 11, "Worker: J. Smith")));
        Assert.Empty(await director.RecordStepAsync(id.Value, Step(SeriousOccurrenceStepKind.MinistryReported, 12, " SO-2026-0042 ")));
        Assert.Equal([SeriousOccurrenceService.AlreadyRecorded], await director.RecordStepAsync(id.Value, Step(SeriousOccurrenceStepKind.MinistryReported, 13)));
        Assert.Empty(await director.RecordStepAsync(id.Value, Step(SeriousOccurrenceStepKind.Update, 13, null, "The program adviser called back.")));
        Assert.Empty(await director.RecordStepAsync(id.Value, Step(SeriousOccurrenceStepKind.Update, 14, null, "The staff member is on leave.")));

        clock.Now += TimeSpan.FromDays(2);
        detail = await director.DetailAsync(id.Value);
        Assert.Equal("Reported to the ministry December 10, 2026 at 12:00 PM EST, within the 24 hours.", detail!.Countdown.Text);
        Assert.Equal("SO-2026-0042", detail.Checklist[0].Done!.Reference);
        Assert.Equal("Worker: J. Smith", detail.Checklist[1].Done!.Reference);
        Assert.Equal(["The program adviser called back.", "The staff member is on leave."], detail.Updates.Select(u => u.Note));

        var list = await director.ListAsync(place.Centre.Id);
        var row = Assert.Single(list!.Occurrences);
        Assert.Equal((id.Value, 2), (row.Id, row.ItemsLeft));

        // A fire has no children's aid step; one not reported in 24 hours shows as overdue.
        var fire = new StartOccurrenceInput(SeriousOccurrenceCategory.UnplannedDisruption, "Fire", Day.AddDays(1), new TimeOnly(9, 0), Day.AddDays(1), new TimeOnly(9, 0),
            "A small fire in the kitchen.", "Everyone left; the fire department came.");
        var fireId = (await director.StartAsync(place.Centre.Id, fire)).Id!.Value;
        Assert.Equal(["The children's aid society step is for abuse or neglect."],
            await director.RecordStepAsync(fireId, new(SeriousOccurrenceStepKind.ChildrenAidReported, Day.AddDays(1), new TimeOnly(10, 0), null, null)));
        list = await director.ListAsync(place.Centre.Id);
        Assert.Equal([fireId, id.Value], list!.Occurrences.Select(o => o.Id));
        Assert.Equal(CountdownState.Overdue, list.Occurrences[0].Countdown.State);

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        var audit = await db.AuditLog.Where(e => e.EntityType == "SeriousOccurrence" || e.EntityType == "SeriousOccurrenceStep").ToListAsync();
        Assert.Equal(
            [
                "Serious occurrence started: Category 2: Abuse or neglect, or an allegation of it",
                "Serious occurrence started: Category 5: Unplanned disruption of service (Fire)",
                "Serious occurrence: Reported to the children's aid society",
                "Serious occurrence: Reported to the ministry",
                "Serious occurrence: Update",
                "Serious occurrence: Update",
            ],
            audit.Select(e => AuditWords.Describe(e.EntityType, e.Action, e.Changes, null).Summary).Order(StringComparer.Ordinal));

        // Nothing recorded can be changed or deleted, and a second ministry report can't be slipped in.
        var step = await db.SeriousOccurrenceSteps.FirstAsync(s => s.SeriousOccurrenceId == id.Value);
        foreach (var (sql, key) in new[]
        {
            ("UPDATE SeriousOccurrences SET WhatHappened = 'Changed' WHERE Id = {0}", fireId),
            ("DELETE FROM SeriousOccurrences WHERE Id = {0}", fireId),
            ("UPDATE SeriousOccurrenceSteps SET Note = 'Changed' WHERE Id = {0}", step.Id),
            ("DELETE FROM SeriousOccurrenceSteps WHERE Id = {0}", step.Id),
        })
        {
            var error = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlRawAsync(sql, key));
            Assert.Equal(51000, error.Number);
        }
        db.SeriousOccurrenceSteps.Add(new SeriousOccurrenceStep
        {
            Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, CentreId = place.Centre.Id, SeriousOccurrenceId = id.Value,
            Kind = SeriousOccurrenceStepKind.MinistryReported, DoneAtUtc = DateTimeOffset.UtcNow, RecordedAtUtc = DateTimeOffset.UtcNow, RecordedByName = "Twice",
        });
        var duplicate = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Equal(2601, Assert.IsType<SqlException>(duplicate.InnerException).Number);
    }

    [Fact]
    public async Task OnlyTheCentresManagers_SeeAndRecordSeriousOccurrences()
    {
        var place = await SavedPlaceAsync("Occurrence guarded");
        var other = await SavedPlaceAsync("Occurrence elsewhere");
        var clock = At(14, 30);
        var id = (await Occurrences(Director(place), clock).StartAsync(place.Centre.Id, Allegation())).Id!.Value;
        foreach (var user in new[]
        {
            SignedInDatabase.Person(place.Organisation.Id, Role.Educator, place.Centre.Id),
            SignedInDatabase.Person(place.Organisation.Id, Role.Director, place.West.Id),
            SignedInDatabase.Person(other.Organisation.Id, Role.Director, other.Centre.Id),
        })
        {
            var occurrences = Occurrences(user, clock);
            Assert.Null(await occurrences.ListAsync(place.Centre.Id));
            Assert.Null(await occurrences.DetailAsync(id));
            Assert.Equal([SeriousOccurrenceService.CentreNotFound], (await occurrences.StartAsync(place.Centre.Id, Allegation())).Problems);
            Assert.Equal([SeriousOccurrenceService.NotFound],
                await occurrences.RecordStepAsync(id, new(SeriousOccurrenceStepKind.MinistryReported, Day, new TimeOnly(12, 0), null, null)));
        }
        // The organisation's owner sees every centre's.
        var owner = Occurrences(SignedInDatabase.Person(place.Organisation.Id, Role.Owner, null), clock);
        Assert.NotNull(await owner.DetailAsync(id));

        await using var otherDb = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(other.Organisation.Id));
        Assert.Equal(0, await otherDb.SeriousOccurrences.CountAsync(o => o.Id == id));
        otherDb.SeriousOccurrenceSteps.Add(new SeriousOccurrenceStep
        {
            Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, CentreId = place.Centre.Id, SeriousOccurrenceId = id,
            Kind = SeriousOccurrenceStepKind.Update, DoneAtUtc = DateTimeOffset.UtcNow, Note = "Outsider", RecordedAtUtc = DateTimeOffset.UtcNow, RecordedByName = "Outsider",
        });
        await Assert.ThrowsAsync<TenantViolationException>(() => otherDb.SaveChangesAsync());
    }

    [Fact]
    public async Task TheNotice_IsPreparedBeforePosting_ShowsThe10BusinessDays_AndIsAPdf()
    {
        var place = await SavedPlaceAsync("Occurrence notice");
        var clock = At(14, 30);
        var director = Occurrences(Director(place), clock);
        var id = (await director.StartAsync(place.Centre.Id, Allegation())).Id!.Value;

        // Before a notice, the posting period is as if it went up today, and it can't be marked posted.
        var detail = await director.DetailAsync(id);
        Assert.Null(detail!.Notice);
        Assert.Equal((Day, new DateOnly(2026, 12, 24), false), (detail.Posting!.PostedOn, detail.Posting.LastDay, detail.Posting.Recorded));
        Assert.Null(await director.NoticePdfAsync(id));
        Assert.Equal([SeriousOccurrenceService.NoticeFirst],
            await director.RecordStepAsync(id, new(SeriousOccurrenceStepKind.Posted, Day, new TimeOnly(14, 0), null, null)));

        Assert.Equal(["Write the summary of the report."], await director.PrepareNoticeAsync(id, "", "Moved away from children."));
        Assert.Empty(await director.PrepareNoticeAsync(id, "An allegation about a staff member.", "The staff member was moved away from children."));
        clock.Now += TimeSpan.FromMinutes(5);
        Assert.Empty(await director.PrepareNoticeAsync(id, " An allegation that a staff member grabbed a child's arm. ", "The staff member is on leave."));

        // Posted on Friday, December 11: two weeks of weekdays to Friday the 25th, Christmas, so to Monday the 28th.
        clock.Now += TimeSpan.FromDays(1);
        Assert.Empty(await director.RecordStepAsync(id, new(SeriousOccurrenceStepKind.Posted, Day.AddDays(1), new TimeOnly(9, 0), null, "By the front door")));
        detail = await director.DetailAsync(id);
        Assert.Equal(("An allegation that a staff member grabbed a child's arm.", 1), (detail!.Notice!.Summary, detail.EarlierNotices));
        Assert.Equal((Day.AddDays(1), new DateOnly(2026, 12, 28), true), (detail.Posting!.PostedOn, detail.Posting.LastDay, detail.Posting.Recorded));
        Assert.Equal([(new DateOnly(2026, 12, 25), "Christmas Day")], detail.Posting.Holidays);

        var pdf = await director.NoticePdfAsync(id);
        Assert.Equal("serious-occurrence-notice-2026-12-11.pdf", pdf!.FileName);
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(pdf.Content, 0, 4));

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        var notices = await db.SeriousOccurrenceNotices.Where(n => n.SeriousOccurrenceId == id).OrderBy(n => n.PreparedAtUtc).ToListAsync();
        Assert.Equal(["Dana Director", "Dana Director"], notices.Select(n => n.PreparedByName));
        var audit = await db.AuditLog.Where(e => e.EntityType == "SeriousOccurrenceNotice").ToListAsync();
        Assert.Equal(["Serious occurrence: Posting notice prepared", "Serious occurrence: Posting notice prepared"],
            audit.Select(e => AuditWords.Describe(e.EntityType, e.Action, e.Changes, null).Summary));
        foreach (var sql in new[] { "UPDATE SeriousOccurrenceNotices SET Summary = 'Changed' WHERE Id = {0}", "DELETE FROM SeriousOccurrenceNotices WHERE Id = {0}" })
        {
            var error = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlRawAsync(sql, notices[0].Id));
            Assert.Equal(51000, error.Number);
        }

        // Nobody else prepares or downloads one, and another organisation can't add one.
        var other = await SavedPlaceAsync("Occurrence notice elsewhere");
        foreach (var user in new[]
        {
            SignedInDatabase.Person(place.Organisation.Id, Role.Educator, place.Centre.Id),
            SignedInDatabase.Person(place.Organisation.Id, Role.Director, place.West.Id),
            SignedInDatabase.Person(other.Organisation.Id, Role.Director, other.Centre.Id),
        })
        {
            var occurrences = Occurrences(user, clock);
            Assert.Equal([SeriousOccurrenceService.NotFound], await occurrences.PrepareNoticeAsync(id, "x", "y"));
            Assert.Null(await occurrences.NoticePdfAsync(id));
        }
        await using var otherDb = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(other.Organisation.Id));
        Assert.Equal(0, await otherDb.SeriousOccurrenceNotices.CountAsync(n => n.SeriousOccurrenceId == id));
        otherDb.SeriousOccurrenceNotices.Add(new SeriousOccurrenceNotice
        {
            Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, CentreId = place.Centre.Id, SeriousOccurrenceId = id,
            Summary = "Outsider", ActionTaken = "Outsider", PreparedAtUtc = DateTimeOffset.UtcNow, PreparedByName = "Outsider",
        });
        await Assert.ThrowsAsync<TenantViolationException>(() => otherDb.SaveChangesAsync());
    }
}
