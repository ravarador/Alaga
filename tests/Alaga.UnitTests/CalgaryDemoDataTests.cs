using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Alaga.Data.Rules;
using Alaga.Ratios;
using Alaga.Web.Children;
using Alaga.Web.Claims;
using Alaga.Web.Classroom;
using Alaga.Web.Dashboard;
using Alaga.Web.Schedule;
using Alaga.Web.Staff;
using Billing = Alaga.Data.Demo.CalgaryDemoBilling;
using Demo = Alaga.Data.Demo.CalgaryDemoData;

namespace Alaga.UnitTests;

/// <summary>
/// Alberta plan, task 10: the demo centre in Calgary, checked by Alaga's own Alberta rules. What it
/// shows a visitor has to be right: a month of attendance within the ratios except where the demo
/// means one to be found, and a schedule with the one gap it says.
/// </summary>
public class CalgaryDemoDataTests
{
    private static readonly GuardRules Alberta = GuardRuleBook.ToGuardRules(AlbertaRules.Pack2021, AlbertaRules.Ratios2021);

    private static readonly TimeZoneInfo Zone = CentreTime.Zone(Demo.TimeZoneId);

    private static readonly ProgramDay Hours = new(DemoData.OpensAt, DemoData.ClosesAt);

    /// <summary>The days the demo data could be first made, a month apart, with their weekdays and month lengths.</summary>
    public static TheoryData<DateOnly> DaysMade()
    {
        var days = new TheoryData<DateOnly>();
        foreach (var month in Enumerable.Range(0, 14))
        {
            days.Add(new DateOnly(2026, 12, 22).AddMonths(month).AddDays(month));
        }
        return days;
    }

    /// <summary>Every open day the seeder fills when the demo data is made on a day.</summary>
    private static List<DateOnly> Filled(DateOnly madeOn)
    {
        var first = new DateOnly(madeOn.Year, madeOn.Month, 1).AddMonths(-1);
        return Enumerable.Range(0, madeOn.DayNumber - first.DayNumber).Select(first.AddDays).Where(Demo.IsOpen).ToList();
    }

    [Fact]
    public void ItsLogins_AreItsOwn_AndCoverTheOwnerDirectorEducatorAndParent()
    {
        Assert.Equal([Role.Owner, Role.Director, Role.Educator, Role.Parent], Demo.Logins.Select(l => l.Role));
        Assert.Equal([Role.Owner], Demo.Logins.Where(l => l.WholeOrganisation).Select(l => l.Role));
        var others = DemoData.Logins.Concat(DemoData.SecondOrganisationLogins).Append(DemoData.FrenchParent).Append(DemoData.RegionalManager).Select(l => l.Email);
        Assert.Empty(Demo.Logins.Select(l => l.Email).Intersect(others, StringComparer.OrdinalIgnoreCase));
        Assert.DoesNotContain(Demo.OrganisationId, new[] { DemoData.OrganisationId, DemoData.SecondOrganisationId });
        Assert.DoesNotContain(Demo.CentreId, new[] { DemoData.CentreId, DemoData.SecondCentreId, DemoData.Lakeshore.Id, DemoData.Hillside.Id });
    }

