using System.Security.Claims;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Ratios;
using Alaga.Web.Identity;
using Alaga.Web.Inspection;
using Alaga.Web.Safety;
using Alaga.Web.Schedule;
using Alaga.Web.Staff;

namespace Alaga.Tests;

/// <summary>
/// Milestone 3.6, task 1: the inspection dashboard against SQL Server. For a centre and a period it
/// finds the incident reports no guardian has signed (not today's), the staff credentials missing or
/// expired (not those due soon), infant and toddler rooms with no sleep check interval, and each
/// stretch of a nap unchecked for longer than the interval of the room the child was in that day,
/// with corrections to the report applied. Only the centre's managers see it, and never across
/// organisations.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class InspectionDatabaseTests(AspireAppFixture fixture)
{
    private static readonly TimeZoneInfo Toronto = TimeZoneInfo.FindSystemTimeZoneById("America/Toronto");

    private static readonly DateOnly Today = new(2026, 12, 6);

    // Sunday, December 6, 2026, 10:00 AM in Toronto.
    private static readonly DateTimeOffset Now = At(Today, 10, 0);

    private static DateTimeOffset At(DateOnly day, int hour, int minute) => TimesheetRules.UtcOf(day, new TimeOnly(hour, minute), Toronto);

    /// <summary>A clock the test sets.</summary>
    private sealed class SettableTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed record Place(
        Organisation Organisation, Centre Centre, Centre West, Room TinySteps, Room BusyBees, Room Explorers,
        Child Isla, Child Leo, StaffMember Grace, StaffMember Rosa);

    private async Task<Place> SavedPlaceAsync(string name)
    {
        var now = DateTimeOffset.UtcNow;
        var organisation = new Organisation { Id = Guid.NewGuid(), Name = name, CreatedAtUtc = now };
        var centre = new Centre { Id = Guid.NewGuid(), OrganisationId = organisation.Id, Name = $"{name} main", CreatedAtUtc = now, TimeZoneId = "America/Toronto" };
        var west = new Centre { Id = Guid.NewGuid(), OrganisationId = organisation.Id, Name = $"{name} west", CreatedAtUtc = now, TimeZoneId = "America/Toronto" };
        Room Room(string roomName, AgeGroup ageGroup, int? sleepChecks) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, Name = roomName,
            AgeGroup = ageGroup, LicensedCapacity = 10, SleepCheckMinutes = sleepChecks, CreatedAtUtc = now,
        };
        Child Child(string first, string last, Room room, DateOnly born) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, RoomId = room.Id,
            FirstName = first, LastName = last, DateOfBirth = born, CreatedAtUtc = now,
        };
        StaffMember Staff(string fullName) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, FullName = fullName,
            Kind = StaffKind.Employee, Qualification = StaffQualification.None, StartDate = new DateOnly(2025, 1, 6), CreatedAtUtc = now,
        };
        var tinySteps = Room("Tiny Steps", AgeGroup.Infant, 15);
        var busyBees = Room("Busy Bees", AgeGroup.Toddler, null);
        var explorers = Room("Little Explorers", AgeGroup.Preschool, null);
        var place = new Place(organisation, centre, west, tinySteps, busyBees, explorers,
            Child("Isla", "Campbell", tinySteps, new DateOnly(2026, 4, 2)), Child("Leo", "Okafor", busyBees, new DateOnly(2024, 9, 14)),
            Staff("Grace Lee"), Staff("Rosa Diaz"));
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        db.AddRange(organisation, centre, west, tinySteps, busyBees, explorers, place.Isla, place.Leo, place.Grace, place.Rosa);
        // Rosa's checks are all in order, and her first aid is only due soon; Grace has none on file.
        db.AddRange(
            Credential(place, place.Rosa, StaffCredentialKind.FirstAid, new DateOnly(2023, 12, 16), new DateOnly(2026, 12, 16)),
            Credential(place, place.Rosa, StaffCredentialKind.VulnerableSectorCheck, new DateOnly(2025, 1, 2), null),
            Credential(place, place.Rosa, StaffCredentialKind.OffenceDeclaration, new DateOnly(2026, 1, 10), null));
        await db.SaveChangesAsync();
        return place;
    }

    private static StaffCredential Credential(Place place, StaffMember member, StaffCredentialKind kind, DateOnly issued, DateOnly? expires) => new()
    {
        Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, StaffMemberId = member.Id, Kind = kind,
        IssuedOn = issued, ExpiresOn = expires, RecordedAtUtc = DateTimeOffset.UtcNow, RecordedByName = "Dana Director",
    };

    private static Incident Incident(Place place, Child child, DateTimeOffset at, bool signed, int? emailedTo = 1) => new()
    {
        Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, CentreId = place.Centre.Id, ChildId = child.Id,
        OccurredAtUtc = at, Location = "Playground", WhatHappened = "Tripped on the step.", RecordedAtUtc = at,
        RecordedByName = "Grace Lee", FamilyEmailedAtUtc = emailedTo is null ? null : at.AddMinutes(5), FamilyEmailCount = emailedTo,
        SignedAtUtc = signed ? at.AddHours(6) : null, SignedByName = signed ? "Ana Campbell" : null,
    };

    private static AttendanceEvent CheckIn(Place place, Child child, Room room, DateOnly day) => new()
    {
        Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, CentreId = place.Centre.Id, Kind = AttendanceKind.ChildCheckedIn,
        ChildId = child.Id, RoomId = room.Id, OccurredAtUtc = At(day, 8, 0), ReceivedAtUtc = At(day, 8, 0),
    };

    private static ReportEntry Nap(Place place, Child child, DateTimeOffset started, DateTimeOffset? ended) => new()
    {
        Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, CentreId = place.Centre.Id, ChildId = child.Id,
        Kind = ReportEntryKind.Nap, StartedAtUtc = started, EndedAtUtc = ended,
        OccurredAtUtc = ended ?? started, ReceivedAtUtc = ended ?? started,
    };

    private static ReportEntry Check(Place place, Child child, DateTimeOffset at) => new()
    {
        Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, CentreId = place.Centre.Id, ChildId = child.Id,
        Kind = ReportEntryKind.SleepCheck, Position = SleepPosition.Back, OccurredAtUtc = at, ReceivedAtUtc = at,
    };

    private InspectionService Inspections(ClaimsPrincipal user, DateTimeOffset? now = null) =>
        new(new SignedInDatabase(fixture, user), new CurrentUser { User = user }, new SettableTime(now ?? Now));

    private static ClaimsPrincipal Director(Place place) =>
        SignedInDatabase.Person(place.Organisation.Id, Role.Director, place.Centre.Id, "Dana Director");

    [Fact]
    public async Task TheDashboard_FindsUnsignedIncidents_ExpiredChecks_AndGapsInSleepChecks()
    {
        var place = await SavedPlaceAsync("Inspection gaps");
        var dec2 = new DateOnly(2026, 12, 2);
        var dec3 = new DateOnly(2026, 12, 3);
        var unsigned = Incident(place, place.Isla, At(dec2, 10, 30), signed: false, emailedTo: 2);
        var noEmail = Incident(place, place.Leo, At(dec3, 15, 0), signed: false, emailedTo: 0);
        var october = Incident(place, place.Leo, At(new DateOnly(2026, 10, 1), 11, 0), signed: false);

        // December 2: Isla in Tiny Steps (every 15 minutes), asleep 1:00 to 2:00 PM, checked at 1:10,
        // 1:25 (taken out later as a mistake), 1:42 and 1:55: unchecked 1:10 to 1:42.
        var asleep = Nap(place, place.Isla, At(dec2, 13, 0), At(dec2, 14, 0));
        var mistaken = Check(place, place.Isla, At(dec2, 13, 25));
        var removal = new ReportEntry
        {
            Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, CentreId = place.Centre.Id, ChildId = place.Isla.Id,
            Kind = ReportEntryKind.Removed, ReplacesEntryId = mistaken.Id, OccurredAtUtc = At(dec3, 9, 0), ReceivedAtUtc = At(dec3, 9, 0),
        };
        // December 3: Isla spends the day in Busy Bees, which has no interval: her unchecked nap is no gap.
        // Today: Isla in Tiny Steps, asleep since 9:00, checked at 9:10 and not since.
        // Leo naps unchecked in Busy Bees.
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.System))
        {
            db.AddRange(
                unsigned, noEmail, october,
                Incident(place, place.Isla, At(dec3, 9, 0), signed: true),
                Incident(place, place.Leo, At(Today, 9, 0), signed: false),
                CheckIn(place, place.Isla, place.TinySteps, dec2), asleep, Check(place, place.Isla, At(dec2, 13, 10)), mistaken,
                Check(place, place.Isla, At(dec2, 13, 42)), Check(place, place.Isla, At(dec2, 13, 55)),
                CheckIn(place, place.Isla, place.BusyBees, dec3), Nap(place, place.Isla, At(dec3, 13, 0), At(dec3, 15, 0)),
                CheckIn(place, place.Isla, place.TinySteps, Today), Nap(place, place.Isla, At(Today, 9, 0), null), Check(place, place.Isla, At(Today, 9, 10)),
                CheckIn(place, place.Leo, place.BusyBees, dec2), Nap(place, place.Leo, At(dec2, 13, 0), At(dec2, 15, 0)));
            await db.SaveChangesAsync();
            db.Add(removal);
            await db.SaveChangesAsync();
        }

        var inspections = Inspections(Director(place));
        Assert.Equal([new InspectionCentre(place.Centre.Id, place.Centre.Name)], await inspections.CentresAsync());
        Assert.Equal(Today, await inspections.TodayAsync(place.Centre.Id));

        var dashboard = (await inspections.DashboardAsync(place.Centre.Id, InspectionRules.DefaultFrom(Today), Today))!;
        Assert.Equal((place.Centre.Name, new DateOnly(2026, 11, 7), Today), (dashboard.CentreName, dashboard.From, dashboard.To));

        // Not the signed one, nor today's, nor October's.
        Assert.Equal(
            [(noEmail.Id, "Leo Okafor", (int?)0), (unsigned.Id, "Isla Campbell", 2)],
            dashboard.UnsignedIncidents.Select(i => (i.IncidentId, i.ChildName, i.FamilyEmailCount)));

        // Grace's missing checks; not Rosa's first aid, which is only due soon.
        var grace = Assert.Single(dashboard.Credentials);
        Assert.Equal(place.Grace.Id, grace.StaffId);
        Assert.Contains("First aid: missing", grace.Flagged.Select(f => f.Flag));
        Assert.All(grace.Flagged, f => Assert.True(f.Alert is CredentialAlert.Missing or CredentialAlert.Overdue));

        Assert.Equal([place.BusyBees.Id], dashboard.RoomsWithoutInterval.Select(r => r.RoomId));

        Assert.Equal(
            [
                (place.Isla.Id, "Tiny Steps", At(Today, 9, 10), (DateTimeOffset?)null),
                (place.Isla.Id, "Tiny Steps", At(dec2, 13, 10), At(dec2, 13, 42)),
            ],
            dashboard.SleepGaps.Select(g => (g.ChildId, g.RoomName, g.Gap.FromUtc, g.Gap.ToUtc)));
        Assert.Equal("December 2, 2026: no check for 32 minutes, from 1:10 PM to 1:42 PM. Tiny Steps checks every 15 minutes.",
            InspectionRules.GapText(dashboard.SleepGaps[1], Toronto, Now));
        // Task 2's lines too: neither child has an immunization record, neither document is
        // published, and no one was checked out on December 2 or 3 (today's check-in isn't counted).
        Assert.Equal(2, dashboard.Immunizations.Count);
        Assert.Equal(2, dashboard.DocumentsMissing.Count);
        Assert.Equal(
            [(place.Isla.Id, dec3), (place.Isla.Id, dec2), (place.Leo.Id, dec2)],
            dashboard.NotCheckedOut.Select(g => (g.ChildId, g.Day)));
        Assert.Empty(dashboard.Drills);
        Assert.Equal(2 + grace.Flagged.Count + 1 + 2 + 2 + 2 + 3, dashboard.Count);

        // A longer period finds October's; a period of one earlier day finds only that day's.
        var longer = (await inspections.DashboardAsync(place.Centre.Id, new DateOnly(2026, 9, 1), Today))!;
        Assert.Contains(october.Id, longer.UnsignedIncidents.Select(i => i.IncidentId));
        var oneDay = (await inspections.DashboardAsync(place.Centre.Id, dec2, dec2))!;
        Assert.Equal([unsigned.Id], oneDay.UnsignedIncidents.Select(i => i.IncidentId));
        Assert.Equal([At(dec2, 13, 10)], oneDay.SleepGaps.Select(g => g.Gap.FromUtc));

        await Assert.ThrowsAsync<ArgumentException>(() => inspections.DashboardAsync(place.Centre.Id, Today, Today.AddDays(1)));
    }

    [Fact]
    public async Task TheDashboard_AlsoFindsImmunizations_Signatures_OpenOccurrences_MissedDrills_UntoldHazards_AndNoCheckOut()
    {
        // Friday, January 15, 2027, when the hazard notice is in force (s. 24.3(2)).
        var jan15 = new DateOnly(2027, 1, 15);
        var now = At(jan15, 10, 0);
        var place = await SavedPlaceAsync("Inspection more gaps");
        var org = place.Organisation.Id;
        var centre = place.Centre.Id;
        var occurrence = new SeriousOccurrence
        {
            Id = Guid.NewGuid(), OrganisationId = org, CentreId = centre, Category = SeriousOccurrenceCategory.MissingOrUnsupervised,
            OccurredAtUtc = At(jan15.AddDays(-2), 11, 0), AwareAtUtc = At(jan15.AddDays(-2), 11, 5), WhatHappened = "Leo left through the gate.",
            ActionTaken = "Found at once.", StartedAtUtc = At(jan15.AddDays(-2), 11, 10), StartedByName = "Dana Director",
        };
        var gate = new Hazard
        {
            Id = Guid.NewGuid(), OrganisationId = org, CentreId = centre, Location = "North gate", Description = "Latch sticks.",
            Steps = "Padlocked.", FoundOn = jan15.AddDays(-3), RecordedAtUtc = At(jan15.AddDays(-3), 9, 0), RecordedByName = "Dana Director",
        };
        var outlets = new Hazard
        {
            Id = Guid.NewGuid(), OrganisationId = org, CentreId = centre, Location = "Hall", Description = "Uncovered outlet.",
            Steps = "Covered.", IsCommon = true, FoundOn = jan15.AddDays(-3), RecordedAtUtc = At(jan15.AddDays(-3), 9, 5), RecordedByName = "Dana Director",
        };
        var handbook = new CentreDocument
        {
            Id = Guid.NewGuid(), OrganisationId = org, CentreId = centre, Kind = DocumentKind.ParentHandbook, Version = 1, Title = "Parent handbook",
            FileName = "handbook.pdf", Content = "%PDF-1.4"u8.ToArray(), Sha256 = new byte[32], PublishedAtUtc = At(jan15.AddDays(-30), 9, 0), PublishedByName = "Dana Director",
        };
        AttendanceEvent Event(Child child, AttendanceKind kind, DateOnly day, int hour) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = org, CentreId = centre, Kind = kind, ChildId = child.Id,
            RoomId = kind == AttendanceKind.ChildCheckedIn ? child.RoomId : null, OccurredAtUtc = At(day, hour, 0), ReceivedAtUtc = At(day, hour, 0),
        };
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.System))
        {
            db.AddRange(
                occurrence, gate, outlets, handbook,
                // Leo has a medical exemption; Isla has nothing on file.
                new ImmunizationRecord
                {
                    Id = Guid.NewGuid(), OrganisationId = org, ChildId = place.Leo.Id, Status = ImmunizationStatus.MedicalExemption,
                    ReceivedOn = new DateOnly(2026, 9, 1), RecordedAtUtc = At(new DateOnly(2026, 9, 1), 9, 0), RecordedByName = "Dana Director",
                },
                // The last fire drill was in November: December is missed; January's is still to come.
                new SafetyDrill
                {
                    Id = Guid.NewGuid(), OrganisationId = org, CentreId = centre, Kind = SafetyDrillKind.FireDrill, HeldAtUtc = At(new DateOnly(2026, 11, 10), 10, 0),
                    DurationSeconds = 150, ChildrenCount = 20, StaffCount = 4, RecordedAtUtc = At(new DateOnly(2026, 11, 10), 10, 30), RecordedByName = "Dana Director",
                },
                // Yesterday Isla went home and Leo was never checked out; today Leo is in again.
                Event(place.Isla, AttendanceKind.ChildCheckedIn, jan15.AddDays(-1), 8), Event(place.Isla, AttendanceKind.ChildCheckedOut, jan15.AddDays(-1), 16),
                Event(place.Leo, AttendanceKind.ChildCheckedIn, jan15.AddDays(-1), 9), Event(place.Leo, AttendanceKind.ChildCheckedIn, jan15, 9));
            await db.SaveChangesAsync();
        }

        var dashboard = (await Inspections(Director(place), now).DashboardAsync(centre, InspectionRules.DefaultFrom(jan15), jan15))!;

        var isla = Assert.Single(dashboard.Immunizations);
        Assert.Equal((place.Isla.Id, "Isla Campbell", "Tiny Steps", "No immunization record"), (isla.ChildId, isla.ChildName, isla.RoomName, isla.State.Flag));

        Assert.Equal([DocumentKind.ProgramStatement], dashboard.DocumentsMissing);
        Assert.Equal(
            [(DocumentKind.ParentHandbook, place.Isla.Id), (DocumentKind.ParentHandbook, place.Leo.Id)],
            dashboard.DocumentsUnsigned.Select(d => (d.Kind, d.ChildId)));
        Assert.All(dashboard.DocumentsUnsigned, d => Assert.Empty(d.Unsigned));

        var open = Assert.Single(dashboard.Occurrences);
        Assert.Equal((occurrence.Id, CountdownState.Overdue), (open.OccurrenceId, open.Countdown.State));
        Assert.True(open.ItemsLeft > 0);

        Assert.Equal(["No fire drill recorded in December 2026 (O. Reg. 137/15, s. 68(2))."], dashboard.Drills.Select(d => d.Text));
        Assert.Equal([gate.Id], dashboard.Hazards.Select(h => h.HazardId));

        var leo = Assert.Single(dashboard.NotCheckedOut);
        Assert.Equal((place.Leo.Id, jan15.AddDays(-1), "Busy Bees"), (leo.ChildId, leo.Day, leo.RoomName));

        // Once the families are told and the hazard removed, it's no longer listed; a common one never is.
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.System))
        {
            db.Add(new HazardStep
            {
                Id = Guid.NewGuid(), OrganisationId = org, CentreId = centre, HazardId = gate.Id, Kind = HazardStepKind.FamiliesTold,
                Note = "Told.", RecordedAtUtc = now, RecordedByName = "Dana Director",
            });
            await db.SaveChangesAsync();
        }
        Assert.Empty((await Inspections(Director(place), now).DashboardAsync(centre, jan15, jan15))!.Hazards);
    }

    [Fact]
    public async Task OnlyTheCentresManagers_SeeTheDashboard()
    {
        var place = await SavedPlaceAsync("Inspection guarded");
        var other = await SavedPlaceAsync("Inspection elsewhere");
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.System))
        {
            db.Add(Incident(place, place.Isla, At(new DateOnly(2026, 12, 2), 10, 30), signed: false));
            await db.SaveChangesAsync();
        }

        var owner = SignedInDatabase.Person(place.Organisation.Id, Role.Owner, null);
        Assert.Single((await Inspections(owner).DashboardAsync(place.Centre.Id, InspectionRules.DefaultFrom(Today), Today))!.UnsignedIncidents);
        Assert.Equal([place.Centre.Name, place.West.Name], (await Inspections(owner).CentresAsync()).Select(c => c.Name));

        foreach (var user in new[]
        {
            SignedInDatabase.Person(place.Organisation.Id, Role.Educator, place.Centre.Id),
            SignedInDatabase.Person(place.Organisation.Id, Role.Director, place.West.Id),
            SignedInDatabase.Person(other.Organisation.Id, Role.Director, other.Centre.Id),
            SignedInDatabase.Person(other.Organisation.Id, Role.Owner, null),
        })
        {
            var inspections = Inspections(user);
            Assert.Null(await inspections.DashboardAsync(place.Centre.Id, InspectionRules.DefaultFrom(Today), Today));
            Assert.Null(await inspections.TodayAsync(place.Centre.Id));
            Assert.DoesNotContain(place.Centre.Id, (await inspections.CentresAsync()).Select(c => c.Id));
        }

        // The other organisation's own dashboard doesn't reach this one's records.
        var theirs = (await Inspections(SignedInDatabase.Person(other.Organisation.Id, Role.Owner, null))
            .DashboardAsync(other.Centre.Id, InspectionRules.DefaultFrom(Today), Today))!;
        Assert.Empty(theirs.UnsignedIncidents);
    }
}
