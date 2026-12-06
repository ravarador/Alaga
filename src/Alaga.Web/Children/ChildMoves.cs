using System.Globalization;
using Alaga.Data;
using Alaga.Data.Auditing;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Ratios;
using Alaga.Web.Attendance;
using Alaga.Web.Classroom;
using Alaga.Web.Identity;
using Alaga.Web.Reports;
using Microsoft.EntityFrameworkCore;
using Alaga.Ratios.Localization;

namespace Alaga.Web.Children;

/// <summary>A room a child can move into.</summary>
public sealed record MoveRoom(Guid Id, string Name);

/// <summary>A centre a child can move to, with its rooms.</summary>
public sealed record MoveDestination(Guid CentreId, string Name, IReadOnlyList<MoveRoom> Rooms);

/// <summary>A move to another centre, as the child's page lists it.</summary>
public sealed record ChildMoveRow(
    Guid Id, string FromCentre, string ToCentre, string ToRoom, DateOnly MovesOn,
    string RecordedByName, DateTimeOffset RecordedAtUtc, DateTimeOffset? MovedAtUtc, DateTimeOffset? CancelledAtUtc, string? CancelledByName)
{
    public bool IsPending => MovedAtUtc is null && CancelledAtUtc is null;

    /// <summary>"Moved from North to East (Cubs) on December 1, 2026", "Moving to …", or "… cancelled".</summary>
    public string Text => MovedAtUtc is not null
        ? Words.Of("Moved from {0} to {1} ({2}) on {3}", FromCentre, ToCentre, ToRoom, ChildMoveRules.Day(MovesOn))
        : CancelledAtUtc is not null
            ? Words.Of("Move from {0} to {1} on {2} cancelled by {3}", FromCentre, ToCentre, ChildMoveRules.Day(MovesOn), CancelledByName)
            : Words.Of("Moving from {0} to {1} ({2}) on {3}", FromCentre, ToCentre, ToRoom, ChildMoveRules.Day(MovesOn));
}

/// <summary>A child's moves between centres, as their page shows them.</summary>
public sealed record ChildMoves(
    Guid ChildId, string ChildName, string CentreName, DateOnly Today, bool CanMove,
    IReadOnlyList<MoveDestination> Destinations, ChildMoveRow? Pending, IReadOnlyList<ChildMoveRow> History);

/// <summary>
/// The rules for moving a child to another centre (Milestone 4.3, task 3). No Ontario rule sets
/// these: a move is the organisation's own decision, and each centre keeps the records it made.
/// </summary>
public static class ChildMoveRules
{
    public static string Day(DateOnly day) => Dates.Format(day, "MMMM d, yyyy");

    /// <summary>What is wrong with a move to record, or nothing.</summary>
    /// <param name="today">Today at the new centre, in its time zone.</param>
    public static IReadOnlyList<string> Check(Guid currentCentreId, Guid? toCentreId, Guid? toRoomId, DateOnly? movesOn, DateOnly today)
    {
        var problems = new List<string>();
        if (toCentreId is null)
        {
            problems.Add(Words.Of("Choose the centre the child moves to."));
        }
        else if (toCentreId == currentCentreId)
        {
            problems.Add(Words.Of("The child is already at that centre."));
        }
        if (toRoomId is null)
        {
            problems.Add(Words.Of("Choose the room at the new centre."));
        }
        if (movesOn is null)
        {
            problems.Add(Words.Of("Enter the first day at the new centre."));
        }
        else if (movesOn < today)
        {
            problems.Add(Words.Of("The first day at the new centre can't be in the past."));
        }
        return problems;
    }

    /// <summary>Whether a move recorded for <paramref name="movesOn"/> is due on <paramref name="today"/>, at the new centre.</summary>
    public static bool IsDue(DateOnly movesOn, DateOnly today) => movesOn <= today;
}

/// <summary>
/// Wakes the mover early: when a move is recorded, or the demo clock moves. Otherwise it checks
/// once a minute.
/// </summary>
public sealed class ChildMoveWake : BackgroundWake
{
    public static readonly TimeSpan CheckEvery = TimeSpan.FromMinutes(1);
}