    [Fact]
    public void EveryId_IsUsedOnce()
    {
        var made = new DateOnly(2026, 12, 22);
        var days = Filled(made);
        DateOnly[] months = [new(2026, 11, 1), new(2026, 12, 1), new(2027, 1, 1)];
        var ids = Demo.Rooms.Select(r => r.Id)
            .Concat(Demo.Children.SelectMany(c => new[]
            {
                c.Id, c.GuardianId, c.EmergencyId, Demo.ChildContactId(c, 0), Demo.ChildContactId(c, 1), Demo.ChildContactId(c, 2),
                Demo.UsualWeekId(c), Demo.ImmunizationId(c), Demo.PhotoConsentId(c),
            }))
            .Concat([Demo.RestrictedContactId, Demo.AnikaAllergyId, Demo.OscarAsthmaId, Demo.JoyTimeOffId])
            .Concat(Demo.Staff.Select(s => s.Id)).Concat(Demo.Credentials.Select(c => c.Id)).Concat(Demo.Observations.Select(o => o.Id))
            .Concat(Demo.Wages.Select(w => w.Id)).Append(Demo.TalaMeetingId).Concat(Demo.Trainings.SelectMany(t => t.People.Select(t.PersonId).Append(t.Id)))
            .Concat(Demo.Permissions.Select(p => p.Id)).Concat(Demo.Notices.Select(n => n.Id))
            .Concat(new[] { Demo.Playground(made), Demo.Library(made), Demo.Library(made.AddDays(10)) }
                .SelectMany(o => o.Rooms.Select(r => r.Id).Concat(o.Consents.Select(c => c.Id)).Append(o.Id)))
            .Concat(Demo.Staff.Select(Demo.AnikaPlanReadingId)).Concat([Demo.AnikaPlanId, Demo.AnikaPlanAgreementId])
            .Concat(Demo.PlannedActivities.Select(a => a.Id)).Concat(Demo.Waitlist.Select(i => i.Id))
            .Concat(Demo.Incidents.SelectMany(i => i.Done.Select(d => i.StepId(d.Kind)).Append(i.Id)))
            .Concat(days.SelectMany(d => Demo.AttendanceOn(d, made).Select(e => e.Id)))
            .Concat(days.SelectMany(d => Demo.PunchesOn(d, made).Select(p => p.Id)))
            .Concat(days.SelectMany(d => Demo.PlannedOn(d, made).Select(p => p.Id)))
            .Concat(days.SelectMany(d => Demo.ReportOn(d, made).Select(e => e.Id).Append(Demo.ReportSentId(d, Demo.Poppy))))
            .Concat(days.Select(Demo.DrillId))
            .Concat(Billing.Fees.SelectMany(f => new[] { f.Id, f.PriceId })).Concat(Billing.Billings.Select(b => b.Id)).Concat(Billing.HotLunches.Select(Billing.HotLunchId))
            .Append(Billing.ZainabSubsidyId).Concat(Billing.Trips(made).Select(t => t.Id))
            .Concat(months.SelectMany(m => Demo.Children.SelectMany(c =>
                Billing.BillOf(c, m, made).Select((_, i) => Billing.InvoiceLineId(c, m, i + 1)).Append(Billing.InvoiceId(c, m)).Concat(Billing.PaymentOf(c, m, made) is { } paid ? [paid.Id] : []))))
            .ToList();

        Assert.True(ids.Count > 3000, $"Only {ids.Count} ids were compared.");
        Assert.Empty(ids.GroupBy(i => i).Where(g => g.Count() > 1).Select(g => g.Key));
    }

    [Fact]
    public void TheChildren_AreTheRightAgeForTheirRooms_AndFewEnough()
    {
        foreach (var room in Demo.Rooms)
        {
            var rule = AlbertaRules.Ratios2021.Single(r => r.AgeGroup == room.AgeGroup);
            var children = Demo.Children.Where(c => c.Room == room).ToList();
            Assert.All(children, c => Assert.InRange(c.AgeInMonths, rule.MinAgeMonths, rule.MaxAgeMonths - 1));
            Assert.InRange(children.Count, 1, room.LicensedCapacity);
            Assert.True(room.LicensedCapacity <= rule.MaxGroupSize, $"{room.Name} is licensed for more than Alberta's largest group.");
            // Each was old enough for the youngest room when they started.
            Assert.All(children, c => Assert.InRange(c.AgeInMonths - c.StartedMonthsAgo, 12, 156));
            Assert.All(children, c => Assert.InRange(c.StartedMonthsAgo, 2, 6));
            var rest = Demo.RestPeriodOf(room);
            Assert.Null(OpeningHours.CheckRestPeriod(room.AgeGroup, rest?.StartsAt, rest?.Minutes, DemoData.OpensAt, DemoData.ClosesAt, isOpen24Hours: false));
        }
        // One more than one educator may have (s. 27(1): 1 to 6), so the walk-through can see the tablet warn.
        Assert.Equal(7, Demo.Children.Count(c => c.Room == Demo.Foxes));
        Assert.Equal(["Fatima"], Demo.Children.Where(c => c.Emergency is null).Select(c => c.FirstName));
        // Someone to call when no parent can be reached (EmergencyRecordRules), so never a parent.
        Assert.Empty(Demo.Children.Where(c => c.Emergency?.Is is "Mother" or "Father").Select(c => c.FirstName));
    }

