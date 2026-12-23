using System.Text.Json;
using Alaga.Data;
using Alaga.Data.Entities;
using Alaga.Ratios;
using Alaga.Ratios.Localization;
using Alaga.Web.Attendance;
using Alaga.Web.Billing;
using Alaga.Web.CentreCalendars;
using Alaga.Web.Children;
using Alaga.Web.Identity;
using Alaga.Web.Schedule;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Web.Claims;

/// <summary>
/// An Alberta centre's monthly claim (Alberta plan, task 11): its owner or director
/// (<see cref="ClaimAccess"/>) sees the hours to type into the province's portal, worked out from the
/// check-ins and the time clock; records educators' wages and the hours neither can know; and marks a
/// claim as sent. Rows go through the tenant-scoped context, so they stay in the organisation and land
/// in the audit log.
/// </summary>
public sealed class ClaimService(IDbContextFactory<AlagaDbContext> dbFactory, CurrentUser currentUser, TimesheetService timesheets, TimeProvider time)
{
    public const string CentreNotFound = "That centre wasn't found.";

    public const string PersonNotFound = "That person wasn't found at this centre.";

    public const string EntryNotFound = "That entry wasn't found, or was already taken back.";

    /// <summary>The centres whose claim the person may open, by name.</summary>
    public async Task<IReadOnlyList<ClaimCentre>> CentresAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        return [.. (await OpenCentresAsync(db, cancellationToken)).Select(c => new ClaimCentre(c.Id, c.Name))];
    }

    /// <summary>Today at a centre, or null when its claim isn't the person's to open.</summary>
    public async Task<DateOnly?> TodayAsync(Guid centreId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        return await CentreAsync(db, centreId, cancellationToken) is { } centre ? CentreTime.DayAt(time.GetUtcNow(), centre.TimeZoneId) : null;
    }

    /// <summary>
    /// A month's claim, or null when it isn't the person's to open, the centre isn't in Alberta or the
    /// month hasn't begun.
    /// </summary>
    public async Task<ClaimSheet?> SheetAsync(Guid centreId, DateOnly month, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        if (await CentreAsync(db, centreId, cancellationToken) is not { } centre)
        {
            return null;
        }
        var now = time.GetUtcNow();
        var zone = CentreTime.Zone(centre.TimeZoneId);
        var today = TimesheetRules.LocalDay(now, zone);
        var (first, last) = (ClaimCalendar.MonthOf(month), ClaimCalendar.LastDayOf(month));
        if (first > today || await timesheets.SheetAsync(centreId, first, last, cancellationToken) is not { } sheet)
        {
            return null;
        }
        var attendance = await AttendanceAsync(db, centre, first, last, zone, now, cancellationToken);
        var byHand = (await db.ClaimHours.AsNoTracking()
                .Where(h => h.CentreId == centreId && h.Month == first && h.TakenBackAtUtc == null)
                .OrderBy(h => h.RecordedAtUtc)
                .ToListAsync(cancellationToken))
            .ToLookup(h => h.ChildId ?? h.StaffMemberId!.Value, h => new ClaimAdjustment(h.Id, h.Kind, h.Minutes, h.Reason, h.RecordedAtUtc, h.RecordedByName));

        // With the month before, which the usual hours are compared with.
        var calendar = await CalendarService.OfAsync(db, centreId, first.AddMonths(-1), last.AddDays(1), cancellationToken);
        var children = await ChildrenAsync(db, centreId, first, last, today, zone, attendance, byHand, calendar, cancellationToken);
        var opening = new ClaimOpening(centre.OpensAt, centre.ClosesAt, centre.IsOpen24Hours,
            ClaimChildren.Holidays(first.AddDays(-1), last.AddDays(1)), attendance.DaysWithChildren(zone), calendar);
        var staff = await StaffAsync(db, [.. sheet.Staff.Select(s => s.Id)], first, last, cancellationToken);
        var inRooms = attendance.InRooms
            .Where(r => TimesheetRules.LocalDay(r.FromUtc, zone) is var day && day >= first && day <= last)
            .ToLookup(r => r.StaffId);
        var lines = sheet.Staff.Where(s => staff.ContainsKey(s.Id))
            .Select(s => (Line: ClaimEducators.Line(staff[s.Id], s.Days, [.. inRooms[s.Id]], [.. byHand[s.Id]], opening, first, today, zone),
                WasHere: s.WorkedMinutes > 0 || inRooms[s.Id].Any() || staff[s.Id].Level is not null))
            .ToList();
        var closings = calendar.Entries
            .Where(e => e.Kind is CalendarKind.Closed or CalendarKind.ClosesEarly && e.FirstDay <= last && e.LastDay >= first)
            .ToList();
        var rooms = await db.Rooms.AsNoTracking().Where(r => r.CentreId == centreId).OrderBy(r => r.Name).Select(r => new { r.Id, r.Name }).ToListAsync(cancellationToken);
        return new ClaimSheet(
            centre.Id, centre.Name, centre.TimeZoneId, first, today, opening.HasHours, centre.RemindersOff, children,
            [.. lines.Where(l => l.Line.WhyNot is null).Select(l => l.Line)],
            [.. lines.Where(l => l.Line.WhyNot is not null && l.WasHere).Select(l => l.Line)],
            await SentAsync(db, centreId, first, cancellationToken),
            [.. closings.Select(e => CalendarWords.WithRooms(CalendarWords.Line(e, first), e, rooms.Select(r => (r.Id, r.Name))))],
            closings.Any(e => e is { IsUnplanned: true, IsForWholeCentre: true }));
    }

    /// <summary>Records an educator's wage from a day. Nothing when saved; otherwise what is wrong.</summary>
    public async Task<IReadOnlyList<string>> RecordWageAsync(Guid centreId, Guid staffId, WageInput input, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        if (await CentreAsync(db, centreId, cancellationToken) is not { } centre)
        {
            return [Words.Of(CentreNotFound)];
        }
        if (!await db.Staff.AnyAsync(s => s.Id == staffId && s.CentreId == centreId, cancellationToken))
        {
            return [Words.Of(PersonNotFound)];
        }
        var now = time.GetUtcNow();
        var problems = MonthlyClaimRules.CheckWage(input, CentreTime.DayAt(now, centre.TimeZoneId));
        if (problems.Count > 0)
        {
            return problems;
        }
        db.StaffWages.Add(new StaffWage
        {
            Id = Guid.NewGuid(),
            OrganisationId = centre.OrganisationId,
            StaffMemberId = staffId,
            StartsOn = input.StartsOn!.Value,
            HourlyRate = input.HourlyRate!.Value,
            IsSalaried = input.IsSalaried,
            RecordedAtUtc = now,
            RecordedByName = NameOf(),
        });
        await db.SaveChangesAsync(cancellationToken);
        return [];
    }

    /// <summary>
    /// Adds hours to a month's claim by hand, or takes some off, for a child or an educator. Nothing
    /// when saved; otherwise what is wrong.
    /// </summary>
    public async Task<IReadOnlyList<string>> AddHoursAsync(Guid centreId, DateOnly month, Guid personId, HoursInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        if (await CentreAsync(db, centreId, cancellationToken) is not { } centre)
        {
            return [Words.Of(CentreNotFound)];
        }
        var now = time.GetUtcNow();
        var first = ClaimCalendar.MonthOf(month);
        if (first > CentreTime.DayAt(now, centre.TimeZoneId))
        {
            return [Words.Of("That month hasn't begun yet.")];
        }
        var member = await db.Staff.AsNoTracking()
            .Where(s => s.Id == personId && s.CentreId == centreId)
            .Select(s => new { s.Kind, s.Qualification })
            .SingleOrDefaultAsync(cancellationToken);
        if (member is null && !await IsChildHereAsync(db, centreId, personId, cancellationToken))
        {
            return [Words.Of(PersonNotFound)];
        }
        if (member is not null && ClaimEducators.WhyNot(member.Kind, StaffQualifications.LevelOf(member.Qualification), hasByHand: true) is { } whyNot)
        {
            return [whyNot + "."];
        }
        var isSalaried = false;
        var vacation = 0;
        if (member is not null && input.Kind == ClaimHoursKind.Vacation)
        {
            var wages = (await WagesAsync(db, [personId], cancellationToken))[personId];
            isSalaried = ClaimEducators.WageOn(wages, ClaimCalendar.LastDayOf(first)) is { IsSalaried: true };
            var (january, december) = (new DateOnly(first.Year, 1, 1), new DateOnly(first.Year, 12, 31));
            vacation = await db.ClaimHours
                .Where(h => h.StaffMemberId == personId && h.Kind == ClaimHoursKind.Vacation && h.TakenBackAtUtc == null && h.Month >= january && h.Month <= december)
                .SumAsync(h => h.Minutes, cancellationToken);
        }
        var problems = MonthlyClaimRules.CheckHours(input, member?.Kind, isSalaried, vacation, first);
        if (problems.Count > 0)
        {
            return problems;
        }
        db.ClaimHours.Add(new ClaimHours
        {
            Id = Guid.NewGuid(),
            OrganisationId = centre.OrganisationId,
            CentreId = centreId,
            Month = first,
            Kind = input.Kind!.Value,
            ChildId = member is null ? personId : null,
            StaffMemberId = member is null ? null : personId,
            Minutes = MonthlyClaimRules.MinutesOf(input.Hours!.Value),
            Reason = input.Reason!.Trim(),
            RecordedAtUtc = now,
            RecordedByName = NameOf(),
        });
        await db.SaveChangesAsync(cancellationToken);
        return [];
    }

    /// <summary>Takes back hours entered by hand, so they no longer count. Nothing when done; otherwise what is wrong.</summary>
    public async Task<IReadOnlyList<string>> TakeBackHoursAsync(Guid centreId, Guid hoursId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        if (await CentreAsync(db, centreId, cancellationToken) is null
            || await db.ClaimHours.SingleOrDefaultAsync(h => h.Id == hoursId && h.CentreId == centreId && h.TakenBackAtUtc == null, cancellationToken) is not { } hours)
        {
            return [Words.Of(EntryNotFound)];
        }
        hours.TakenBackAtUtc = time.GetUtcNow();
        hours.TakenBackByName = NameOf();
        await db.SaveChangesAsync(cancellationToken);
        return [];
    }

    /// <summary>
    /// Records that a month's claim was sent, with the hours and wages as they are now; the next one for
    /// the same month is an adjustment. Nothing when saved; otherwise what is wrong.
    /// </summary>
    public async Task<IReadOnlyList<string>> MarkSentAsync(Guid centreId, DateOnly month, SentInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (await SheetAsync(centreId, month, cancellationToken) is not { } sheet)
        {
            return [Words.Of(CentreNotFound)];
        }
        var problems = MonthlyClaimRules.CheckSent(input, sheet.Month, sheet.Today);
        if (problems.Count > 0)
        {
            return problems;
        }
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        if (await CentreAsync(db, centreId, cancellationToken) is not { } centre)
        {
            return [Words.Of(CentreNotFound)];
        }
        db.MonthlyClaims.Add(new MonthlyClaim
        {
            Id = Guid.NewGuid(),
            OrganisationId = centre.OrganisationId,
            CentreId = centreId,
            Month = sheet.Month,
            SentOn = input.SentOn!.Value,
            Reference = string.IsNullOrWhiteSpace(input.Reference) ? null : input.Reference.Trim(),
            Lines = JsonSerializer.Serialize(sheet.Lines),
            RecordedAtUtc = time.GetUtcNow(),
            RecordedByName = NameOf(),
        });
        await db.SaveChangesAsync(cancellationToken);
        return [];
    }

    /// <summary>Takes back a claim marked as sent by mistake. Nothing when done; otherwise what is wrong.</summary>
    public async Task<IReadOnlyList<string>> TakeBackSentAsync(Guid centreId, Guid claimId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        if (await CentreAsync(db, centreId, cancellationToken) is null
            || await db.MonthlyClaims.SingleOrDefaultAsync(c => c.Id == claimId && c.CentreId == centreId && c.TakenBackAtUtc == null, cancellationToken) is not { } claim)
        {
            return [Words.Of(EntryNotFound)];
        }
        claim.TakenBackAtUtc = time.GetUtcNow();
        claim.TakenBackByName = NameOf();
        await db.SaveChangesAsync(cancellationToken);
        return [];
    }

    /// <summary>Turns a centre's reminders of its claim off, for one that sends none, or on again.</summary>
    public async Task SetRemindersAsync(Guid centreId, bool off, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        if (await CentreAsync(db, centreId, cancellationToken) is null)
        {
            return;
        }
        var centre = await db.Centres.SingleAsync(c => c.Id == centreId, cancellationToken);
        centre.ClaimRemindersOff = off;
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// The months still to be sent, for the person's centres that send a claim: over, not past the
    /// province's last day, with a child checked in on Alaga, and not marked as sent. Oldest first.
    /// </summary>
    public async Task<IReadOnlyList<ClaimReminder>> RemindersAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var now = time.GetUtcNow();
        var reminders = new List<ClaimReminder>();
        foreach (var centre in (await OpenCentresAsync(db, cancellationToken)).Where(c => !c.RemindersOff))
        {
            var zone = CentreTime.Zone(centre.TimeZoneId);
            var today = TimesheetRules.LocalDay(now, zone);
            var months = ClaimCalendar.ToRemindOf(today);
            var sent = await db.MonthlyClaims.AsNoTracking()
                .Where(c => c.CentreId == centre.Id && c.TakenBackAtUtc == null && months.Contains(c.Month))
                .Select(c => c.Month).Distinct().ToListAsync(cancellationToken);
            foreach (var month in months.Except(sent))
            {
                var (fromUtc, toUtc) = (TimesheetRules.UtcOf(month, TimeOnly.MinValue, zone), TimesheetRules.UtcOf(ClaimCalendar.OpensOn(month), TimeOnly.MinValue, zone));
                if (await db.AttendanceEvents.AnyAsync(
                    e => e.CentreId == centre.Id && e.Kind == AttendanceKind.ChildCheckedIn && e.OccurredAtUtc >= fromUtc && e.OccurredAtUtc < toUtc, cancellationToken))
                {
                    reminders.Add(new ClaimReminder(centre.Id, centre.Name, month, ClaimCalendar.Due(month, today)));
                }
            }
        }
        return [.. reminders.OrderBy(r => r.Month).ThenBy(r => r.CentreName, StringComparer.CurrentCultureIgnoreCase)];
    }

    /// <summary>The month's check-ins, moves and sign-ins, with a day either side so an overnight stay is whole, and whatever undid them.</summary>
    private static async Task<ClaimAttendance> AttendanceAsync(
        AlagaDbContext db, CentreRow centre, DateOnly first, DateOnly last, TimeZoneInfo zone, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var fromUtc = TimesheetRules.UtcOf(first.AddDays(-1), TimeOnly.MinValue, zone);
        var toUtc = TimesheetRules.UtcOf(last.AddDays(2), TimeOnly.MinValue, zone);
        var events = db.AttendanceEvents.AsNoTracking().Where(e => e.CentreId == centre.Id && e.OccurredAtUtc >= fromUtc && e.OccurredAtUtc < toUtc);
        var rows = await events.Where(e => e.Kind != AttendanceKind.Undone)
            // An undo can come later than what it takes back, so it is found by that and not by its own time.
            .Concat(db.AttendanceEvents.AsNoTracking().Where(u => u.CentreId == centre.Id && u.Kind == AttendanceKind.Undone && events.Any(e => e.Id == u.UndoesEventId)))
            .Select(e => new AttendanceRecord(e.Id, e.Kind, e.OccurredAtUtc, e.ReceivedAtUtc, e.ChildId, e.StaffMemberId, e.RoomId, e.UndoesEventId))
            .ToListAsync(cancellationToken);
        return ClaimAttendance.Read(rows, zone, centre.IsOpen24Hours, now);
    }

    /// <summary>
    /// The children on the month's claim: those at the centre then, and anyone who was checked in or has
    /// hours by hand; by program, then by name.
    /// </summary>
    private static async Task<IReadOnlyList<ClaimChild>> ChildrenAsync(
        AlagaDbContext db, Guid centreId, DateOnly first, DateOnly last, DateOnly today, TimeZoneInfo zone,
        ClaimAttendance attendance, ILookup<Guid, ClaimAdjustment> byHand, CentreCalendar calendar, CancellationToken cancellationToken)
    {
        var stays = attendance.Stays.Where(s => s.Day >= first && s.Day <= last).ToLookup(s => s.ChildId);
        var absences = attendance.Absences.Where(a => a.Day >= first && a.Day <= last).ToLookup(a => a.ChildId, a => a.Day);
        var moves = await db.ChildMoves.AsNoTracking()
            .Where(m => m.MovedAtUtc != null && (m.FromCentreId == centreId || m.ToCentreId == centreId))
            .Select(m => new { m.ChildId, m.FromCentreId, m.MovesOn })
            .ToListAsync(cancellationToken);
        var leaving = await BillingData.LastDaysAsync(db, centreId, first, cancellationToken);
        var known = stays.Select(s => s.Key).Concat(moves.Where(m => m.FromCentreId == centreId && m.MovesOn > first).Select(m => m.ChildId))
            .Concat(byHand.Select(h => h.Key)).Concat(leaving.Where(l => l.Value >= first).Select(l => l.Key)).Distinct().ToList();
        var children = await db.Children.AsNoTracking()
            .Where(c => (c.CentreId == centreId && c.RoomId != null) || known.Contains(c.Id))
            .Select(c => new { c.Id, c.CentreId, c.FirstName, c.PreferredName, c.LastName, c.DateOfBirth, c.StartDate, c.RoomId })
            .ToListAsync(cancellationToken);
        var weeks = await ChildScheduleService.AllAsync(db, [.. children.Select(c => c.Id)], cancellationToken);
        var notices = await AttendanceNoticeService.StandingAsync(db, centreId, first, last, cancellationToken);
        var programs = (await db.Rooms.AsNoTracking().Where(r => r.CentreId == centreId).Select(r => new { r.Id, r.AgeGroup }).ToListAsync(cancellationToken))
            .ToDictionary(r => r.Id, r => AgeGroups.ProgramOf(r.AgeGroup));
        CareProgram? ProgramOf(Guid? roomId) => roomId is { } id && programs.TryGetValue(id, out var program) ? program : null;

        var lines = new List<ClaimChild>();
        foreach (var child in children)
        {
            var theirs = moves.Where(m => m.ChildId == child.Id).OrderBy(m => m.MovesOn).ToList();
            DateOnly? movedIn = theirs.Where(m => m.FromCentreId != centreId && m.MovesOn <= last).Select(m => (DateOnly?)m.MovesOn).Max();
            DateOnly? movedOut = theirs.Where(m => m.FromCentreId == centreId && (movedIn is null || m.MovesOn > movedIn)).Select(m => (DateOnly?)m.MovesOn).Min();
            // Whoever first came to this centre by a move after the month wasn't here in it.
            var cameLater = movedIn is null && theirs.Count > 0 && theirs[0].FromCentreId != centreId;
            var goesBy = child.PreferredName?.Trim();
            // The room they were checked in to that month, as a child may have moved up since.
            var mainRoom = attendance.MainRooms.TryGetValue(child.Id, out var room) ? room : (Guid?)null;
            var facts = new ClaimChildFacts(
                child.Id, $"{child.FirstName} {child.LastName}",
                string.IsNullOrEmpty(goesBy) || string.Equals(goesBy, child.FirstName, StringComparison.CurrentCultureIgnoreCase) ? null : goesBy, child.DateOfBirth,
                ProgramOf(mainRoom) ?? ProgramOf(child.RoomId),
                movedIn ?? child.StartDate, BillingData.Earlier(movedOut?.AddDays(-1), leaving.TryGetValue(child.Id, out var leaves) ? leaves : null),
                weeks.GetValueOrDefault(child.Id) ?? [], mainRoom ?? child.RoomId);
            var isHere = !cameLater && (facts.FirstDay is null || facts.FirstDay <= last) && (facts.LastDay is null || facts.LastDay >= first)
                && (child.CentreId == centreId || movedOut is not null);
            if (isHere || stays[child.Id].Any() || byHand[child.Id].Any())
            {
                var upTo = BillingData.Earlier(facts.LastDay, today < last ? today : last) ?? last;
                var away = ClaimChildren.AwayDays(
                    [.. notices[child.Id]], facts.Weeks, facts.FirstDay is { } started && started > first ? started : first, upTo, calendar, facts.RoomId);
                lines.Add(ClaimChildren.Line(facts, [.. stays[child.Id]], absences[child.Id].Concat(away).ToHashSet(), [.. byHand[child.Id]], first, today, zone, calendar));
            }
        }
        return [.. lines.OrderBy(c => c.Program is null).ThenBy(c => c.Program).ThenBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    /// <summary>What the claim needs to know about the staff on the month's timesheet.</summary>
    private static async Task<Dictionary<Guid, ClaimStaffFacts>> StaffAsync(
        AlagaDbContext db, List<Guid> ids, DateOnly first, DateOnly last, CancellationToken cancellationToken)
    {
        var staff = await db.Staff.AsNoTracking()
            .Where(s => ids.Contains(s.Id))
            .Select(s => new { s.Id, s.FullName, s.Kind, s.Qualification, s.QualificationReference, s.EndDate })
            .ToListAsync(cancellationToken);
        var wages = await WagesAsync(db, ids, cancellationToken);
        var certificates = (await db.StaffCredentials.AsNoTracking()
                .Where(c => ids.Contains(c.StaffMemberId) && c.Kind == StaffCredentialKind.EceCertificate)
                .Select(c => new { c.StaffMemberId, c.IssuedOn, c.ExpiresOn })
                .ToListAsync(cancellationToken))
            .ToLookup(c => c.StaffMemberId, c => (c.IssuedOn, c.ExpiresOn));
        var timeOff = (await db.TimeOffRequests.AsNoTracking()
                .Where(r => ids.Contains(r.StaffMemberId) && r.State == TimeOffState.Approved && r.FirstDay <= last && r.LastDay >= first)
                .OrderBy(r => r.FirstDay)
                .Select(r => new { r.StaffMemberId, r.FirstDay, r.LastDay })
                .ToListAsync(cancellationToken))
            .ToLookup(r => r.StaffMemberId, r => (r.FirstDay, r.LastDay));
        return staff.ToDictionary(s => s.Id, s => new ClaimStaffFacts(
            s.Id, s.FullName, s.Kind, StaffQualifications.LevelOf(s.Qualification), s.QualificationReference, s.EndDate,
            [.. certificates[s.Id]], [.. wages[s.Id]], [.. timeOff[s.Id]]));
    }

    private static async Task<ILookup<Guid, WageRow>> WagesAsync(AlagaDbContext db, List<Guid> staffIds, CancellationToken cancellationToken) =>
        (await db.StaffWages.AsNoTracking()
            .Where(w => staffIds.Contains(w.StaffMemberId))
            .OrderByDescending(w => w.StartsOn).ThenByDescending(w => w.RecordedAtUtc)
            .ToListAsync(cancellationToken))
        .ToLookup(w => w.StaffMemberId, w => new WageRow(w.Id, w.StartsOn, w.HourlyRate, w.IsSalaried, w.RecordedAtUtc, w.RecordedByName));

    private static async Task<IReadOnlyList<SentClaim>> SentAsync(AlagaDbContext db, Guid centreId, DateOnly month, CancellationToken cancellationToken) =>
        [.. (await db.MonthlyClaims.AsNoTracking()
                .Where(c => c.CentreId == centreId && c.Month == month && c.TakenBackAtUtc == null)
                .OrderByDescending(c => c.RecordedAtUtc)
                .ToListAsync(cancellationToken))
            .Select(c => new SentClaim(c.Id, c.SentOn, c.Reference, c.RecordedAtUtc, c.RecordedByName, JsonSerializer.Deserialize<SentLines>(c.Lines) ?? new SentLines([], [])))];

    /// <summary>Whether a child is at the centre, or was: moved to another since, or checked in here.</summary>
    private static Task<bool> IsChildHereAsync(AlagaDbContext db, Guid centreId, Guid childId, CancellationToken cancellationToken) =>
        db.Children.AnyAsync(c => c.Id == childId
            && (c.CentreId == centreId
                || db.ChildMoves.Any(m => m.ChildId == childId && m.FromCentreId == centreId && m.MovedAtUtc != null)
                || db.AttendanceEvents.Any(e => e.ChildId == childId && e.CentreId == centreId)), cancellationToken);

    private sealed record CentreRow(
        Guid Id, Guid OrganisationId, string Name, string Province, string TimeZoneId, TimeOnly? OpensAt, TimeOnly? ClosesAt, bool IsOpen24Hours, bool RemindersOff);

    private async Task<IReadOnlyList<CentreRow>> OpenCentresAsync(AlagaDbContext db, CancellationToken cancellationToken) =>
        [.. (await Centres(db.Centres.OrderBy(c => c.Name)).ToListAsync(cancellationToken)).Where(CanOpen)];

    /// <summary>The centre, when it is in Alberta and its claim is the person's to open.</summary>
    private async Task<CentreRow?> CentreAsync(AlagaDbContext db, Guid centreId, CancellationToken cancellationToken) =>
        await Centres(db.Centres.Where(c => c.Id == centreId)).SingleOrDefaultAsync(cancellationToken) is { } centre && CanOpen(centre) ? centre : null;

    private static IQueryable<CentreRow> Centres(IQueryable<Centre> centres) =>
        centres.AsNoTracking().Select(c => new CentreRow(
            c.Id, c.OrganisationId, c.Name, c.Province, c.TimeZoneId, c.OpensAt, c.ClosesAt, c.IsOpen24Hours, c.ClaimRemindersOff));

    private bool CanOpen(CentreRow centre) => ClaimCalendar.AppliesIn(centre.Province) && ClaimAccess.CanOpen(currentUser.User, centre.Id);

    private string NameOf()
    {
        var name = AlagaClaims.DisplayNameOf(currentUser.User);
        name = string.IsNullOrWhiteSpace(name) ? "A staff member" : name.Trim();
        return name.Length <= MonthlyClaim.MaxNameLength ? name : name[..MonthlyClaim.MaxNameLength];
    }
}