/// <summary>
/// Moving a child to another centre (Milestone 4.3, task 3). Someone who manages both centres
/// (an owner, or a regional manager of both, <see cref="ChildrenAccess"/>) records the new centre,
/// the room there and the first day. On that day, at midnight at the new centre, the child's centre
/// and room change; a move for today is made at once, unless the child is checked in at the old
/// centre now. The child's record, contacts, health alerts, usual week, reports, observations,
/// incidents, medications and documents belong to the child and go with them; the old centre keeps
/// its attendance and daily records, which name it, for its inspections. Everyone who sees the
/// child sees their moves. Rows go through the tenant-scoped context, so they stay in the
/// organisation and land in the audit log.
/// </summary>
public sealed class ChildMoveService(
    IDbContextFactory<AlagaDbContext> dbFactory, CurrentUser currentUser, TimeProvider time, ClassroomChanges? changes = null)
{
    public const string NotFound = "That child wasn't found.";

    public const string NotAllowed = "Only someone who manages both centres can move a child between them.";

    public const string AlreadyPlanned = "A move is already planned for this child. Cancel it first to plan another.";

    /// <summary>A child's moves and where they could move, or null when the child isn't the person's to see.</summary>
    public async Task<ChildMoves?> ForAsync(Guid childId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var child = await db.Children.AsNoTracking()
            .Where(c => c.Id == childId)
            .Select(c => new { c.Id, c.CentreId, CentreName = c.Centre.Name, c.Centre.TimeZoneId, Name = (string.IsNullOrWhiteSpace(c.PreferredName) ? c.FirstName : c.PreferredName) + " " + c.LastName })
            .SingleOrDefaultAsync(cancellationToken);
        if (child is null || !ChildrenAccess.CanSee(currentUser.User, child.CentreId))
        {
            return null;
        }
        var rows = await RowsAsync(db, childId, cancellationToken);
        var destinations = ChildrenAccess.CanManage(currentUser.User, child.CentreId)
            ? await DestinationsAsync(db, child.CentreId, cancellationToken)
            : [];
        return new ChildMoves(
            child.Id, child.Name, child.CentreName, TodayAt(child.TimeZoneId), destinations.Count > 0, destinations,
            rows.FirstOrDefault(r => r.IsPending), rows.Where(r => !r.IsPending).ToList());
    }

    /// <summary>Records a move. Nothing when saved (and made, if its day is today); otherwise what is wrong.</summary>
    public async Task<IReadOnlyList<string>> RecordAsync(
        Guid childId, Guid? toCentreId, Guid? toRoomId, DateOnly? movesOn, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var child = await db.Children.Include(c => c.Centre).SingleOrDefaultAsync(c => c.Id == childId, cancellationToken);
        if (child is null || !ChildrenAccess.CanSee(currentUser.User, child.CentreId))
        {
            return [NotFound];
        }
        if (!ChildrenAccess.CanManage(currentUser.User, child.CentreId)
            || (toCentreId is { } to && !ChildrenAccess.CanManage(currentUser.User, to)))
        {
            return [NotAllowed];
        }
        var destination = toCentreId is { } centreId
            ? await db.Centres.AsNoTracking().SingleOrDefaultAsync(c => c.Id == centreId, cancellationToken)
            : null;
        if (toCentreId is not null && destination is null)
        {
            return [Words.Of("That centre wasn't found.")];
        }
        var today = TodayAt(destination?.TimeZoneId ?? child.Centre.TimeZoneId);
        var problems = ChildMoveRules.Check(child.CentreId, toCentreId, toRoomId, movesOn, today);
        if (problems.Count > 0)
        {
            return problems;
        }
        if (!await db.Rooms.AnyAsync(r => r.Id == toRoomId && r.CentreId == toCentreId, cancellationToken))
        {
            return [Words.Of("Choose a room at the new centre.")];
        }
        if (await db.ChildMoves.AnyAsync(m => m.ChildId == childId && m.MovedAtUtc == null && m.CancelledAtUtc == null, cancellationToken))
        {
            return [AlreadyPlanned];
        }
        var now = time.GetUtcNow();
        var dueNow = ChildMoveRules.IsDue(movesOn!.Value, today);
        if (dueNow && await IsCheckedInAsync(db, child, now, cancellationToken))
        {
            return [Words.Of("{0} is checked in at {1} now. Check them out first, or choose a later day.", child.DisplayName, child.Centre.Name)];
        }
        var name = AlagaClaims.DisplayNameOf(currentUser.User) is { Length: > 0 } shown ? shown : "Someone";
        var move = new ChildMove
        {
            Id = Guid.NewGuid(),
            OrganisationId = child.OrganisationId,
            ChildId = child.Id,
            FromCentreId = child.CentreId,
            ToCentreId = toCentreId!.Value,
            ToRoomId = toRoomId!.Value,
            MovesOn = movesOn.Value,
            RecordedAtUtc = now,
            RecordedByName = name[..Math.Min(name.Length, ChildMove.MaxNameLength)],
        };
        db.ChildMoves.Add(move);
        var from = child.CentreId;
        if (dueNow)
        {
            ChildMoving.Apply(child, move, now);
        }
        await db.SaveChangesAsync(cancellationToken);
        if (dueNow)
        {
            changes?.Publish(from);
            changes?.Publish(move.ToCentreId);
        }
        return [];
    }

    /// <summary>Calls off a move before its day. Null when cancelled; otherwise why not.</summary>
    public async Task<string?> CancelAsync(Guid moveId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var move = await db.ChildMoves.SingleOrDefaultAsync(m => m.Id == moveId, cancellationToken);
        if (move is null || !ChildrenAccess.CanSee(currentUser.User, move.FromCentreId))
        {
            return Words.Of("That move wasn't found.");
        }
        if (!ChildrenAccess.CanManage(currentUser.User, move.FromCentreId) || !ChildrenAccess.CanManage(currentUser.User, move.ToCentreId))
        {
            return NotAllowed;
        }
        if (!move.IsPending)
        {
            return move.MovedAtUtc is not null ? Words.Of("The child has already moved.") : Words.Of("That move was already cancelled.");
        }
        var name = AlagaClaims.DisplayNameOf(currentUser.User) is { Length: > 0 } shown ? shown : "Someone";
        move.CancelledAtUtc = time.GetUtcNow();
        move.CancelledByName = name[..Math.Min(name.Length, ChildMove.MaxNameLength)];
        await db.SaveChangesAsync(cancellationToken);
        return null;
    }

    /// <summary>Every move of a child, the latest recorded first.</summary>
    private static async Task<List<ChildMoveRow>> RowsAsync(AlagaDbContext db, Guid childId, CancellationToken cancellationToken) =>
        await db.ChildMoves.AsNoTracking()
            .Where(m => m.ChildId == childId)
            .OrderByDescending(m => m.RecordedAtUtc)
            .Select(m => new ChildMoveRow(
                m.Id, m.FromCentre.Name, m.ToCentre.Name, m.ToRoom.Name, m.MovesOn,
                m.RecordedByName, m.RecordedAtUtc, m.MovedAtUtc, m.CancelledAtUtc, m.CancelledByName))
            .ToListAsync(cancellationToken);

    /// <summary>The other centres the person manages, with their rooms; a centre with no rooms can't take a child.</summary>
    private async Task<IReadOnlyList<MoveDestination>> DestinationsAsync(AlagaDbContext db, Guid currentCentreId, CancellationToken cancellationToken)
    {
        var centres = (await db.Centres.AsNoTracking()
                .Where(c => c.Id != currentCentreId)
                .Select(c => new { c.Id, c.Name, Rooms = c.Rooms.OrderBy(r => r.Name).Select(r => new MoveRoom(r.Id, r.Name)).ToList() })
                .ToListAsync(cancellationToken))
            .Where(c => c.Rooms.Count > 0 && ChildrenAccess.CanManage(currentUser.User, c.Id))
            .OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(c => new MoveDestination(c.Id, c.Name, c.Rooms))
            .ToList();
        return centres;
    }

    /// <summary>Whether the child is checked in at their centre now, from today's attendance there.</summary>
    private static async Task<bool> IsCheckedInAsync(AlagaDbContext db, Child child, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById(child.Centre.TimeZoneId);
        var (from, until) = AttendanceService.DayInUtc(DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime), zone);
        var events = (await db.AttendanceEvents.AsNoTracking()
                .Where(e => e.CentreId == child.CentreId && e.OccurredAtUtc >= from && e.OccurredAtUtc < until)
                .ToListAsync(cancellationToken))
            .Select(e => e.ToRecord())
            .OrderBy(e => e.OccurredAtUtc).ThenBy(e => e.ReceivedAtUtc).ThenBy(e => e.Id);
        return AttendanceReplay.Replay(events).Children.TryGetValue(child.Id, out var presence) && presence.Status == ChildStatus.Present;
    }

    private DateOnly TodayAt(string timeZoneId) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time.GetUtcNow(), TimeZoneInfo.FindSystemTimeZoneById(timeZoneId)).DateTime);
}