    [Theory]
    [MemberData(nameof(DaysMade))]
    public void ItsAttendance_KeepsToAlbertasRatios_ExceptOnTheTwoDaysWithSomethingToFind(DateOnly madeOn)
    {
        var rooms = Demo.Rooms.Select(r => new HistoryRoom(r.Id, r.Name, r.AgeGroup, r.LicensedCapacity, Rest(r))).ToList();
        var birthdays = Demo.Children.ToDictionary(c => c.Id, c => madeOn.AddMonths(-c.AgeInMonths));
        var staff = Demo.Staff.Where(s => s.Kind != StaffKind.Other).ToDictionary(
            s => s.Id, s => new HistoryAdult(s.FullName, ServerClassroomStore.AdultKindOf(s.Kind), StaffQualifications.LevelOf(s.Qualification) >= 2));
        RatioCompliance On(DateOnly day) => RatioHistory.Check(
            [day], d => [.. Demo.AttendanceOn(d, madeOn).Select(e => new AttendanceRecord(
                e.Id, e.Kind, At(d, e.At), At(d, e.At), e.Child?.Id, e.Staff?.Id, e.Room?.Id))],
            rooms, birthdays, staff, Hours, Zone, Alberta, At(madeOn, new(23, 0)));

        var days = Filled(madeOn);
        Assert.InRange(days.Count, 19, 45);
        Assert.All(days, d => Assert.True(On(d).Checked > 100, $"Few children on {d}."));
        // The second Tuesday of a month: nobody checked Kofi out, so he is in Foxes with no educator from 5:30 to 6:00.
        var forgotten = days.Where(d => d.DayOfWeek == DayOfWeek.Tuesday && d.Day is > 7 and <= 14).ToList();
        Assert.All(forgotten, d => Assert.Equal(2, On(d).Over));
        // The second Thursday: seven children in Foxes with Caleb until Hannah comes at 9:45.
        var late = days.Where(d => d.DayOfWeek == DayOfWeek.Thursday && d.Day is > 7 and <= 14).ToList();
        Assert.All(late, d => Assert.InRange(On(d).Over, 1, 2));
        Assert.All(days.Except(forgotten).Except(late), d => Assert.Equal(0, On(d).Over));
    }

    private static DateTimeOffset At(DateOnly day, TimeOnly time) => new(TimeZoneInfo.ConvertTimeToUtc(day.ToDateTime(time), Zone), TimeSpan.Zero);

    private static RestPeriod? Rest(DemoData.DemoRoom room) => Demo.RestPeriodOf(room) is { } rest ? new RestPeriod(rest.StartsAt, rest.Minutes) : null;

    [Theory]
    [MemberData(nameof(DaysMade))]
    public void EachDay_IsInOrder_TheSameEachTime_AndWithinTheHours(DateOnly madeOn)
    {
        foreach (var day in Filled(madeOn))
        {
            var events = Demo.AttendanceOn(day, madeOn).ToList();
            Assert.Equal(events, Demo.AttendanceOn(day, madeOn));
            Assert.All(events, e => Assert.InRange(e.At, DemoData.OpensAt, DemoData.ClosesAt));
            foreach (var child in events.Where(e => e.Child is not null).GroupBy(e => e.Child!))
            {
                // In, out, and in and out again for a child who comes before school; or absent, alone.
                var kinds = child.OrderBy(e => e.At).Select(e => e.Kind).ToList();
                var forgotten = child.Key == Demo.Kofi && day.DayOfWeek == DayOfWeek.Tuesday && day.Day is > 7 and <= 14;
                AttendanceKind[] visit = [AttendanceKind.ChildCheckedIn, AttendanceKind.ChildCheckedOut];
                Assert.Equal(
                    kinds.Contains(AttendanceKind.ChildAbsent) ? [AttendanceKind.ChildAbsent] : forgotten ? visit[..1] : child.Key.BeforeSchool ? [.. visit, .. visit] : visit,
                    kinds);
                Assert.True(child.Key.ComesOn(day.DayOfWeek));
            }

            var punches = Demo.PunchesOn(day, madeOn).ToList();
            foreach (var person in punches.GroupBy(p => p.Staff))
            {
                var kinds = person.OrderBy(p => p.At).Select(p => p.Kind).ToList();
                TimePunchKind[] straight = [TimePunchKind.ClockIn, TimePunchKind.BreakStart, TimePunchKind.BreakEnd, TimePunchKind.ClockOut];
                TimePunchKind[] split = [TimePunchKind.ClockIn, TimePunchKind.ClockOut, TimePunchKind.ClockIn, TimePunchKind.ClockOut];
                var forgotten = person.Key == Demo.Mehdi && day.DayOfWeek == DayOfWeek.Wednesday && day.Day is > 14 and <= 21;
                Assert.Equal(person.Key == Demo.Ben ? split : forgotten ? straight[..3] : straight, kinds);
                Assert.True(day >= madeOn.AddDays(-person.Key.StartedDaysAgo), $"{person.Key.FullName} hadn't started on {day}.");
            }
        }
        // Jasper was away for the whole month before, and is back in this one.
        var month = new DateOnly(madeOn.Year, madeOn.Month, 1);
        Assert.All(Filled(madeOn).Where(d => d < month), d =>
            Assert.Equal(AttendanceKind.ChildAbsent, Assert.Single(Demo.AttendanceOn(d, madeOn), e => e.Child == Demo.Jasper).Kind));
    }

