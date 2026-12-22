using System.Security.Claims;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Ratios;
using Alaga.Web.Attendance;
using Alaga.Web.Auditing;
using Alaga.Web.Children;
using Alaga.Web.Classroom;
using Alaga.Web.Dashboard;
using Alaga.Web.Identity;
using Alaga.Web.Inspection;
using Alaga.Web.Photos;
using Alaga.Web.Schedule;
using Alaga.Web.Staff;
using Alaga.Web.Tablets;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Tests;

/// <summary>
/// Alberta plan, task 7, against SQL Server: an organisation with a centre in Calgary and one in
/// Toronto. The Calgary centre's staff are recorded with Alberta's kinds and levels; their
/// certificates, first aid and record checks follow Alberta's dates; the centre as a whole is told
/// what is missing; the schedule checks who is on duty; and the tablet learns who counts as
/// qualified, who is under 18 and who may not be alone with children yet. Toronto keeps Ontario's rules.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class AlbertaStaffDatabaseTests(AspireAppFixture fixture)
{
    // Monday, December 14, 2026, 10:00 AM in Calgary (MST, UTC-7).
    private static readonly DateTimeOffset Now = new(2026, 12, 14, 17, 0, 0, TimeSpan.Zero);

    private static readonly DateOnly Today = new(2026, 12, 14);

    private static readonly PhotoLinks Links = new(new EphemeralDataProtectionProvider(), TimeProvider.System);

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed record Place(Organisation Organisation, Centre Calgary, Centre Toronto, Room Bears, Room HomeworkClub, Room TorontoRoom);

    /// <summary>A Calgary centre with a daycare room and an after-school room, and a Toronto centre with a preschool room.</summary>
    private async Task<Place> SavedPlaceAsync(string name)
    {
        var now = DateTimeOffset.UtcNow;
        var organisation = new Organisation { Id = Guid.NewGuid(), Name = name, CreatedAtUtc = now };
        Centre Centre(string city, string province, string zone) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, Name = $"{name} {city}", Province = province, TimeZoneId = zone,
            OpensAt = new TimeOnly(7, 0), ClosesAt = new TimeOnly(18, 0), CreatedAtUtc = now,
        };
        var calgary = Centre("Calgary", Provinces.Alberta, "America/Edmonton");
        var toronto = Centre("Toronto", Provinces.Ontario, "America/Toronto");
        Room Room(Centre centre, string roomName, AgeGroup ageGroup, int capacity) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, Name = roomName, AgeGroup = ageGroup,
            LicensedCapacity = capacity, CreatedAtUtc = now,
        };
        var place = new Place(
            organisation, calgary, toronto, Room(calgary, "Bears", AgeGroup.DayCare3Years, 16), Room(calgary, "Homework club", AgeGroup.OutOfSchoolCare, 30),
            Room(toronto, "Owls", AgeGroup.Preschool, 16));
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        db.AddRange(organisation, calgary, toronto, place.Bears, place.HomeworkClub, place.TorontoRoom);
        await db.SaveChangesAsync();
        return place;
    }

    private static ClaimsPrincipal Owner(Place place) => SignedInDatabase.Person(place.Organisation.Id, Role.Owner, centreId: null, "Olive Owner");

    private StaffService StaffRecords(ClaimsPrincipal user, DateTimeOffset? now = null)
    {
        var (database, currentUser, time) = (new SignedInDatabase(fixture, user), new CurrentUser { User = user }, new FixedTime(now ?? Now));
        return new StaffService(database, currentUser, new ChildrenService(database, currentUser, time, Links, new FileSystemPhotoStore(Path.GetTempPath())), time);
    }

    private StaffCredentialService Credentials(ClaimsPrincipal user, DateTimeOffset? now = null) =>
        new(new SignedInDatabase(fixture, user), new CurrentUser { User = user }, new FixedTime(now ?? Now));

    private InspectionService Inspections(ClaimsPrincipal user) =>
        new(new SignedInDatabase(fixture, user), new CurrentUser { User = user }, new FixedTime(Now));

    private static StaffInput Member(
        Centre centre, string name, StaffKind kind, StaffQualification qualification = StaffQualification.None, string? reference = null,
        DateOnly? start = null, DateOnly? turnsEighteen = null, bool standsIn = false) =>
        new(centre.Id, name, null, null, kind, qualification, reference, start, null, turnsEighteen, standsIn);

    [Fact]
    public async Task AStaffRecord_TakesItsCentresProvincesKindsAndLevels()
    {
        var place = await SavedPlaceAsync("Alberta staff");
        var staff = StaffRecords(Owner(place));
        const string FromTheLists = "Choose a kind of staff and a qualification from the lists.";

        // What only one province has is refused in the other, whatever a form sends.
        foreach (var wrong in new[]
        {
            Member(place.Calgary, "Priya Shah", StaffKind.Employee, StaffQualification.RegisteredEarlyChildhoodEducator),
            Member(place.Calgary, "Priya Shah", StaffKind.StudentEmployee),
            Member(place.Calgary, "Priya Shah", StaffKind.ResourceConsultant),
            Member(place.Toronto, "Priya Shah", StaffKind.Employee, StaffQualification.EarlyChildhoodEducatorLevel2),
        })
        {
            Assert.Equal(FromTheLists, (await Assert.ThrowsAsync<StaffRefusedException>(() => staff.AddAsync(wrong))).Message);
        }

        // An educator is 16 or older on their first day; a volunteer may be younger.
        var turnsSixteenTomorrow = Today.AddDays(1).AddYears(2);
        Assert.Equal(
            "An educator is 16 or older (Alta. Reg. 143/2008, Schedule 1, s. 1). Check the day they turn 18, or choose another kind of staff.",
            (await Assert.ThrowsAsync<StaffRefusedException>(() => staff.AddAsync(Member(place.Calgary, "Noor Ali", StaffKind.Employee, turnsEighteen: turnsSixteenTomorrow)))).Message);
        await staff.AddAsync(Member(place.Calgary, "Noor Ali", StaffKind.Employee, start: Today.AddDays(1), turnsEighteen: turnsSixteenTomorrow));

        var priya = await staff.AddAsync(Member(place.Calgary, "Priya Shah", StaffKind.Employee, StaffQualification.EarlyChildhoodEducatorLevel2, "EC-20417", new(2024, 1, 8), standsIn: true));
        // Only a staff member can take the supervisor's place, so a volunteer isn't recorded as doing so.
        await staff.AddAsync(Member(place.Calgary, "Vera Lund", StaffKind.StudentOrVolunteer, turnsEighteen: new(2028, 5, 2), standsIn: true));

        var calgary = (await staff.LoadAsync()).Single(c => c.CentreId == place.Calgary.Id);
        Assert.Equal(Provinces.Alberta, calgary.Province);
        Assert.Equal(
            [("Noor Ali", StaffKind.Employee, StaffQualification.None, turnsSixteenTomorrow, false),
             ("Priya Shah", StaffKind.Employee, StaffQualification.EarlyChildhoodEducatorLevel2, (DateOnly?)null, true),
             ("Vera Lund", StaffKind.StudentOrVolunteer, StaffQualification.None, new DateOnly(2028, 5, 2), false)],
            calgary.Current.Select(s => (s.FullName, s.Kind, s.Qualification, s.TurnsEighteenOn, s.StandsInForSupervisor)));
        Assert.Equal("3 current staff: 0 at Level 3, 1 at Level 2, 0 at Level 1.", StaffService.SummaryText(calgary));

        // Priya moves to Toronto: her level isn't one Ontario has, and nobody there stands in for the supervisor.
        var inToronto = Member(place.Toronto, "Priya Shah", StaffKind.Employee, StaffQualification.EarlyChildhoodEducatorLevel2, "EC-20417", new(2024, 1, 8), new(2028, 1, 1), true);
        Assert.Equal(FromTheLists, (await Assert.ThrowsAsync<StaffRefusedException>(() => staff.UpdateAsync(priya, inToronto))).Message);
        await staff.UpdateAsync(priya, inToronto with { Qualification = StaffQualification.RegisteredEarlyChildhoodEducator, QualificationReference = "77120" });
        var moved = Assert.Single((await staff.LoadAsync()).Single(c => c.CentreId == place.Toronto.Id).Current);
        Assert.Equal((StaffQualification.RegisteredEarlyChildhoodEducator, null, false), (moved.Qualification, moved.TurnsEighteenOn, moved.StandsInForSupervisor));

        // The audit log has the new fields, each in its own words, and leaves them out where they say nothing.
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        async Task<IReadOnlyList<string>> AddedAsync(string who)
        {
            var id = (await db.Staff.SingleAsync(s => s.FullName == who)).Id.ToString();
            var entry = await db.AuditLog.SingleAsync(e => e.EntityType == "StaffMember" && e.EntityId == id && e.Action == AuditAction.Added);
            return AuditWords.Describe(entry.EntityType, entry.Action, entry.Changes, who, province: Provinces.Alberta).Details;
        }
        Assert.Contains("Takes the supervisor's place: yes", await AddedAsync("Priya Shah"));
        Assert.DoesNotContain(await AddedAsync("Priya Shah"), d => d.StartsWith("Turns 18 on", StringComparison.Ordinal));
        Assert.Contains("Turns 18 on: 2028-05-02", await AddedAsync("Vera Lund"));
        Assert.DoesNotContain(await AddedAsync("Vera Lund"), d => d.StartsWith("Takes the supervisor's place", StringComparison.Ordinal));
    }

    [Fact]
    public async Task CertificatesFirstAidAndChecks_FollowAlbertasDates_AndTorontosFollowOntarios()
    {
        var place = await SavedPlaceAsync("Alberta credentials");
        var staff = StaffRecords(Owner(place));
        var credentials = Credentials(Owner(place));
        var grace = await staff.AddAsync(Member(place.Calgary, "Grace Mensah", StaffKind.Employee, StaffQualification.EarlyChildhoodEducatorLevel1, start: new(2023, 9, 5)));
        // Sam started four weeks ago, with nothing yet.
        var sam = await staff.AddAsync(Member(place.Calgary, "Sam Rivera", StaffKind.Employee, start: Today.AddDays(-28)));
        var tara = await staff.AddAsync(Member(place.Toronto, "Tara Quinn", StaffKind.Employee, start: new(2023, 9, 5)));

        // Alberta has neither Ontario's registration nor its yearly declaration, and Ontario no certificate.
        foreach (var kind in new[] { StaffCredentialKind.EceRegistration, StaffCredentialKind.OffenceDeclaration })
        {
            Assert.Equal(["Choose the credential."], await credentials.RecordAsync(grace, new(kind, Today, null, null, null)));
        }
        Assert.Equal(["Choose the credential."], await credentials.RecordAsync(tara, new(StaffCredentialKind.EceCertificate, Today, null, null, null)));

        // A certificate may have an expiry or none; a first aid certificate has one; a check never does.
        Assert.Equal(["The expiry must come after the day on the credential."], await credentials.RecordAsync(grace, new(StaffCredentialKind.EceCertificate, Today, Today, null, null)));
        Assert.Empty(await credentials.RecordAsync(grace, new(StaffCredentialKind.EceCertificate, new(2023, 8, 1), null, "EC-11873", null)));
        Assert.Equal(["Enter the day the certificate expires, as printed on it."], await credentials.RecordAsync(grace, new(StaffCredentialKind.FirstAid, Today, null, null, null)));
        Assert.Empty(await credentials.RecordAsync(grace, new(StaffCredentialKind.FirstAid, new(2026, 2, 10), new(2029, 2, 10), null, null)));
        Assert.Equal(["A check or a declaration has no expiry to enter: Alaga works out when the next is due."],
            await credentials.RecordAsync(grace, new(StaffCredentialKind.VulnerableSectorCheck, new(2023, 12, 20), new(2026, 12, 20), null, null)));

        // The same check at each centre: due again after three years in Alberta, five in Ontario.
        foreach (var member in new[] { grace, tara })
        {
            Assert.Empty(await credentials.RecordAsync(member, new(StaffCredentialKind.VulnerableSectorCheck, new(2023, 12, 20), null, null, null)));
        }
        StaffCredentialKind[] albertas = [StaffCredentialKind.EceCertificate, StaffCredentialKind.FirstAid, StaffCredentialKind.VulnerableSectorCheck];
        var graces = (await credentials.ForAsync(grace))!;
        Assert.Equal((Provinces.Alberta, "America/Edmonton"), (graces.Province, graces.TimeZoneId));
        Assert.Equal(albertas, graces.States.Select(s => s.Kind));
        Assert.Equal(
            ["Level 1, with no expiry date.", "Valid until February 10, 2029.", "A new check is due by December 20, 2026."],
            graces.States.Select(s => s.Text));
        var taras = (await credentials.ForAsync(tara))!;
        Assert.Equal(Provinces.Ontario, taras.Province);
        Assert.Equal("Dated December 20, 2023; a new check is due by December 20, 2028.", taras.States.Single(s => s.Kind == StaffCredentialKind.VulnerableSectorCheck).Text);

        // Sam's own deadlines, from the first day: eight weeks for the check, six months for Level 1.
        var sams = (await credentials.ForAsync(sam))!;
        Assert.Equal(albertas, sams.States.Select(s => s.Kind));
        Assert.Equal([Today.AddDays(-28).AddMonths(6), null, Today.AddDays(28)], sams.States.Select(s => s.DueOn));

        async Task<Dictionary<string, IReadOnlyList<string?>>> FlagsAsync(DateTimeOffset now) => (await Credentials(Owner(place), now).AlertsAsync())
            .ToDictionary(a => a.FullName, a => (IReadOnlyList<string?>)a.Flagged.Select(f => f.Flag).ToList());
        var flags = await FlagsAsync(Now);
        Assert.Equal(["Record check: due December 20, 2026"], flags["Grace Mensah"]);
        Assert.Equal(["Record check: due January 11, 2027"], flags["Sam Rivera"]);
        Assert.Equal(["First aid: missing", "Offence declaration: overdue"], flags["Tara Quinn"]);

        // In June the check and the first certificate are both late for Sam.
        flags = await FlagsAsync(new(2027, 6, 14, 17, 0, 0, TimeSpan.Zero));
        Assert.Equal(["Record check: overdue"], flags["Grace Mensah"]);
        Assert.Equal(["Certificate: overdue", "Record check: overdue"], flags["Sam Rivera"]);

        // The log names each credential in the province's words.
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        var recorded = await db.AuditLog.Where(e => e.EntityType == "StaffCredential").OrderBy(e => e.Id).ToListAsync();
        Assert.Contains(
            "Early childhood educator certificate", AuditWords.Describe(recorded[0].EntityType, recorded[0].Action, recorded[0].Changes, "Grace Mensah", province: Provinces.Alberta).Details);

        // The database holds to the same: no expiry before the certificate, and none missing on first aid.
        foreach (var (kind, expires) in new[] { (StaffCredentialKind.EceCertificate, (DateOnly?)Today), (StaffCredentialKind.FirstAid, null) })
        {
            db.StaffCredentials.Add(new StaffCredential
            {
                Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, StaffMemberId = grace, Kind = kind, IssuedOn = Today, ExpiresOn = expires,
                RecordedAtUtc = Now, RecordedByName = "Test",
            });
            var refused = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            Assert.Contains("CK_StaffCredentials_ExpiresOn", refused.InnerException?.Message);
            db.ChangeTracker.Clear();
        }
    }

    [Fact]
    public async Task TheCentreAsAWhole_IsAskedForASupervisorAtLevel3_AndFirstAidForOneInTwo()
    {
        var place = await SavedPlaceAsync("Alberta centre lines");
        var staff = StaffRecords(Owner(place));
        var credentials = Credentials(Owner(place));
        var started = new DateOnly(2024, 1, 8);
        var priya = await staff.AddAsync(Member(place.Calgary, "Priya Shah", StaffKind.Supervisor, StaffQualification.EarlyChildhoodEducatorLevel2, "EC-1", started));
        var educators = new List<Guid>();
        foreach (var name in new[] { "Ann Low", "Ben Low", "Cat Low" })
        {
            educators.Add(await staff.AddAsync(Member(place.Calgary, name, StaffKind.Employee, StaffQualification.EarlyChildhoodEducatorLevel1, $"EC-{name[0]}", started)));
        }
        // Everyone has a recent record check; one educator has first aid, and so has the supervisor, who isn't one of them.
        foreach (var member in educators.Append(priya))
        {
            Assert.Empty(await credentials.RecordAsync(member, new(StaffCredentialKind.VulnerableSectorCheck, new(2026, 1, 5), null, null, null)));
        }
        foreach (var member in new[] { educators[0], priya })
        {
            Assert.Empty(await credentials.RecordAsync(member, new(StaffCredentialKind.FirstAid, new(2025, 3, 1), new(2028, 3, 1), null, null)));
        }
        const string NoSupervisor = "No program supervisor at Level 3 is on staff. Daycare and out-of-school care must employ one (Alta. Reg. 143/2008, Schedule 1, s. 26(1) and (3)).";
        const string FirstAid = "First aid: valid certificates on file for {0} of 3 educators; at least 2 needed (Alta. Reg. 143/2008, Schedule 1, s. 25(1)(b)).";
        static string Has(string text, int count) => text.Replace("{0}", count.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);

        var centres = (await staff.LoadAsync()).ToDictionary(c => c.CentreId);
        Assert.Equal([new(NoSupervisor, true), new(Has(FirstAid, 1), true)], centres[place.Calgary.Id].Lines);
        Assert.Empty(centres[place.Toronto.Id].Lines);

        // The same two are gaps for an inspection and count on the organisation's page, with Priya's own flag.
        var dashboard = (await Inspections(Owner(place)).DashboardAsync(place.Calgary.Id, Today, Today))!;
        Assert.Equal([NoSupervisor, Has(FirstAid, 1)], dashboard.Staffing.Select(l => l.Text));
        Assert.Equal(["Certificate: missing"], Assert.Single(dashboard.Credentials).Flagged.Select(f => f.Flag));
        // The missed fire drill is only known once there has been one, and Alberta has no other records to look for here.
        Assert.Equal(3, dashboard.Count);
        var overview = (await new OrganisationDashboardService(
            new SignedInDatabase(fixture, Owner(place)), new CurrentUser { User = Owner(place) }, new FixedTime(Now), Inspections(Owner(place))).CentresAsync())
            .Single(c => c.CentreId == place.Calgary.Id);
        Assert.Equal((3, 3), (overview.StaffChecks, overview.InspectionGaps));

        // Level 3 for Priya and one more certificate put both right.
        await staff.UpdateAsync(priya, Member(place.Calgary, "Priya Shah", StaffKind.Supervisor, StaffQualification.EarlyChildhoodEducatorLevel3, "EC-1", started));
        Assert.Empty(await credentials.RecordAsync(educators[1], new(StaffCredentialKind.FirstAid, new(2024, 1, 20), new(2026, 12, 14), null, null)));
        Assert.Equal([new(Has(FirstAid, 2), false)], (await staff.LoadAsync()).Single(c => c.CentreId == place.Calgary.Id).Lines);
        dashboard = (await Inspections(Owner(place)).DashboardAsync(place.Calgary.Id, Today, Today))!;
        Assert.Equal((0, 0), (dashboard.Staffing.Count, dashboard.Count));

        // Ben's was valid through today. Tomorrow it isn't, so the centre is short again, and his is flagged.
        var tomorrow = Now.AddDays(1);
        Assert.Equal([new(Has(FirstAid, 1), true)], (await StaffRecords(Owner(place), tomorrow).LoadAsync()).Single(c => c.CentreId == place.Calgary.Id).Lines);
        var flagged = Assert.Single(await Credentials(Owner(place), tomorrow).AlertsAsync(), a => a.CentreId == place.Calgary.Id);
        Assert.Equal(("Ben Low", "First aid: overdue"), (flagged.FullName, Assert.Single(flagged.Flagged).Flag));

        // Another organisation's owner, and this one's Toronto director, see nothing of Calgary's.
        var stranger = await SavedPlaceAsync("Alberta centre lines elsewhere");
        foreach (var outsider in new[] { Owner(stranger), SignedInDatabase.Person(place.Organisation.Id, Role.Director, place.Toronto.Id) })
        {
            Assert.DoesNotContain(await StaffRecords(outsider).LoadAsync(), c => c.CentreId == place.Calgary.Id);
            Assert.Null(await Credentials(outsider).ForAsync(priya));
            Assert.Null(await Inspections(outsider).DashboardAsync(place.Calgary.Id, Today, Today));
        }
    }

    /// <summary>
    /// One Tuesday: nine children in the daycare room all day and three in the after-school room
    /// from 3:00 PM. Who is on shift changes over the day, and each rule is broken in turn.
    /// </summary>
    [Fact]
    public async Task TheSchedule_ChecksWhoIsOnDuty_HourByHour()
    {
        var place = await SavedPlaceAsync("Alberta schedule");
        var staff = StaffRecords(Owner(place));
        var credentials = Credentials(Owner(place));
        var started = new DateOnly(2024, 1, 8);
        var tuesday = new DateOnly(2026, 12, 22);
        var priya = await staff.AddAsync(Member(place.Calgary, "Priya Shah", StaffKind.Supervisor, StaffQualification.EarlyChildhoodEducatorLevel3, "EC-1", started));
        var ann = await staff.AddAsync(Member(place.Calgary, "Ann Low", StaffKind.Employee, StaffQualification.EarlyChildhoodEducatorLevel2, "EC-2", started, standsIn: true));
        var ben = await staff.AddAsync(Member(place.Calgary, "Ben Low", StaffKind.Employee, StaffQualification.EarlyChildhoodEducatorLevel1, "EC-3", started));
        // Noor turns 18 on the Wednesday, so is still 17 that day.
        var noor = await staff.AddAsync(Member(place.Calgary, "Noor Ali", StaffKind.Employee, StaffQualification.EarlyChildhoodEducatorLevel1, "EC-4", new(2026, 9, 1), tuesday.AddDays(1)));
        // Ann's first aid runs out the day before; Ben's is valid.
        Assert.Empty(await credentials.RecordAsync(ann, new(StaffCredentialKind.FirstAid, new(2023, 12, 21), tuesday.AddDays(-1), null, null)));
        Assert.Empty(await credentials.RecordAsync(ben, new(StaffCredentialKind.FirstAid, new(2025, 3, 1), new(2028, 3, 1), null, null)));

        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id)))
        {
            void Children(Room room, int count, DateOnly born, TimeOnly arrives, TimeOnly leaves)
            {
                for (var i = 0; i < count; i++)
                {
                    var child = new Child
                    {
                        Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, CentreId = place.Calgary.Id, RoomId = room.Id,
                        FirstName = $"{room.Name[0]}{i}", LastName = "Test", DateOfBirth = born, CreatedAtUtc = Now,
                    };
                    var week = new ChildSchedule
                    {
                        Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, ChildId = child.Id, StartsOn = new(2026, 1, 5),
                        RecordedAtUtc = Now, RecordedByName = "Olive Owner",
                    };
                    week.Set(DayOfWeek.Tuesday, (arrives, leaves));
                    db.AddRange(child, week);
                }
            }
            Children(place.Bears, 9, new(2023, 6, 1), new(8, 0), new(17, 0));
            Children(place.HomeworkClub, 3, new(2018, 6, 1), new(15, 0), new(17, 0));
            await db.SaveChangesAsync();
        }
        var schedule = new ScheduleService(new SignedInDatabase(fixture, Owner(place)), new CurrentUser { User = Owner(place) }, new FixedTime(Now));
        foreach (var (member, room, starts, ends) in new[]
        {
            (priya, (Room?)null, "8:00", "12:00"),
            (ann, place.Bears, "9:00", "15:00"),
            (ben, place.Bears, "8:00", "16:00"),
            (noor, place.Bears, "10:00", "17:00"),
        })
        {
            Assert.Empty(await schedule.AddAsync(place.Calgary.Id, new ShiftInput(member, tuesday, room?.Id, TimeOnly.Parse(starts), TimeOnly.Parse(ends), 0)));
        }

        var week = (await schedule.WeekAsync(place.Calgary.Id, tuesday))!;
        Assert.Equal(Provinces.Alberta, week.Province);
        var day = week.Checks.Single(c => c.Day == tuesday);
        string Row(string name) => string.Join(" ", day.Staffing.Single(s => s.Name == name).Hours.Select(h => h is null ? "-" : $"{h.Have}/{h.Needed}{(h.Breaks ? "!" : "")}"));
        Assert.Equal(
            ["Daycare: Level 2 or higher", "Out-of-school care: Level 2 or higher", "Supervisor, or someone in their place", "First aid", "An adult at Level 2 or higher for each person under 18"],
            day.Staffing.Select(s => s.Name));
        // From 7 AM to 6 PM. One in three from 8:30 to 4:30: Ben alone at 8, then Ann beside him, then Noor alone from 4.
        Assert.Equal("- 0/1! 1/1 1/1 1/1 1/1 1/1 1/1 0/1! 0/1! -", Row("Daycare: Level 2 or higher"));
        // Nobody is planned in the after-school room, which its ratio flags: there is no share of nobody.
        Assert.Equal("- - - - - - - - - - -", Row("Out-of-school care: Level 2 or higher"));
        // Priya until noon, then Ann, who stands in, until 3.
        Assert.Equal("- 1/1 2/1 2/1 2/1 1/1 1/1 1/1 0/1! 0/1! -", Row("Supervisor, or someone in their place"));
        // Ben until 4. Ann's certificate has run out by that day.
        Assert.Equal("- 1/1 1/1 1/1 1/1 1/1 1/1 1/1 1/1 0/1! -", Row("First aid"));
        // Noor is 17 from 10 to 5; Priya and Ann can supervise until Ann leaves at 3.
        Assert.Equal("- - - 2/1 2/1 1/1 1/1 1/1 0/1! 0/1! -", Row("An adult at Level 2 or higher for each person under 18"));
        Assert.True(day.Breaks);
        // Under the table, hour after hour with the same problem is one stretch, with its rule.
        Assert.Equal(
            ["8:00 to 9:00", "15:00 to 16:00", "15:00 to 17:00", "15:00 to 17:00", "16:00 to 17:00", "16:00 to 17:00"],
            day.StaffingGaps.Select(g => $"{g.From:H:mm} to {g.To:H:mm}"));
        Assert.Contains(
            new StaffingGap(new(15, 0), new(17, 0), "Neither the program supervisor nor anyone designated to take their place is on duty. Alta. Reg. 143/2008, Schedule 1, s. 26(1) to (4)."),
            day.StaffingGaps);

        // On her birthday Noor is an adult: the row is gone. A Toronto week has none of these rules.
        Assert.Empty(await schedule.AddAsync(place.Calgary.Id, new ShiftInput(noor, tuesday.AddDays(1), place.Bears.Id, new(8, 0), new(16, 0), 0)));
        week = (await schedule.WeekAsync(place.Calgary.Id, tuesday))!;
        Assert.DoesNotContain(week.Checks.Single(c => c.Day == tuesday.AddDays(1)).Staffing, s => s.Name.Contains("under 18", StringComparison.Ordinal));
        Assert.All((await schedule.WeekAsync(place.Toronto.Id, tuesday))!.Checks, c => Assert.Empty(c.Staffing));
    }

    private static readonly IPasswordHasher<StaffMember> Hasher = new PasswordHasher<StaffMember>();

    [Fact]
    public async Task TheTablet_KnowsWhoCountsAsQualified_WhoIsUnder18_AndWhoMayNotBeAloneYet()
    {
        var place = await SavedPlaceAsync("Alberta tablet staff");
        // A tablet unlocks by the real clock.
        var now = DateTimeOffset.UtcNow;
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, TimeZoneInfo.FindSystemTimeZoneById("America/Edmonton")).DateTime);
        var staff = StaffRecords(Owner(place), now);
        var credentials = Credentials(Owner(place), now);
        var ann = await staff.AddAsync(Member(place.Calgary, "Ann Low", StaffKind.Employee, StaffQualification.EarlyChildhoodEducatorLevel2, "EC-2", today.AddYears(-2)));
        await staff.AddAsync(Member(place.Calgary, "Ben Low", StaffKind.Employee, StaffQualification.EarlyChildhoodEducatorLevel1, "EC-3", today.AddYears(-2)));
        // New this month: Cat has Level 1 and her check, Dov Level 1 and no check, Eli a check and no certificate.
        var cat = await staff.AddAsync(Member(place.Calgary, "Cat Low", StaffKind.Employee, StaffQualification.EarlyChildhoodEducatorLevel1, "EC-4", today.AddDays(-10)));
        await staff.AddAsync(Member(place.Calgary, "Dov Low", StaffKind.Employee, StaffQualification.EarlyChildhoodEducatorLevel1, "EC-5", today.AddDays(-10)));
        var eli = await staff.AddAsync(Member(place.Calgary, "Eli Low", StaffKind.Employee, start: today.AddDays(-10)));
        await staff.AddAsync(Member(place.Calgary, "Noor Ali", StaffKind.Employee, StaffQualification.EarlyChildhoodEducatorLevel1, "EC-6", today.AddYears(-1), today.AddDays(1)));
        await staff.AddAsync(Member(place.Calgary, "Pat Cook", StaffKind.Other));
        foreach (var member in new[] { cat, eli })
        {
            Assert.Empty(await credentials.RecordAsync(member, new(StaffCredentialKind.VulnerableSectorCheck, today.AddDays(-20), null, null, null)));
        }

        var director = SignedInDatabase.Person(place.Organisation.Id, Role.Director, centreId: null, "Test director");
        var tablets = new TabletService(new SignedInDatabase(fixture, director), await fixture.DatabaseOptionsAsync(), new CurrentUser { User = director }, Hasher, TimeProvider.System);
        var tablet = (await tablets.IdentifyAsync(await tablets.RegisterAsync(place.Calgary.Id, "Bears tablet")))!;
        await tablets.SetPinAsync(ann, "2468");
        var unlocked = (await tablets.UnlockAsync(tablet, ann, "2468")).Principal!;
        var (database, currentUser) = (new SignedInDatabase(fixture, unlocked), new CurrentUser { User = unlocked });
        var store = new ServerClassroomStore(
            database, currentUser, new AttendanceService(database, currentUser, TimeProvider.System),
            new TabletService(database, await fixture.DatabaseOptionsAsync(), currentUser, Hasher, TimeProvider.System));

        var day = await store.LoadDayAsync();

        Assert.Equal(
            [("Ann Low", true, true, true), ("Ben Low", false, true, true), ("Cat Low", false, true, true), ("Dov Low", false, true, false),
             ("Eli Low", false, true, false), ("Noor Ali", false, false, false)],
            day.Staff.Select(s => (s.Name, s.IsQualified, s.IsAdult, s.MayBeAlone)));
        Assert.Equal((Provinces.Alberta, true), (day.Rules.Province, day.Rules.OnDutyRules));
        var daycare = day.Rules.For(AgeGroup.DayCare3Years);
        Assert.Equal((1, 3, new TimeOnly(8, 30), new TimeOnly(16, 30)), (daycare.QualifiedStaff, daycare.QualifiedStaffOf, daycare.QualifiedFrom, daycare.QualifiedUntil));
        var afterSchool = day.Rules.For(AgeGroup.OutOfSchoolCare);
        Assert.Equal((1, 4, null, null), (afterSchool.QualifiedStaff, afterSchool.QualifiedStaffOf, afterSchool.QualifiedFrom, afterSchool.QualifiedUntil));
    }
}
