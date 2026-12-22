using Alaga.Data;
using Alaga.Data.Entities;
using Alaga.Ratios;
using Alaga.Web.Attendance;
using Alaga.Web.Identity;
using Alaga.Web.Schedule;
using Alaga.Web.Staff;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Alaga.Ratios.Localization;

namespace Alaga.Web.Safety;

public sealed record RollCallPerson(Guid EntryId, RollCallPersonKind Kind, string Name, DateTimeOffset? AccountedAtUtc, string? AccountedByName)
{
    public bool Accounted => AccountedAtUtc is not null;
}

/// <summary>A room on the roll call, with the children and staff who were in it; <see cref="RoomId"/> is null for staff in no room.</summary>
public sealed record RollCallRoom(Guid? RoomId, string Name, IReadOnlyList<RollCallPerson> Children, IReadOnlyList<RollCallPerson> Staff)
{
    public int Total => Children.Count + Staff.Count;

    public int Accounted => Children.Count(p => p.Accounted) + Staff.Count(p => p.Accounted);
}

public sealed record RollCallView(
    Guid Id, Guid CentreId, string CentreName, string TimeZoneId, string Reason,
    DateTimeOffset StartedAtUtc, string StartedByName, DateTimeOffset? EndedAtUtc, string? EndedByName,
    IReadOnlyList<RollCallRoom> Rooms)
{
    public int Total => Rooms.Sum(r => r.Total);

    public int Accounted => Rooms.Sum(r => r.Accounted);

    public bool Ended => EndedAtUtc is not null;
}

public sealed record RollCallSummary(Guid Id, string Reason, DateTimeOffset StartedAtUtc, DateTimeOffset? EndedAtUtc, int Total, int Accounted);

public sealed record CentreRollCalls(Guid CentreId, string CentreName, string TimeZoneId, IReadOnlyList<RollCallSummary> RollCalls);

/// <summary>The words of an emergency roll call (Milestone 3.5, task 3).</summary>
public static class RollCallRules
{
    /// <summary>What is wrong with a reason for a roll call; empty when it can start.</summary>
    public static IReadOnlyList<string> CheckReason(string? reason) =>
        string.IsNullOrWhiteSpace(reason) ? [Words.Of("Say why: for example \"Fire alarm\" or \"Fire drill\".")]
        : reason.Trim().Length > EmergencyRollCall.MaxReasonLength ? [Words.Of("Keep the reason to {0} characters.", EmergencyRollCall.MaxReasonLength)]
        : [];

    /// <summary>"12 of 15 accounted for", or "Everyone is accounted for: 15 of 15".</summary>
    public static string Progress(int accounted, int total) =>
        total == 0 ? Words.Of("Nobody was checked in or on the clock.")
        : accounted == total ? Words.Of("Everyone is accounted for: {0} of {1}.", accounted, total)
        : Words.Of("{0} of {1} accounted for.", accounted, total);

    /// <summary>
    /// The rooms on a roll call, in the order given, then staff in no room; within each, children
    /// then staff, by name.
    /// </summary>
    public static IReadOnlyList<RollCallRoom> Rooms(IEnumerable<EmergencyRollCallEntry> entries, IReadOnlyList<(Guid Id, string Name)> roomOrder)
    {
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentNullException.ThrowIfNull(roomOrder);
        var list = entries.ToList();
        RollCallPerson Person(EmergencyRollCallEntry e) => new(e.Id, e.Kind, e.Name, e.AccountedAtUtc, e.AccountedByName);
        List<RollCallPerson> Of(IEnumerable<EmergencyRollCallEntry> group, RollCallPersonKind kind) =>
            group.Where(e => e.Kind == kind).OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase).Select(Person).ToList();
        var order = roomOrder.Select((r, i) => (r.Id, i)).ToDictionary(x => x.Id, x => x.i);
        return list
            .GroupBy(e => e.RoomId)
            .OrderBy(g => g.Key is { } id ? order.GetValueOrDefault(id, int.MaxValue - 1) : int.MaxValue)
            .ThenBy(g => g.First().RoomName, StringComparer.CurrentCultureIgnoreCase)
            .Select(g => new RollCallRoom(g.Key, g.Key is null ? Words.Of("Staff not in a room") : g.First().RoomName ?? Words.Of("A room"),
                Of(g, RollCallPersonKind.Child), Of(g, RollCallPersonKind.Staff)))
            .ToList();
    }
}