    [Theory]
    [MemberData(nameof(DaysMade))]
    public void ChildrenWhoLeaveForSchool_OrOnTheirOwn_HaveTheirParentsPermission(DateOnly madeOn)
    {
        var recorded = At(madeOn, new(6, 0));
        var permissions = Demo.Permissions
            .Select(p => new LeavingRow(p.Id, p.Child.Id, p.LeavesFor, true, p.LeavesAt, p.How, p.Child.Guardian.Name, recorded, "Demo data"))
            .ToLookup(p => p.ChildId);
        Assert.All(Demo.Permissions, p => Assert.Empty(LeavingRules.Check(p.LeavesAt, p.How, p.Child.Guardian.Name, DemoData.OpensAt, DemoData.ClosesAt)));
        Assert.Equal(Demo.Permissions.Count, Demo.Permissions.Select(p => p.Id).Distinct().Count());

        var left = Filled(madeOn).SelectMany(d => Demo.AttendanceOn(d, madeOn).Where(e => e.LeftFor is not null).Select(e => (Day: d, Event: e))).ToList();
        Assert.Equal([Demo.Aiden, Demo.Dylan, Demo.Zainab], left.Select(l => l.Event.Child!).Distinct().OrderBy(c => c.FirstName));
        Assert.All(left, l => Assert.Equal(AttendanceKind.ChildCheckedOut, l.Event.Kind));
        Assert.All(left, l => Assert.Null(LeavingRules.Refuse([.. permissions[l.Event.Child!.Id]], l.Event.LeftFor!.Value, l.Event.Child.FirstName, At(l.Day, l.Event.At), Zone)));
        // In the morning they leave for school, and Dylan goes home at the end of the day.
        Assert.All(left, l => Assert.Equal(l.Event.Child == Demo.Dylan ? LeavingFor.Home : LeavingFor.School, l.Event.LeftFor));
    }

    [Fact]
    public void NothingHappens_WhenTheCentreIsClosed()
    {
        var made = new DateOnly(2026, 12, 22);
        DateOnly[] closed = [new(2026, 11, 11), new(2026, 12, 25), new(2027, 1, 1), new(2027, 7, 1), new(2026, 12, 19), new(2026, 12, 20)];
        Assert.All(closed, d => Assert.Empty(Demo.AttendanceOn(d, made)));
        Assert.All(closed, d => Assert.Empty(Demo.PunchesOn(d, made)));
        Assert.Equal(new(2026, 12, 28), Demo.OpenFrom(new(2026, 12, 25)));
        Assert.Equal(new(2026, 12, 18), Demo.OpenBefore(new(2026, 12, 21)));
    }

