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
/// Milestone 3.5, task 6: the yearly serious occurrence analysis against SQL Server. A year is the
/// calendar year at the centre (an occurrence late on December 31 in Toronto is that year's though
/// it is January 1 in UTC); the ministry reports and updates come with each occurrence; the
/// director's analysis is kept in versions that can't be changed or deleted. Educators, another
/// centre's director and another organisation can't see or write one.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class OccurrenceAnalysisDatabaseTests(AspireAppFixture fixture)
{
    private static readonly TimeZoneInfo Toronto = TimeZoneInfo.FindSystemTimeZoneById("America/Toronto");

    private static readonly DateTimeOffset Now = TimesheetRules.UtcOf(new DateOnly(2027, 1, 4), new TimeOnly(9, 0), Toronto);

    /// <summary>A clock that starts at a set time and moves on a second each time it is read.</summary>
    private sealed class SettableTime(DateTimeOffset now) : TimeProvider
    {
        private int reads;

        public override DateTimeOffset GetUtcNow() => now.AddSeconds(Interlocked.Increment(ref reads));
    }

    private readonly SettableTime clock = new(Now);

    private sealed record Place(Organisation Organisation, Centre Centre, Centre West);

    private static DateTimeOffset At(int year, int month, int day, int hour, int minute = 0) =>
        TimesheetRules.UtcOf(new DateOnly(year, month, day), new TimeOnly(hour, minute), Toronto);

    private async Task<Place> SavedPlaceAsync(string name)
    {
        var now = DateTimeOffset.UtcNow;
        var organisation = new Organisation { Id = Guid.NewGuid(), Name = name, CreatedAtUtc = now };
        var centre = new Centre { Id = Guid.NewGuid(), OrganisationId = organisation.Id, Name = $"{name} main", CreatedAtUtc = now, TimeZoneId = "America/Toronto" };
        var west = new Centre { Id = Guid.NewGuid(), OrganisationId = organisation.Id, Name = $"{name} west", CreatedAtUtc = now, TimeZoneId = "America/Toronto" };
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        db.AddRange(organisation, centre, west);
        SeriousOccurrence Occurrence(SeriousOccurrenceCategory category, string? subcategory, DateTimeOffset at, string what) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, Category = category, Subcategory = subcategory,
            OccurredAtUtc = at, AwareAtUtc = at, WhatHappened = what, ActionTaken = "Called the family.", StartedAtUtc = at, StartedByName = "Dana Director",
        };
        SeriousOccurrenceStep Step(SeriousOccurrence occurrence, SeriousOccurrenceStepKind kind, DateTimeOffset at, string? note = null) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, SeriousOccurrenceId = occurrence.Id, Kind = kind,
            DoneAtUtc = at, Note = note, RecordedAtUtc = at, RecordedByName = "Dana Director",
        };
        var march = Occurrence(SeriousOccurrenceCategory.MissingOrUnsupervised, "Missing child, found", At(2026, 3, 3, 10, 15), "Left by the side gate.");
        var marchAgain = Occurrence(SeriousOccurrenceCategory.MissingOrUnsupervised, "Missing child, found", At(2026, 3, 20, 10, 40), "Left by the side gate again.");
        var newYearsEve = Occurrence(SeriousOccurrenceCategory.UnplannedDisruption, "Fire", At(2026, 12, 31, 21, 30), "Kitchen fire.");
        var lastYear = Occurrence(SeriousOccurrenceCategory.LifeThreateningInjuryOrIllness, null, At(2025, 5, 1, 11, 0), "Anaphylaxis.");
        db.SeriousOccurrences.AddRange(march, marchAgain, newYearsEve, lastYear);
        db.SeriousOccurrenceSteps.AddRange(
            Step(march, SeriousOccurrenceStepKind.MinistryReported, march.AwareAtUtc.AddHours(2)),
            Step(march, SeriousOccurrenceStepKind.Update, march.AwareAtUtc.AddDays(2), "Gate latch replaced."),
            Step(marchAgain, SeriousOccurrenceStepKind.MinistryReported, marchAgain.AwareAtUtc.AddHours(30)));
        await db.SaveChangesAsync();
        return new Place(organisation, centre, west);
    }

    private OccurrenceAnalysisService Analyses(ClaimsPrincipal user) =>
        new(new SignedInDatabase(fixture, user), new CurrentUser { User = user }, clock);

    private static ClaimsPrincipal Director(Place place) =>
        SignedInDatabase.Person(place.Organisation.Id, Role.Director, place.Centre.Id, "Dana Director");

    [Fact]
    public async Task AYear_IsCountedAtTheCentre_AndTheAnalysisIsKeptInVersions()
    {
        var place = await SavedPlaceAsync("Analysis");
        var analyses = Analyses(Director(place));

        Assert.Equal([(2027, 0), (2026, 3), (2025, 1)], (await analyses.YearsAsync(place.Centre.Id))!.Select(y => (y.Year, y.Count)));
        var year = await analyses.AnalysisAsync(place.Centre.Id, 2026);
        Assert.Equal(3, year!.Summary.Total);
        Assert.Equal(["Left by the side gate.", "Left by the side gate again.", "Kitchen fire."], year.Occurrences.Select(o => o.WhatHappened));
        Assert.Equal(new DateOnly(2026, 12, 31), year.Occurrences[2].OccurredOn);
        Assert.Equal(["Gate latch replaced."], year.Occurrences[0].Updates);
        Assert.Equal((1, 1, 1), (year.Summary.ReportedInTime, year.Summary.ReportedLate, year.Summary.NotReported));
        Assert.Contains("2 in March.", year.Summary.Patterns);
        Assert.Null(year.Analysis);

        Assert.Equal(["Write the patterns you see, or that there are none.", "Write what will be done, or that nothing more is needed."],
            await analyses.SaveAsync(place.Centre.Id, 2026, new AnalysisInput("", "")));
        Assert.Equal(["Choose this year or an earlier one."], await analyses.SaveAsync(place.Centre.Id, 2028, new AnalysisInput("x", "y")));
        Assert.Empty(await analyses.SaveAsync(place.Centre.Id, 2026, new AnalysisInput("Two children left by the side gate.", "New latch.")));
        Assert.Empty(await analyses.SaveAsync(place.Centre.Id, 2026, new AnalysisInput(" Two children left by the side gate in March. ", "New latch; gate checks at transitions.")));

        year = await analyses.AnalysisAsync(place.Centre.Id, 2026);
        Assert.Equal(("Two children left by the side gate in March.", "Dana Director"), (year!.Analysis!.Patterns, year.Analysis.PreparedByName));
        Assert.Equal(["New latch."], year.EarlierAnalyses.Select(a => a.Actions));
        Assert.Null((await analyses.AnalysisAsync(place.Centre.Id, 2025))!.Analysis);

        var pdf = await analyses.PdfAsync(place.Centre.Id, 2026);
        Assert.Equal(("serious-occurrences-2026.pdf", "%PDF"), (pdf!.FileName, System.Text.Encoding.ASCII.GetString(pdf.Content, 0, 4)));

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        var audit = await db.AuditLog.Where(e => e.EntityType == "SeriousOccurrenceAnalysis").ToListAsync();
        Assert.Equal(2, audit.Count(e => AuditWords.Describe(e.EntityType, e.Action, e.Changes, null).Summary == "Serious occurrence analysis saved: 2026"));

        var saved = year.Analysis.Id;
        foreach (var sql in new[]
        {
            "UPDATE SeriousOccurrenceAnalyses SET Patterns = 'Changed' WHERE Id = {0}",
            "DELETE FROM SeriousOccurrenceAnalyses WHERE Id = {0}",
        })
        {
            var error = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlRawAsync(sql, saved));
            Assert.Equal(51000, error.Number);
        }
    }

    [Fact]
    public async Task OnlyTheCentresManagers_SeeAndWriteTheAnalysis()
    {
        var place = await SavedPlaceAsync("Analysis guarded");
        var other = await SavedPlaceAsync("Analysis elsewhere");
        Assert.Empty(await Analyses(Director(place)).SaveAsync(place.Centre.Id, 2026, new AnalysisInput("None.", "Nothing more.")));
        foreach (var user in new[]
        {
            SignedInDatabase.Person(place.Organisation.Id, Role.Educator, place.Centre.Id),
            SignedInDatabase.Person(place.Organisation.Id, Role.Director, place.West.Id),
            SignedInDatabase.Person(other.Organisation.Id, Role.Director, other.Centre.Id),
        })
        {
            var analyses = Analyses(user);
            Assert.Null(await analyses.YearsAsync(place.Centre.Id));
            Assert.Null(await analyses.AnalysisAsync(place.Centre.Id, 2026));
            Assert.Null(await analyses.PdfAsync(place.Centre.Id, 2026));
            Assert.Equal([OccurrenceAnalysisService.CentreNotFound], await analyses.SaveAsync(place.Centre.Id, 2026, new AnalysisInput("x", "y")));
        }

        await using var otherDb = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(other.Organisation.Id));
        Assert.Equal(0, await otherDb.SeriousOccurrenceAnalyses.CountAsync(a => a.CentreId == place.Centre.Id));
        otherDb.SeriousOccurrenceAnalyses.Add(new SeriousOccurrenceAnalysis
        {
            Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, CentreId = place.Centre.Id, Year = 2026,
            Patterns = "Outsider", Actions = "Outsider", PreparedAtUtc = Now, PreparedByName = "Outsider",
        });
        await Assert.ThrowsAsync<TenantViolationException>(() => otherDb.SaveChangesAsync());
    }
}