/// <summary>
/// Makes the moves whose day has come (Milestone 4.3, task 3): at midnight at the new centre, the
/// child's centre and room change, as one audited save per move. A move already made or cancelled
/// can't be made again (the trigger refuses it), so two servers make it once. Times follow the
/// app's clock, so the demo clock can move to the day.
/// </summary>
public static class ChildMoving
{
    public const string ActorName = "Move to another centre";

    /// <summary>Changes the child's centre and room, and marks the move made.</summary>
    public static void Apply(Child child, ChildMove move, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(child);
        ArgumentNullException.ThrowIfNull(move);
        child.CentreId = move.ToCentreId;
        child.RoomId = move.ToRoomId;
        move.MovedAtUtc = now;
    }

    /// <summary>Makes every move that is due; returns how many were made.</summary>
    public static async Task<int> MoveDueAsync(
        DbContextOptions<AlagaDbContext> options, TimeProvider time, ILogger logger, ClassroomChanges? changes = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);
        var now = time.GetUtcNow();
        List<(Guid MoveId, Guid OrganisationId)> due;
        await using (var system = new AlagaDbContext(options, new FixedTenantContext(TenantScope.System), FixedAuditActor.System, time))
        {
            var waiting = await system.ChildMoves.AsNoTracking()
                .Where(m => m.MovedAtUtc == null && m.CancelledAtUtc == null)
                .Select(m => new { m.Id, m.OrganisationId, m.MovesOn, m.ToCentre.TimeZoneId })
                .ToListAsync(cancellationToken);
            due = waiting
                .Where(m => ChildMoveRules.IsDue(m.MovesOn, DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, TimeZoneInfo.FindSystemTimeZoneById(m.TimeZoneId)).DateTime)))
                .OrderBy(m => m.MovesOn)
                .Select(m => (m.Id, m.OrganisationId))
                .ToList();
        }

        var moved = 0;
        foreach (var (moveId, organisationId) in due)
        {
            try
            {
                await using var db = new AlagaDbContext(
                    options, new FixedTenantContext(TenantScope.ForOrganisation(organisationId)), new FixedAuditActor(null, ActorName), time);
                var move = await db.ChildMoves.SingleAsync(m => m.Id == moveId, cancellationToken);
                if (!move.IsPending)
                {
                    continue;
                }
                var child = await db.Children.SingleAsync(c => c.Id == move.ChildId, cancellationToken);
                var from = child.CentreId;
                Apply(child, move, now);
                await db.SaveChangesAsync(cancellationToken);
                changes?.Publish(from);
                changes?.Publish(move.ToCentreId);
                moved++;
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                // One child's failure mustn't stop the others' moves; the next run tries again.
                logger.LogError(e, "Move {MoveId} in organisation {OrganisationId} couldn't be made.", moveId, organisationId);
            }
        }
        return moved;
    }
}

/// <summary>Runs <see cref="ChildMoving.MoveDueAsync"/> once a minute, or when woken.</summary>
public sealed class ChildMover(
    IServiceScopeFactory scopes, ChildMoveWake wake, TimeProvider time, ILogger<ChildMover> logger, ClassroomChanges? changes = null) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var options = scope.ServiceProvider.GetRequiredService<DbContextOptions<AlagaDbContext>>();
                await ChildMoving.MoveDueAsync(options, time, logger, changes, stoppingToken);
            }
            catch (Exception e) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(e, "The moves to other centres couldn't run; they try again in a minute.");
            }

            try
            {
                await wake.WaitAsync(ChildMoveWake.CheckEvery, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }
}