    [Fact]
    public void TheWeekAfter_IsScheduledWithinTheRules_ExceptThursdayAfternoonWithNoSupervisor()
    {
        var made = new DateOnly(2027, 1, 12);
        var monday = new DateOnly(2027, 1, 18);
        var rooms = Demo.Rooms.Select(r => new CheckRoom(r.Id, r.Name, r.AgeGroup, r.LicensedCapacity, Rest(r))).ToList();
        var children = Demo.Children.Select(c => new CheckChild(c.FirstName, c.Room.Id, made.AddMonths(-c.AgeInMonths), made.AddMonths(-c.StartedMonthsAgo),
            [new UsualWeekRow(Demo.UsualWeekId(c), made.AddMonths(-c.StartedMonthsAgo), UsualDays(c), DateTimeOffset.UnixEpoch, "Demo data")])).ToList();
        DayCheck On(DateOnly day) => ScheduleCheck.Check(day, Hours, rooms, children,
            [.. Demo.PlannedOn(day, made).Select(p => p.Shift).Select(s => new CheckShift(
                s.Staff.FullName, s.Staff.Kind, StaffQualifications.LevelOf(s.Staff.Qualification) >= 2, s.Room?.Id, day, s.StartsAt, s.EndsAt,
                HasFirstAid: Demo.Credentials.Any(c => c.Staff == s.Staff && c.Kind == StaffCredentialKind.FirstAid && made.AddDays(c.ExpiresInDays!.Value) >= day),
                Supervises: s.Staff.Kind == StaffKind.Supervisor || s.Staff.StandsInForSupervisor))], Alberta);

        // The five weeks before and the four after keep to every rule, Friday January 1's included: that holiday is planned like any weekday.
        foreach (var day in Enumerable.Range(-35, 70).Select(monday.AddDays).Where(d => d.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday)))
        {
            var check = On(day);
            Assert.All(check.Rooms.SelectMany(r => r.Hours).Concat(check.Premises), h => Assert.Null(h.Problem));
            if (day != monday.AddDays(3))
            {
                Assert.Empty(check.StaffingGaps);
                continue;
            }
            // Caleb, who stands in for Priya, goes home at 3:30; children are there until a quarter to six.
            var gap = Assert.Single(check.StaffingGaps);
            Assert.Equal((new TimeOnly(15, 0), new TimeOnly(18, 0)), (gap.From, gap.To));
            Assert.Contains("Neither the program supervisor nor anyone designated to take their place", gap.Problem, StringComparison.Ordinal);
        }
        Assert.Empty(Demo.PlannedOn(new(2027, 1, 23), made));
        // Sophie started three weeks before, so she has no shift until then.
        Assert.DoesNotContain(Demo.PlannedOn(made.AddDays(-22), made), p => p.Shift.Staff == Demo.Sophie);
        Assert.Contains(Demo.PlannedOn(made.AddDays(-21), made), p => p.Shift.Staff == Demo.Sophie);
    }

    [Theory]
    [MemberData(nameof(DaysMade))]
    public void WhatIsWrittenAboutAChild_IsFromADayTheyCame(DateOnly madeOn)
    {
        bool Came(Demo.CalgaryChild child, DateOnly day) =>
            Demo.AttendanceOn(day, madeOn).Any(e => e.Child == child && e.Kind == AttendanceKind.ChildCheckedIn);

        Assert.All(Demo.Observations, o => Assert.All(o.Children, c => Assert.True(Came(c, o.ObservedOn(madeOn)))));
        Assert.All(Demo.Observations, o => Assert.InRange(madeOn.DayNumber - o.ObservedOn(madeOn).DayNumber, o.DaysAgo, o.DaysAgo + 10));
        foreach (var day in Filled(madeOn))
        {
            // Poppy's lunch, nap and mood, between her coming and her going, each as a tablet would send it.
            var entries = Demo.ReportOn(day, madeOn).ToList();
            Assert.Equal(Came(Demo.Poppy, day) ? [ReportEntryKind.Meal, ReportEntryKind.Nap, ReportEntryKind.Mood] : [], entries.Select(e => e.Kind));
            Assert.Equal(entries, Demo.ReportOn(day, madeOn));
            Assert.All(entries, e => Assert.InRange(e.At, Demo.Poppy.Arrives.AddMinutes(9), Demo.Poppy.Leaves.AddMinutes(-9)));
            Assert.All(entries, e => Assert.Null(ReportEntryRules.Check(new ReportEntryRecord(
                e.Id, e.Child.Id, e.Kind, At(day, e.At), At(day, e.At), Meal: e.Lunch is null ? null : MealKind.Lunch, Eaten: e.Eaten, Text: e.Lunch,
                StartedAtUtc: e.AsleepFrom is { } asleep ? At(day, asleep) : null, EndedAtUtc: e.AsleepFrom is null ? null : At(day, e.At), Mood: e.Mood))));
        }
    }

    [Fact]
    public void TheStaff_HaveWhatAlbertaAsksFor_ExceptWhatIsLeftToFollowUp()
    {
        var made = new DateOnly(2026, 12, 22);
        var toFollowUp = new List<string>();
        foreach (var member in Demo.Staff)
        {
            var credentials = Demo.Credentials.Where(c => c.Staff == member).Select(c => new CredentialRow(
                c.Id, c.Kind, made.AddDays(-c.IssuedDaysAgo), c.ExpiresInDays is { } days ? made.AddDays(days) : null, c.Reference, null, DateTimeOffset.UnixEpoch, "Demo data")).ToList();
            var facts = new StaffFacts(Provinces.Alberta, member.Kind, member.Qualification, made.AddDays(-member.StartedDaysAgo), member.Certificate);
            toFollowUp.AddRange(AlbertaStaffRules.StatesOf(facts, credentials, made).Where(s => s.Alert != CredentialAlert.None).Select(s => $"{member.FullName}: {s.Kind} {s.Alert}"));
            Assert.Equal(member != Demo.Sophie, AlbertaStaffRules.MayBeAlone(facts, credentials, made));
        }

        Assert.Equal(
            ["Hannah Weiss: FirstAid DueSoon", "Hannah Weiss: VulnerableSectorCheck DueSoon"],
            toFollowUp.Order(StringComparer.Ordinal));
        // One in two of the seven educators need first aid. Five have it, so Mehdi's, which has expired, asks nothing.
        var educators = Demo.Staff.Where(s => AlbertaStaffRules.IsEducator(s.Kind)).ToList();
        var withFirstAid = Demo.Credentials.Count(c => educators.Contains(c.Staff) && c is { Kind: StaffCredentialKind.FirstAid, ExpiresInDays: >= 0 });
        Assert.Equal((7, 5), (educators.Count, withFirstAid));
        Assert.True(withFirstAid >= AlbertaStaffRules.FirstAidNeeded(educators.Count));
    }

    [Theory]
    [MemberData(nameof(DaysMade))]
    public void LastMonthsClaim_IsReady_ExceptForWhatIsLeftToCheck(DateOnly madeOn)
    {
        var claim = ClaimOf(madeOn);

        // Wren turned one two months before the demo data was made, so for some months she had only just started.
        var checks = MonthlyClaimRules.Checks(claim).SelectMany(c => c.People.Select(p => $"{p.Name}: {c.Text}"))
            .Where(c => !c.StartsWith("Wren Halliday: Their usual hours come to ", StringComparison.Ordinal)).ToList();
        string[] expected =
        [
            "Kofi Asante: Never checked out, so not counted", "Jasper Lavoie: Didn't come this month: ", "Joy Adeyemi: No wage recorded.",
            "Mehdi Karimi: Clocked in at 8:",
        ];
        Assert.Equal(expected.Length, checks.Count);
        Assert.All(expected.Zip(checks), c => Assert.StartsWith(c.First, c.Second, StringComparison.Ordinal));

        Assert.Equal(["Jasper Lavoie"], claim.Children.Where(c => c.AttendedMinutes == 0).Select(c => c.Name));
        Assert.Equal(["Priya Nair", "Caleb Ross", "Tala Cruz", "Joy Adeyemi", "Hannah Weiss", "Mehdi Karimi", "Ben Tran"], claim.Educators.Select(e => e.Name));
        Assert.Equal(["Sophie Lam", "Elena Popov"], claim.NotOnClaim.Select(e => e.Name));
        Assert.All(claim.Educators, e => Assert.InRange(e.ClaimedMinutes, 90 * 60, ClaimEducators.MaxMonthMinutes));
        // Priya is in the office and signs in to no room, so all of her time is administrative.
        Assert.Equal(["Priya Nair"], claim.Educators.Where(e => e.AdministrativeMinutes > 0).Select(e => e.Name));
        var tala = claim.Educators.Single(e => e.Name == "Tala Cruz");
        // In a month with 23 weekdays the meeting takes her over the most that can be claimed.
        Assert.Equal(Math.Min(ClaimEducators.MaxMonthMinutes, tala.Days.Sum(d => d.ChildcareMinutes) + Demo.TalaMeetingMinutes), tala.ChildcareMinutes);
        Assert.Contains(claim.Educators.Single(e => e.Name == "Mehdi Karimi").Notes, n => n.Text.StartsWith("Their wage changed on ", StringComparison.Ordinal));
    }

    /// <summary>A demo child's usual week, with a visit before school for one who has it.</summary>
    internal static IReadOnlyList<ScheduleDay> UsualDays(Demo.CalgaryChild child) =>
        [.. UsualWeekRules.Week.Where(child.ComesOn).Select(d => child.Visits is [var first, var second]
            ? new ScheduleDay(d, first.From, first.Until, second.From, second.Until)
            : new ScheduleDay(d, child.Visits[0].From, child.Visits[0].Until))];

    /// <summary>Last month's claim, worked out from the demo data the way the page does from the database.</summary>
    private static ClaimSheet ClaimOf(DateOnly madeOn)
    {
        var month = Demo.LastMonth(madeOn);
        var now = At(madeOn, new(12, 0));
        var days = Filled(madeOn).Where(d => d < month.AddMonths(1)).ToList();
        var attendance = ClaimAttendance.Read(
            days.SelectMany(d => Demo.AttendanceOn(d, madeOn).Select(e => new AttendanceRecord(e.Id, e.Kind, At(d, e.At), At(d, e.At), e.Child?.Id, e.Staff?.Id, e.Room?.Id))),
            Zone, overnight: false, now);
        var opening = new ClaimOpening(DemoData.OpensAt, DemoData.ClosesAt, false, ClaimChildren.Holidays(month, month), attendance.DaysWithChildren(Zone));

        ClaimChild Child(Demo.CalgaryChild child)
        {
            var started = madeOn.AddMonths(-child.StartedMonthsAgo);
            var week = new UsualWeekRow(Demo.UsualWeekId(child), started,
                UsualDays(child), now, "Demo");
            return ClaimChildren.Line(
                new(child.Id, $"{child.FirstName} {child.LastName}", null, madeOn.AddMonths(-child.AgeInMonths), AgeGroups.ProgramOf(child.Room.AgeGroup), started, null, [week]),
                [.. attendance.Stays.Where(s => s.ChildId == child.Id)], attendance.Absences.Where(a => a.ChildId == child.Id).Select(a => a.Day).ToHashSet(), [],
                month, madeOn, Zone);
        }

        ClaimEducator Educator(Demo.CalgaryStaff person) => ClaimEducators.Line(
            new(person.Id, person.FullName, person.Kind, StaffQualifications.LevelOf(person.Qualification), person.Certificate, null,
                [.. Demo.Credentials.Where(c => c.Staff == person && c.Kind == StaffCredentialKind.EceCertificate).Select(c => (madeOn.AddDays(-c.IssuedDaysAgo), (DateOnly?)null))],
                [.. Demo.Wages.Where(w => w.Staff == person).Select(w => new WageRow(w.Id, w.StartsOn(madeOn), w.HourlyRate, w.IsSalaried, now, "Demo"))], []),
            TimesheetRules.Days(
                [.. days.SelectMany(d => Demo.PunchesOn(d, madeOn).Where(p => p.Staff == person).Select(p => new SheetPunch(p.Id, p.Kind, At(d, p.At), false, false, null)))],
                new Dictionary<DateOnly, int>(), Zone, now),
            [.. attendance.InRooms.Where(r => r.StaffId == person.Id)],
            person == Demo.Tala ? [new(Demo.TalaMeetingId, ClaimHoursKind.Childcare, Demo.TalaMeetingMinutes, "Meeting", now, "Demo")] : [],
            opening, month, madeOn, Zone);

        var staff = Demo.Staff.Select(Educator).ToList();
        return new ClaimSheet(Demo.CentreId, Demo.CentreName, Demo.TimeZoneId, month, madeOn, opening.HasHours, false, [.. Demo.Children.Select(Child)],
            [.. staff.Where(s => s.WhyNot is null)], [.. staff.Where(s => s.WhyNot is not null)], [], [], false);
    }

    [Fact]
    public void ItsPins_AreValidAndDistinct_AndTheCookHasNone()
    {
        var pins = Demo.Staff.Where(s => s.Pin is not null).Select(s => s.Pin!).ToList();
        Assert.All(pins, pin => Assert.Null(Alaga.Web.Tablets.TabletRules.CheckPin(pin)));
        Assert.Equal(pins.Count, pins.Distinct().Count());
        Assert.All(Demo.Staff, s => Assert.Equal(s.Kind != StaffKind.Other, s.Pin is not null));
    }

    [Theory]
    [InlineData("2026-12-22", "2026-12-29")]
    [InlineData("2027-01-02", "2027-01-11")]
    [InlineData("2027-01-03", "2027-01-11")]
    public void ItsOutings_SayWhatAParentHasToKnow_AndTheDemoParentHasOneToAnswer(string addedOn, string libraryOn)
    {
        var today = DateOnly.ParseExact(addedOn, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        var (playground, library) = (Demo.Playground(today), Demo.Library(today));
        foreach (var outing in new[] { playground, library })
        {
            Assert.Equal(outing.Plan, OutingRules.Tidy(outing.Plan));
            Assert.Null(OutingRules.Check(outing.Plan, today.ToDateTime(new(23, 0))));
            Assert.All(outing.Consents, c => Assert.Contains(outing.Rooms, r => r.Room == c.Child.Room));
            // Each form was signed by the day it was typed in, and still counts.
            Assert.All(outing.Consents, c => Assert.InRange(c.SignedOn, today.AddMonths(-6), today));
        }
        Assert.Equal(libraryOn, library.Plan.Day?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));

        // Everyone in the three rooms may go to the playground, except Fatima, whose mother hasn't answered.
        Assert.Equal(
            Demo.Children.Where(c => playground.Rooms.Any(r => r.Room == c.Room) && c != Demo.Fatima).Select(c => c.Id).Order(),
            playground.Consents.Where(c => c.MayGo).Select(c => c.Child.Id).Order());
        // To the library: 7 may go, one stays, and four are still to answer.
        Assert.Equal(12, Demo.Children.Count(c => library.Rooms.Any(r => r.Room == c.Room)));
        Assert.Equal((7, 1), (library.Consents.Count(c => c.MayGo), library.Consents.Count(c => !c.MayGo)));
        Assert.DoesNotContain(library.Consents, c => c.Child == Demo.Poppy);
    }

    [Theory]
    [InlineData("2026-12-22")]
    [InlineData("2026-12-23")]
    [InlineData("2026-12-04")]
    [InlineData("2027-02-27")]
    public void ItsCalendar_HasNothingThisWeekOrNext_SoTheDemosDaysStayAsTheyAre(string addedOn)
    {
        // Gaps in the plan, task 7.
        var today = DateOnly.ParseExact(addedOn, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        foreach (var (entries, isOpen) in new (IReadOnlyList<CalendarEntry>, Func<DateOnly, bool>)[]
        {
            (Demo.Calendar(today), Demo.IsOpen), (DemoData.Calendar(today), d => d.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday)),
        })
        {
            Assert.Equal(entries.Count, entries.Select(e => e.Id).Distinct().Count());
            Assert.All(entries, e =>
            {
                var input = new CalendarInput(e.Kind, e.FirstDay, e.LastDay, e.Title, e.StartsAt, e.EndsAt, e.Note, e.IsUnplanned);
                Assert.Equal(input, CalendarRules.Tidy(input));
                Assert.Null(CalendarRules.Check(input, today, DemoData.OpensAt, DemoData.ClosesAt));
                Assert.True(isOpen(e.FirstDay), $"{e.FirstDay}");
                Assert.True(e.Kind == CalendarKind.Event ? e.FirstDay >= today.AddDays(14) : e.FirstDay >= today.AddDays(21) && e.FirstDay.DayOfWeek == DayOfWeek.Friday, $"{e.FirstDay}");
            });
            Assert.Single(entries, e => e.Kind == CalendarKind.Closed);
        }
        Assert.Equal([CalendarKind.Event, CalendarKind.Closed, CalendarKind.NoSchool], Demo.Calendar(today).Select(e => e.Kind));
        Assert.Equal([Demo.HomeworkClub.Id], Demo.Calendar(today)[2].RoomIds);
    }

    [Fact]
    public void EveryPhoneNumber_IsOneKeptForFiction_AndDifferent()
    {
        var phones = Demo.Children.SelectMany(c => new[] { Demo.GuardianPhone(c), Demo.EmergencyPhone(c) })
            .Concat(Demo.Notices.Select(n => n.Person?.Phone).OfType<string>()).Append(Demo.OutingPhone).ToList();
        Assert.All(phones, p => Assert.Matches("^403-555-01[0-9]{2}$", p));
        Assert.Equal(phones.Count, phones.Distinct().Count());
    }
}