/// <summary>
/// Emergency roll calls (Milestone 3.5, task 3): a centre's managers (<see cref="StaffAccess"/>)
/// start one; it lists, room by room, the children checked in and the staff on the clock or signed
/// in to a room at that moment; each is marked accounted for, once, and the roll call ends when
/// everyone is, or when the director ends it. Rows go through the tenant-scoped context, so they
/// stay in the organisation and land in the audit log.
/// </summary>
public sealed class RollCallService(IDbContextFactory<AlagaDbContext> dbFactory, CurrentUser currentUser, TimeProvider time)
{
    public const string NotFound = "That roll call wasn't found.";

    public const string CentreNotFound = "That centre wasn't found.";

    public const string AlreadyEnded = "That roll call has ended.";

    /// <summary>A centre's roll calls, newest first, or null when the centre isn't the person's to manage.</summary>
    public async Task<CentreRollCalls?> ListAsync(Guid centreId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var centre = await CentreAsync(db, centreId, cancellationToken);
        if (centre is null)
        {
            return null;
        }
        var rollCalls = await db.EmergencyRollCalls.AsNoTracking()
            .Where(r => r.CentreId == centreId)
            .OrderByDescending(r => r.StartedAtUtc)
            .Select(r => new
            {
                r.Id, r.Reason, r.StartedAtUtc, r.EndedAtUtc,
                Total = db.EmergencyRollCallEntries.Count(e => e.RollCallId == r.Id),
                Accounted = db.EmergencyRollCallEntries.Count(e => e.RollCallId == r.Id && e.AccountedAtUtc != null),
            })
            .ToListAsync(cancellationToken);
        return new CentreRollCalls(centre.Id, centre.Name, centre.TimeZoneId,
            rollCalls.Select(r => new RollCallSummary(r.Id, r.Reason, r.StartedAtUtc, r.EndedAtUtc, r.Total, r.Accounted)).ToList());
    }

