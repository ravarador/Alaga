using System.Security.Claims;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Web.Auditing;
using Alaga.Web.Identity;
using Alaga.Web.Planner;
using Alaga.Web.Schedule;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Tests;

/// <summary>
/// Milestone 3.4, task 2: staff shifts against SQL Server. The director plans next week's shifts
/// and sees each person's hours; overlapping shifts are refused, as are shifts in another centre's
/// room; copying the week before fills only what is free, for staff still working; a passed shift
/// stays. Educators, another centre's director and another organisation can't plan or see them.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class ScheduleDatabaseTests(AspireAppFixture fixture)
{
    private sealed record Place(Organisation Organisation, Centre Centre, Centre West, Room Bees, Room WestRoom, StaffMember Grace, StaffMember Liam, StaffMember Sam);

    private static DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("America/Toronto")).DateTime);

    private static DateOnly NextMonday => PlannerRules.MondayOf(Today).AddDays(7);

    /// <summary>A centre with Grace and Liam, and Sam, who leaves at the end of next week; a second centre with a room.</summary>
    private async Task<Place> SavedPlaceAsync(string name)
    {
        var now = DateTimeOffset.UtcNow;
        var organisation = new Organisation { Id = Guid.NewGuid(), Name = name, CreatedAtUtc = now };
        var centre = new Centre { Id = Guid.NewGuid(), OrganisationId = organisation.Id, Name = $"{name} main", CreatedAtUtc = now };
        var west = new Centre { Id = Guid.NewGuid(), OrganisationId = organisation.Id, Name = $"{name} west", CreatedAtUtc = now };
        Room NewRoom(Centre c, string roomName) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = c.Id, Name = roomName, AgeGroup = AgeGroup.Toddler, LicensedCapacity = 15, CreatedAtUtc = now,
        };
        StaffMember Member(string fullName, DateOnly? end = null) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, FullName = fullName, Kind = StaffKind.Employee,
            StartDate = new DateOnly(2024, 1, 8), EndDate = end, CreatedAtUtc = now,
        };
        var place = new Place(organisation, centre, west, NewRoom(centre, "Busy Bees"), NewRoom(west, "West room"),
            Member("Grace Mensah"), Member("Liam Fraser"), Member("Sam Rivera", NextMonday.AddDays(4)));
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        db.AddRange(organisation, centre, west, place.Bees, place.WestRoom, place.Grace, place.Liam, place.Sam);
        await db.SaveChangesAsync();
        return place;
    }

    private ScheduleService Schedule(ClaimsPrincipal user) =>
        new(new SignedInDatabase(fixture, user), new CurrentUser { User = user }, TimeProvider.System);

    private static ClaimsPrincipal Director(Place place) => SignedInDatabase.Person(place.Organisation.Id, Role.Director, place.Centre.Id, "Dana Director");

    private static ShiftInput Shift(StaffMember member, DateOnly day, Room? room, string starts = "07:00", string ends = "15:00", int breakMinutes = 30) =>
        new(member.Id, day, room?.Id, TimeOnly.Parse(starts), TimeOnly.Parse(ends), breakMinutes);

    [Fact]
    public async Task TheDirector_PlansNextWeek_AndSeesEachPersonsHours()
    {
        var place = await SavedPlaceAsync("Schedule week");
        var director = Schedule(Director(place));
        Assert.Equal([place.Centre.Name], (await director.CentresAsync()).Select(c => c.Name));

        Assert.Empty(await director.AddAsync(place.Centre.Id, Shift(place.Grace, NextMonday, place.Bees)));
        Assert.Empty(await director.AddAsync(place.Centre.Id, Shift(place.Grace, NextMonday.AddDays(1), place.Bees, "09:00", "17:00", 60)));
        // A shift in no room (the office), and one after another the same day.
        Assert.Empty(await director.AddAsync(place.Centre.Id, Shift(place.Liam, NextMonday, null, "07:00", "11:00", 0)));
        Assert.Empty(await director.AddAsync(place.Centre.Id, Shift(place.Liam, NextMonday, place.Bees, "11:00", "15:00", 0)));
        Assert.Equal(["Liam Fraser already works 11:00 AM to 3:00 PM that day."],
            await director.AddAsync(place.Centre.Id, Shift(place.Liam, NextMonday, place.Bees, "14:00", "18:00", 0)));
        Assert.Equal(["Choose a room at this centre, or no room."],
            await director.AddAsync(place.Centre.Id, Shift(place.Liam, NextMonday.AddDays(2), place.WestRoom)));
        // Dana directs the main centre only.
        Assert.Equal([ScheduleService.CentreNotFound], await director.AddAsync(place.West.Id, Shift(place.Liam, NextMonday.AddDays(2), place.WestRoom)));

        var week = await director.WeekAsync(place.Centre.Id, day: null);
        Assert.Equal((NextMonday, Today), (week!.Monday, week.Today));
        Assert.Equal(["Grace Mensah", "Liam Fraser", "Sam Rivera"], week.Staff.Select(s => s.FullName));
        Assert.Equal(["14 h 30 min", "8 h", "0 h"], week.Staff.Select(s => ScheduleRules.Hours(s.Minutes)));
        Assert.Equal(["No room, 7:00 AM to 11:00 AM", "Busy Bees, 11:00 AM to 3:00 PM"], week.Staff[1].Shifts.Select(s => s.Text));
        Assert.Equal([], (await director.WeekAsync(place.Centre.Id, NextMonday.AddDays(7)))!.Shifts.Select(s => s.Text));

        // Taken off again: the audit log names whose shift it was.
        var liamsOffice = week.Staff[1].Shifts[0];
        Assert.Null(await director.RemoveAsync(liamsOffice.Id));
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        var entries = await db.AuditLog.Where(e => e.EntityType == "StaffShift" && e.EntityId == liamsOffice.Id.ToString()).OrderBy(e => e.Id).ToListAsync();
        Assert.Equal(["Shift planned: Liam Fraser", "Shift removed: Liam Fraser"],
            entries.Select(e => AuditWords.Describe(e.EntityType, e.Action, e.Changes, "Liam Fraser").Summary));
        Assert.Equal([$"Day: {PlannerRules.Day(NextMonday)}", "From 7:00 AM to 11:00 AM"],
            AuditWords.Describe(entries[0].EntityType, entries[0].Action, entries[0].Changes, "Liam Fraser").Details);
        Assert.All(entries, e => Assert.Equal("Dana Director", e.ActorName));
    }

    [Fact]
    public async Task CopyingTheWeekBefore_FillsWhatIsFree_ForStaffStillWorking_AndAPassedShiftStays()
    {
        var place = await SavedPlaceAsync("Schedule copy");
        var director = Schedule(Director(place));
        foreach (var day in Enumerable.Range(0, 5).Select(NextMonday.AddDays))
        {
            Assert.Empty(await director.AddAsync(place.Centre.Id, Shift(place.Grace, day, place.Bees)));
            Assert.Empty(await director.AddAsync(place.Centre.Id, Shift(place.Sam, day, null, "12:00", "16:00", 0)));
        }
        var after = NextMonday.AddDays(7);
        // Grace's Tuesday the week after is planned already.
        Assert.Empty(await director.AddAsync(place.Centre.Id, Shift(place.Grace, after.AddDays(1), place.Bees, "10:00", "18:00")));

        var copied = await director.CopyWeekBeforeAsync(place.Centre.Id, after);
        Assert.Equal((4, 0), (copied!.Count, copied.ClosedDays.Count));
        var week = await director.WeekAsync(place.Centre.Id, after);
        Assert.Equal(5, week!.Staff.Single(s => s.FullName == "Grace Mensah").Shifts.Count);
        Assert.Equal("Busy Bees, 10:00 AM to 6:00 PM, 30 min break", week.Staff.Single(s => s.FullName == "Grace Mensah").Shifts[1].Text);
        // Sam has left by then.
        Assert.DoesNotContain(week.Staff, s => s.FullName == "Sam Rivera");
        Assert.Equal(0, (await director.CopyWeekBeforeAsync(place.Centre.Id, after))!.Count);

        // A shift whose day has passed can't be removed.
        Guid passed;
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id)))
        {
            passed = Guid.NewGuid();
            db.StaffShifts.Add(new StaffShift
            {
                Id = passed, OrganisationId = place.Organisation.Id, CentreId = place.Centre.Id, StaffMemberId = place.Liam.Id, Day = Today.AddDays(-1),
                StartsAt = new TimeOnly(7, 0), EndsAt = new TimeOnly(15, 0), BreakMinutes = 30, PlannedAtUtc = DateTimeOffset.UtcNow, PlannedByName = "Test",
            });
            await db.SaveChangesAsync();
        }
        Assert.Equal(ScheduleService.ShiftPassed, await director.RemoveAsync(passed));

        // The database refuses a break as long as the shift.
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id)))
        {
            db.StaffShifts.Add(new StaffShift
            {
                Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, CentreId = place.Centre.Id, StaffMemberId = place.Liam.Id, Day = after,
                StartsAt = new TimeOnly(7, 0), EndsAt = new TimeOnly(8, 0), BreakMinutes = 60, PlannedAtUtc = DateTimeOffset.UtcNow, PlannedByName = "Test",
            });
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        }
    }

    [Fact]
    public async Task Educators_AnotherCentresDirector_AndAnotherOrganisation_CantPlanOrSeeShifts()
    {
        var place = await SavedPlaceAsync("Schedule guarded");
        var other = await SavedPlaceAsync("Schedule elsewhere");
        var director = Schedule(Director(place));
        Assert.Empty(await director.AddAsync(place.Centre.Id, Shift(place.Grace, NextMonday, place.Bees)));
        var shiftId = (await director.WeekAsync(place.Centre.Id, null))!.Shifts.Single().Id;

        foreach (var outsider in new[]
        {
            SignedInDatabase.Person(place.Organisation.Id, Role.Educator, place.Centre.Id),
            SignedInDatabase.Person(place.Organisation.Id, Role.Director, place.West.Id),
            Director(other),
        })
        {
            var schedule = Schedule(outsider);
            Assert.DoesNotContain(await schedule.CentresAsync(), c => c.Id == place.Centre.Id);
            Assert.Null(await schedule.WeekAsync(place.Centre.Id, null));
            Assert.Equal([ScheduleService.CentreNotFound], await schedule.AddAsync(place.Centre.Id, Shift(place.Liam, NextMonday, place.Bees)));
            Assert.Equal(ScheduleService.ShiftNotFound, await schedule.RemoveAsync(shiftId));
            Assert.Null(await schedule.CopyWeekBeforeAsync(place.Centre.Id, NextMonday.AddDays(7)));
        }

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(other.Organisation.Id));
        Assert.Equal(0, await db.StaffShifts.CountAsync(s => s.CentreId == place.Centre.Id));
        db.StaffShifts.Add(new StaffShift
        {
            Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, CentreId = place.Centre.Id, StaffMemberId = place.Liam.Id, Day = NextMonday,
            StartsAt = new TimeOnly(7, 0), EndsAt = new TimeOnly(15, 0), BreakMinutes = 30, PlannedAtUtc = DateTimeOffset.UtcNow, PlannedByName = "Outsider",
        });
        await Assert.ThrowsAsync<TenantViolationException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task TheWeek_ChecksEachHour_AgainstTheChildrensUsualWeeks()
    {
        // Milestone 3.4, task 3: six toddlers come Monday to Friday, 10:00 to 2:00; Ava has no week.
        var place = await SavedPlaceAsync("Schedule check");
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.System))
        {
            var now = DateTimeOffset.UtcNow;
            foreach (var i in Enumerable.Range(1, 7))
            {
                var child = new Child
                {
                    Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, CentreId = place.Centre.Id, RoomId = place.Bees.Id,
                    FirstName = i == 7 ? "Ava" : $"Toddler{i}", LastName = "Test", DateOfBirth = Today.AddMonths(-24), StartDate = Today.AddMonths(-1), CreatedAtUtc = now,
                };
                db.Children.Add(child);
                if (i < 7)
                {
                    var usual = new ChildSchedule
                    {
                        Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, ChildId = child.Id, StartsOn = Today.AddMonths(-1), RecordedAtUtc = now, RecordedByName = "Test",
                    };
                    foreach (var day in new[] { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday })
                    {
                        usual.Set(day, (new TimeOnly(10, 0), new TimeOnly(14, 0)));
                    }
                    db.ChildSchedules.Add(usual);
                }
            }
            await db.SaveChangesAsync();
        }
        var director = Schedule(Director(place));
        Assert.Empty(await director.AddAsync(place.Centre.Id, Shift(place.Grace, NextMonday, place.Bees, "07:00", "15:00")));
        Assert.Empty(await director.AddAsync(place.Centre.Id, Shift(place.Liam, NextMonday, place.Bees, "12:00", "17:00", 0)));

        var week = await director.WeekAsync(place.Centre.Id, null);
        Assert.Equal(["Ava Test"], week!.Uncounted);
        Assert.Equal(5, week.Checks.Count);
        var monday = week.Checks[0];
        var bees = monday.Rooms.Single(r => r.RoomName == "Busy Bees").Hours;
        // The centre has no opening hours set, so 7 AM to 6 PM is checked.
        Assert.Equal(["10 AM", "11 AM"], bees.Where(h => h.Breaks).Select(h => h.Label));
        Assert.Equal((6, 1, 2), (bees[3].Children, bees[3].CountingStaff, bees[3].StaffRequired));
        Assert.Equal(["10 AM", "11 AM"], monday.Premises.Where(h => h.Breaks).Select(h => h.Label));
        // Tuesday has no shifts at all: every hour with children breaks.
        Assert.Equal(["10 AM", "11 AM", "12 PM", "1 PM"], week.Checks[1].Rooms.Single(r => r.RoomName == "Busy Bees").Hours.Where(h => h.Breaks).Select(h => h.Label));
    }
    [Fact]
    public async Task AShiftAfterTheLastDay_IsFlagged_AndNotCountedAsAnAdultOnThePremises()
    {
        // QA BUG-005 (SUS-011): Sam's shifts were planned, then his last day was set to next Monday.
        var place = await SavedPlaceAsync("Schedule last day");
        var director = Schedule(Director(place));
        Assert.Empty(await director.AddAsync(place.Centre.Id, Shift(place.Grace, NextMonday.AddDays(2), place.Bees, "09:00", "14:00", 0)));
        foreach (var day in new[] { NextMonday, NextMonday.AddDays(2) })
        {
            Assert.Empty(await director.AddAsync(place.Centre.Id, Shift(place.Sam, day, null, "09:00", "14:00", 0)));
        }
        var before = await director.WeekAsync(place.Centre.Id, null);
        Assert.Empty(before!.Away);
        Assert.Equal(2, before.Checks[2].Premises.Single(h => h.Label == "10 AM").CountingStaff);

        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.System))
        {
            (await db.Staff.SingleAsync(s => s.Id == place.Sam.Id)).EndDate = NextMonday;
            await db.SaveChangesAsync();
        }

        var week = await director.WeekAsync(place.Centre.Id, null);
        // Still listed with both shifts; only Wednesday's, after the last day, is flagged.
        var sam = week!.Staff.Single(s => s.Id == place.Sam.Id);
        Assert.Equal(2, sam.Shifts.Count);
        Assert.Equal([(place.Sam.Id, NextMonday.AddDays(2))], week.Away.Select(s => (s.StaffId, s.Day)));
        Assert.True(sam.HasLeftBy(NextMonday.AddDays(2)));
        Assert.False(sam.HasLeftBy(NextMonday));
        Assert.Empty(week.Gaps);
        // Monday still counts Sam; Wednesday counts Grace alone.
        Assert.Equal(1, week.Checks[0].Premises.Single(h => h.Label == "10 AM").CountingStaff);
        Assert.Equal(1, week.Checks[2].Premises.Single(h => h.Label == "10 AM").CountingStaff);
    }
}
