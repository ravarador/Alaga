using System.Globalization;
using Alaga.Data;
using Alaga.Data.Entities;
using Alaga.Web.Identity;
using Alaga.Web.Staff;
using Alaga.Web.Tablets;
using Microsoft.EntityFrameworkCore;
using Alaga.Ratios.Localization;
using Alaga.Ratios;

namespace Alaga.Web.Schedule;

/// <summary>Where a staff member stands on the time clock.</summary>
public enum ClockState
{
    Out,

    In,

    OnBreak,
}

/// <summary>A punch as recorded.</summary>
public sealed record PunchRow(Guid Id, Guid StaffId, TimePunchKind Kind, DateTimeOffset AtUtc);

/// <summary>Where a staff member stands, and since when (null when they have never punched).</summary>
public sealed record ClockStatus(ClockState State, DateTimeOffset? SinceUtc);

/// <summary>The unlocked staff member's time clock on a tablet: where they stand and today's punches, at the centre.</summary>
public sealed record TabletClock(string StaffName, string TimeZoneId, ClockStatus Status, IReadOnlyList<PunchRow> Today);

/// <summary>A staff member on the clock now, at a centre.</summary>
public sealed record OnTheClock(Guid StaffId, string FullName, ClockState State, DateTimeOffset SinceUtc);

/// <summary>Who is on the clock at a centre now, with the centre's time zone and day for showing times.</summary>
public sealed record CentreClock(string TimeZoneId, DateOnly Today, IReadOnlyList<OnTheClock> Staff);

/// <summary>The time clock's rules (Milestone 3.4, task 4).</summary>
public static class TimeClockRules
{
    /// <summary>Where someone stands after their latest punch.</summary>
    public static ClockStatus StatusOf(IEnumerable<PunchRow> punches)
    {
        ArgumentNullException.ThrowIfNull(punches);
        var latest = punches.OrderBy(p => p.AtUtc).LastOrDefault();
        return latest is null
            ? new ClockStatus(ClockState.Out, null)
            : new ClockStatus(latest.Kind switch
            {
                TimePunchKind.ClockIn or TimePunchKind.BreakEnd => ClockState.In,
                TimePunchKind.BreakStart => ClockState.OnBreak,
                _ => ClockState.Out,
            }, latest.AtUtc);
    }

    /// <summary>The punches that can come next: in when out; a break or out when in; the break's end when on one.</summary>
    public static IReadOnlyList<TimePunchKind> Next(ClockState state) => state switch
    {
        ClockState.Out => [TimePunchKind.ClockIn],
        ClockState.In => [TimePunchKind.BreakStart, TimePunchKind.ClockOut],
        _ => [TimePunchKind.BreakEnd],
    };

    /// <summary>Why a punch can't come now, or null when it can.</summary>
    public static string? Refusal(ClockState state, TimePunchKind kind) =>
        Next(state).Contains(kind) ? null : state switch
        {
            ClockState.Out => Words.Of("You're not clocked in."),
            ClockState.OnBreak => Words.Of("You're on a break: end it first."),
            _ => kind == TimePunchKind.ClockIn ? Words.Of("You're already clocked in.") : Words.Of("You're not on a break."),
        };

    /// <summary>The button: "Clock in".</summary>
    public static string Button(TimePunchKind kind) => kind switch
    {
        TimePunchKind.ClockIn => Words.Of("Clock in"),
        TimePunchKind.BreakStart => Words.Of("Start a break"),
        TimePunchKind.BreakEnd => Words.Of("End the break"),
        _ => Words.Of("Clock out"),
    };

    /// <summary>What happened: "Clocked in".</summary>
    public static string Describe(TimePunchKind kind) => kind switch
    {
        TimePunchKind.ClockIn => Words.Of("Clocked in"),
        TimePunchKind.BreakStart => Words.Of("Break started"),
        TimePunchKind.BreakEnd => Words.Of("Break ended"),
        _ => Words.Of("Clocked out"),
    };

    /// <summary>A time at the centre: "7:02 AM" today, "December 5 at 7:02 AM" another day.</summary>
    public static string At(DateTimeOffset utc, TimeZoneInfo zone, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(zone);
        var local = TimeZoneInfo.ConvertTime(utc, zone);
        var time = Dates.Format(local, "h:mm tt");
        return DateOnly.FromDateTime(local.DateTime) == today ? time : Words.Of("{0} at {1}", Dates.Format(local, "MMMM d"), time);
    }

    /// <summary>"Clocked in since 7:02 AM", "On a break since 10:15 AM", "Clocked out".</summary>
    public static string StatusText(ClockStatus status, TimeZoneInfo zone, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(status);
        return status switch
        {
            { State: ClockState.In, SinceUtc: { } since } => Words.Of("Clocked in since {0}", At(since, zone, today)),
            { State: ClockState.OnBreak, SinceUtc: { } since } => Words.Of("On a break since {0}", At(since, zone, today)),
            _ => Words.Of("Clocked out"),
        };
    }
}