    /// <summary>
    /// Starts a roll call at a centre with everyone present now: its id, or what is wrong. When
    /// one is already going at the centre, its id, so pressing twice opens the same one.
    /// </summary>
    public async Task<(Guid? Id, IReadOnlyList<string> Problems)> StartAsync(Guid centreId, string? reason, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var centre = await CentreAsync(db, centreId, cancellationToken);
        if (centre is null)
        {
            return (null, [Words.Of(CentreNotFound)]);
        }
        if (await db.EmergencyRollCalls.Where(r => r.CentreId == centreId && r.EndedAtUtc == null).Select(r => (Guid?)r.Id).FirstOrDefaultAsync(cancellationToken) is { } open)
        {
            return (open, []);
        }
        var problems = RollCallRules.CheckReason(reason);
        if (problems.Count > 0)
        {
            return (null, problems);
        }

        var now = time.GetUtcNow();
        var zone = CentreTime.Zone(centre.TimeZoneId);
        var today = TimesheetRules.LocalDay(now, zone);
        var (from, until) = AttendanceService.DayInUtc(today, zone);
        var events = await db.AttendanceEvents.AsNoTracking()
            .Where(e => e.CentreId == centreId && e.OccurredAtUtc >= from && e.OccurredAtUtc < until && e.OccurredAtUtc <= now)
            .ToListAsync(cancellationToken);
        var presence = AttendanceReplay.Replay(events.Select(e => e.ToRecord()).OrderBy(e => e.OccurredAtUtc).ThenBy(e => e.ReceivedAtUtc).ThenBy(e => e.Id));
        var rooms = await db.Rooms.AsNoTracking().Where(r => r.CentreId == centreId).ToDictionaryAsync(r => r.Id, r => r.Name, cancellationToken);

        var presentChildren = presence.Children.Where(c => c.Value.Status == ChildStatus.Present).ToDictionary(c => c.Key, c => c.Value.RoomId);
        var childIds = presentChildren.Keys.ToList();
        var children = await db.Children.AsNoTracking()
            .Where(c => childIds.Contains(c.Id))
            .Select(c => new { c.Id, c.FirstName, c.LastName, c.RoomId })
            .ToListAsync(cancellationToken);

        // Staff: those signed in to a room, and those on the time clock (in, or on a break).
        var staff = await db.Staff.AsNoTracking().Where(s => s.CentreId == centreId).ToDictionaryAsync(s => s.Id, s => s.FullName, cancellationToken);
        var staffIds = staff.Keys.ToList();
        var latest = await db.TimePunches.AsNoTracking()
            .Where(p => staffIds.Contains(p.StaffMemberId) && p.AtUtc <= now)
            .GroupBy(p => p.StaffMemberId)
            .Select(g => g.OrderByDescending(p => p.AtUtc).First())
            .ToListAsync(cancellationToken);
        var onTheClock = latest
            .Where(p => TimeClockRules.StatusOf([new PunchRow(p.Id, p.StaffMemberId, p.Kind, p.AtUtc)]).State != ClockState.Out)
            .Select(p => p.StaffMemberId);
        var presentStaff = presence.Staff.Keys.Concat(onTheClock).Where(staff.ContainsKey).Distinct().ToList();

        var rollCall = new EmergencyRollCall
        {
            Id = Guid.NewGuid(),
            OrganisationId = centre.OrganisationId,
            CentreId = centreId,
            Reason = reason!.Trim(),
            StartedAtUtc = now,
            StartedByName = NameOf(),
        };
        db.EmergencyRollCalls.Add(rollCall);
        EmergencyRollCallEntry Entry(RollCallPersonKind kind, Guid personId, string name, Guid? roomId) => new()
        {
            Id = Guid.NewGuid(),
            OrganisationId = centre.OrganisationId,
            CentreId = centreId,
            RollCallId = rollCall.Id,
            Kind = kind,
            PersonId = personId,
            Name = name.Length <= EmergencyRollCallEntry.MaxPersonNameLength ? name : name[..EmergencyRollCallEntry.MaxPersonNameLength],
            RoomId = roomId,
            RoomName = roomId is { } id && rooms.TryGetValue(id, out var roomName) ? roomName : null,
        };
        foreach (var child in children)
        {
            // The room the child was checked in to; the child's own room if the check-in named none.
            var roomId = presentChildren[child.Id] ?? child.RoomId;
            db.EmergencyRollCallEntries.Add(Entry(RollCallPersonKind.Child, child.Id, $"{child.FirstName} {child.LastName}".Trim(), roomId is { } r && rooms.ContainsKey(r) ? r : null));
        }
        foreach (var staffId in presentStaff)
        {
            var roomId = presence.Staff.TryGetValue(staffId, out var where) && rooms.ContainsKey(where.RoomId) ? where.RoomId : (Guid?)null;
            db.EmergencyRollCallEntries.Add(Entry(RollCallPersonKind.Staff, staffId, staff[staffId], roomId));
        }
        await db.SaveChangesAsync(cancellationToken);
        return (rollCall.Id, []);
    }

    /// <summary>A roll call, room by room, or null when it isn't there or isn't the person's to see.</summary>
    public async Task<RollCallView?> ViewAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var rollCall = await db.EmergencyRollCalls.AsNoTracking().SingleOrDefaultAsync(r => r.Id == id, cancellationToken);
        var centre = rollCall is null ? null : await CentreAsync(db, rollCall.CentreId, cancellationToken);
        if (rollCall is null || centre is null)
        {
            return null;
        }
        var entries = await db.EmergencyRollCallEntries.AsNoTracking().Where(e => e.RollCallId == id).ToListAsync(cancellationToken);
        var roomOrder = await db.Rooms.AsNoTracking().Where(r => r.CentreId == centre.Id).OrderBy(r => r.Name).Select(r => new { r.Id, r.Name }).ToListAsync(cancellationToken);
        return new RollCallView(rollCall.Id, centre.Id, centre.Name, centre.TimeZoneId, rollCall.Reason,
            rollCall.StartedAtUtc, rollCall.StartedByName, rollCall.EndedAtUtc, rollCall.EndedByName,
            RollCallRules.Rooms(entries, roomOrder.Select(r => (r.Id, r.Name)).ToList()));
    }

    /// <summary>
    /// Marks one person accounted for; the roll call ends when the last one is. Marking someone
    /// already accounted for is fine (two people may press at once). Nothing when saved; otherwise
    /// what is wrong.
    /// </summary>
    public async Task<IReadOnlyList<string>> AccountAsync(Guid rollCallId, Guid entryId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var rollCall = await db.EmergencyRollCalls.SingleOrDefaultAsync(r => r.Id == rollCallId, cancellationToken);
        if (rollCall is null || await CentreAsync(db, rollCall.CentreId, cancellationToken) is null)
        {
            return [Words.Of(NotFound)];
        }
        var entry = await db.EmergencyRollCallEntries.SingleOrDefaultAsync(e => e.Id == entryId && e.RollCallId == rollCallId, cancellationToken);
        if (entry is null)
        {
            return [Words.Of(NotFound)];
        }
        if (entry.AccountedAtUtc is not null)
        {
            return [];
        }
        if (rollCall.EndedAtUtc is not null)
        {
            return [Words.Of(AlreadyEnded)];
        }
        var now = time.GetUtcNow();
        var name = NameOf();
        entry.AccountedAtUtc = now;
        entry.AccountedByName = name;
        if (!await db.EmergencyRollCallEntries.AnyAsync(e => e.RollCallId == rollCallId && e.Id != entryId && e.AccountedAtUtc == null, cancellationToken))
        {
            rollCall.EndedAtUtc = now;
            rollCall.EndedByName = name;
        }
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException e) when (e.InnerException is SqlException { Number: 51000 })
        {
            // Someone else marked them, or ended the roll call, a moment before.
            return [];
        }
        // The last two people marked at the same moment each still see the other missing. So look
        // once more now that this mark is saved: whichever was saved last ends the roll call.
        if (rollCall.EndedAtUtc is null
            && !await db.EmergencyRollCallEntries.AnyAsync(e => e.RollCallId == rollCallId && e.AccountedAtUtc == null, cancellationToken))
        {
            await EndAsync(rollCallId, cancellationToken);
        }
        return [];
    }

    /// <summary>Ends a roll call before everyone is accounted for; those who aren't stay so on the record.</summary>
    public async Task<IReadOnlyList<string>> EndAsync(Guid rollCallId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var rollCall = await db.EmergencyRollCalls.SingleOrDefaultAsync(r => r.Id == rollCallId, cancellationToken);
        if (rollCall is null || await CentreAsync(db, rollCall.CentreId, cancellationToken) is null)
        {
            return [Words.Of(NotFound)];
        }
        if (rollCall.EndedAtUtc is not null)
        {
            return [];
        }
        rollCall.EndedAtUtc = time.GetUtcNow();
        rollCall.EndedByName = NameOf();
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException e) when (e.InnerException is SqlException { Number: 51000 })
        {
            // It ended a moment before.
        }
        return [];
    }

    private sealed record CentreRow(Guid Id, Guid OrganisationId, string Name, string TimeZoneId);

    private async Task<CentreRow?> CentreAsync(AlagaDbContext db, Guid centreId, CancellationToken cancellationToken)
    {
        var centre = await db.Centres.AsNoTracking()
            .Where(c => c.Id == centreId)
            .Select(c => new CentreRow(c.Id, c.OrganisationId, c.Name, c.TimeZoneId))
            .SingleOrDefaultAsync(cancellationToken);
        return centre is not null && StaffAccess.CanManage(currentUser.User, centre.Id) ? centre : null;
    }

    private string NameOf()
    {
        var name = AlagaClaims.DisplayNameOf(currentUser.User);
        name = string.IsNullOrWhiteSpace(name) ? "A staff member" : name.Trim();
        return name.Length <= EmergencyRollCall.MaxNameLength ? name : name[..EmergencyRollCall.MaxNameLength];
    }
}