/// <summary>
/// The time clock (Milestone 3.4, task 4). A staff member punches on a registered classroom tablet
/// they unlocked with their PIN, so the tablet's session says who and where; the session is checked
/// on each punch, as for the room screen. The centre's managers (<see cref="StaffAccess"/>) see who
/// is on the clock. Rows go through the tenant-scoped context, so they stay in the organisation and
/// land in the audit log.
/// </summary>
public sealed class TimeClockService(
    IDbContextFactory<AlagaDbContext> dbFactory, CurrentUser currentUser, TabletService tablets, TimeProvider time)
{
    public const string Locked = "The tablet is locked. Unlock it with your PIN to use the time clock.";

    /// <summary>The unlocked staff member's clock, or null when the tablet's session isn't valid.</summary>
    public async Task<TabletClock?> MineAsync(CancellationToken cancellationToken = default)
    {
        if (await SessionAsync(cancellationToken) is not { } session)
        {
            return null;
        }
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var zone = await db.Centres.Where(c => c.Id == session.CentreId).Select(c => c.TimeZoneId).SingleAsync(cancellationToken);
        var punches = await PunchesAsync(db, session.StaffId, cancellationToken);
        var timeZone = CentreTime.Zone(zone);
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time.GetUtcNow(), timeZone).DateTime);
        return new TabletClock(AlagaClaims.DisplayNameOf(currentUser.User) ?? "", zone, TimeClockRules.StatusOf(punches),
            punches.Where(p => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(p.AtUtc, timeZone).DateTime) == today).ToList());
    }

    /// <summary>
    /// Records a punch for the unlocked staff member, now. Null when recorded (or already recorded
    /// with this id); otherwise why not.
    /// </summary>
    public async Task<string?> PunchAsync(Guid punchId, TimePunchKind kind, CancellationToken cancellationToken = default)
    {
        if (await SessionAsync(cancellationToken) is not { } session)
        {
            return Words.Of(Locked);
        }
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        if (await db.TimePunches.AnyAsync(p => p.Id == punchId, cancellationToken))
        {
            return null;
        }
        var punches = await PunchesAsync(db, session.StaffId, cancellationToken);
        if (TimeClockRules.Refusal(TimeClockRules.StatusOf(punches).State, kind) is { } refusal)
        {
            return refusal;
        }
        var name = AlagaClaims.DisplayNameOf(currentUser.User) is { Length: > 0 } shown ? shown : "A staff member";
        db.TimePunches.Add(new TimePunch
        {
            Id = punchId,
            OrganisationId = session.OrganisationId,
            CentreId = session.CentreId,
            StaffMemberId = session.StaffId,
            Kind = kind,
            AtUtc = time.GetUtcNow(),
            TabletId = session.TabletId,
            RecordedByName = name[..Math.Min(name.Length, TimePunch.MaxNameLength)],
        });
        await db.SaveChangesAsync(cancellationToken);
        return null;
    }

    /// <summary>The staff on the clock now at a centre, by name; null for anyone who doesn't manage its staff.</summary>
    public async Task<CentreClock?> OnTheClockAsync(Guid centreId, CancellationToken cancellationToken = default)
    {
        if (!StaffAccess.CanManage(currentUser.User, centreId))
        {
            return null;
        }
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        if (await db.Centres.Where(c => c.Id == centreId).Select(c => c.TimeZoneId).SingleOrDefaultAsync(cancellationToken) is not { } zone)
        {
            return null;
        }
        return new CentreClock(zone, CentreTime.DayAt(time.GetUtcNow(), zone), await OnTheClockAsync(db, centreId, cancellationToken));
    }

    /// <summary>
    /// The staff clocked in or on a break at a centre, by name, read by a service that has checked who
    /// asks: for the schedule page, and the attendance page's staff who aren't in a room.
    /// </summary>
    internal static async Task<List<OnTheClock>> OnTheClockAsync(AlagaDbContext db, Guid centreId, CancellationToken cancellationToken)
    {
        var staff = await db.Staff.AsNoTracking().Where(s => s.CentreId == centreId).ToDictionaryAsync(s => s.Id, s => s.FullName, cancellationToken);
        var ids = staff.Keys.ToList();
        // Each staff member's latest punch.
        var latest = await db.TimePunches.AsNoTracking()
            .Where(p => ids.Contains(p.StaffMemberId))
            .GroupBy(p => p.StaffMemberId)
            .Select(g => g.OrderByDescending(p => p.AtUtc).First())
            .ToListAsync(cancellationToken);
        return latest
            .Select(p => (p, Status: TimeClockRules.StatusOf([new PunchRow(p.Id, p.StaffMemberId, p.Kind, p.AtUtc)])))
            .Where(x => x.Status.State != ClockState.Out)
            .Select(x => new OnTheClock(x.p.StaffMemberId, staff[x.p.StaffMemberId], x.Status.State, x.p.AtUtc))
            .OrderBy(o => o.FullName, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    /// <summary>A staff member's punches, oldest first.</summary>
    internal static async Task<List<PunchRow>> PunchesAsync(AlagaDbContext db, Guid staffId, CancellationToken cancellationToken) =>
        await db.TimePunches.AsNoTracking()
            .Where(p => p.StaffMemberId == staffId)
            .OrderBy(p => p.AtUtc)
            .Select(p => new PunchRow(p.Id, p.StaffMemberId, p.Kind, p.AtUtc))
            .ToListAsync(cancellationToken);

    private Task<TabletStaffSession?> SessionAsync(CancellationToken cancellationToken) =>
        TabletStaffSession.OfAsync(currentUser, tablets, cancellationToken);
}
