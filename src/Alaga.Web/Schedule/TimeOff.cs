using Alaga.Data;
using Alaga.Data.Entities;
using Alaga.Web.Identity;
using Alaga.Web.Planner;
using Alaga.Web.Staff;
using Alaga.Web.Tablets;
using Microsoft.EntityFrameworkCore;
using Alaga.Ratios.Localization;

namespace Alaga.Web.Schedule;

/// <summary>Days off to ask for. The note is optional.</summary>
public sealed record TimeOffInput(DateOnly? FirstDay, DateOnly? LastDay, string? Note);

/// <summary>A time off request, as the tablet and the schedule show it.</summary>
public sealed record TimeOffRow(
    Guid Id, Guid StaffId, string StaffName, DateOnly FirstDay, DateOnly LastDay, string? Note, TimeOffState State,
    DateTimeOffset RequestedAtUtc, string? DecidedByName)
{
    /// <summary>"Monday, December 14", or "Monday, December 14 to Friday, December 18".</summary>
    public string Days => TimeOffRules.Days(FirstDay, LastDay);

    public bool Covers(DateOnly day) => FirstDay <= day && day <= LastDay;
}

/// <summary>The unlocked staff member's requests still to come, on the tablet.</summary>
public sealed record TabletTimeOff(string StaffName, DateOnly Today, IReadOnlyList<TimeOffRow> Requests);

/// <summary>The rules for asking for time off (Milestone 3.4, task 5).</summary>
public static class TimeOffRules
{
    /// <summary>"Monday, December 14", or "Monday, December 14 to Friday, December 18".</summary>
    public static string Days(DateOnly first, DateOnly last) =>
        first == last ? PlannerRules.Day(first) : Words.Of("{0} to {1}", PlannerRules.Day(first), PlannerRules.Day(last));

    /// <summary>"Waiting for a decision", "Approved", "Declined".</summary>
    public static string StateText(TimeOffState state) => state switch
    {
        TimeOffState.Approved => Words.Of("Approved"),
        TimeOffState.Declined => Words.Of("Declined"),
        _ => Words.Of("Waiting for a decision"),
    };

    /// <summary>What is wrong with a request, in the form's order, or nothing.</summary>
    /// <param name="others">The staff member's requests that aren't declined.</param>
    public static IReadOnlyList<string> Check(TimeOffInput input, IReadOnlyCollection<TimeOffRow> others, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(others);
        var problems = new List<string>();
        if (input.FirstDay is null)
        {
            problems.Add(Words.Of("Choose the first day off."));
        }
        if (input.LastDay is null)
        {
            problems.Add(Words.Of("Choose the last day off."));
        }
        if (input is { FirstDay: { } from, LastDay: { } to })
        {
            if (from < today)
            {
                problems.Add(Words.Of("That day has passed: ask from today on."));
            }
            else if (to < from)
            {
                problems.Add(Words.Of("The last day can't be before the first."));
            }
            else if (others.FirstOrDefault(o => o.FirstDay <= to && from <= o.LastDay) is { } overlap)
            {
                problems.Add(Words.Of("You've already asked for {0}.", overlap.Days));
            }
        }
        if (input.Note?.Trim() is { Length: > TimeOffRequest.MaxNoteLength })
        {
            problems.Add(Words.Of("Keep the note to {0} characters.", TimeOffRequest.MaxNoteLength));
        }
        return problems;
    }
}

/// <summary>
/// Time off (Milestone 3.4, task 5). A staff member asks on a registered classroom tablet they
/// unlocked with their PIN, so the tablet's session says who and where, as for the time clock. The
/// centre's managers (<see cref="StaffAccess"/>) approve or decline each request once, on the
/// schedule. Rows go through the tenant-scoped context, so they stay in the organisation and land
/// in the audit log.
/// </summary>
public sealed class TimeOffService(
    IDbContextFactory<AlagaDbContext> dbFactory, CurrentUser currentUser, TabletService tablets, TimeProvider time)
{
    public const string Locked = "The tablet is locked. Unlock it with your PIN to ask for time off.";

    public const string RequestNotFound = "That request wasn't found.";

    public const string AlreadyDecided = "That request has already been decided.";

    /// <summary>The unlocked staff member's requests whose last day is today or later, or null when the tablet's session isn't valid.</summary>
    public async Task<TabletTimeOff?> MineAsync(CancellationToken cancellationToken = default)
    {
        if (await TabletStaffSession.OfAsync(currentUser, tablets, cancellationToken) is not { } session)
        {
            return null;
        }
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var today = await TodayAsync(db, session.CentreId, cancellationToken);
        var requests = (await RequestsAsync(db, r => r.StaffMemberId == session.StaffId && r.LastDay >= today, cancellationToken))
            .OrderBy(r => r.FirstDay).ToList();
        return new TabletTimeOff(AlagaClaims.DisplayNameOf(currentUser.User) ?? "", today, requests);
    }

    /// <summary>
    /// Asks for time off for the unlocked staff member. Nothing when recorded (or already recorded
    /// with this id); otherwise what is wrong.
    /// </summary>
    public async Task<IReadOnlyList<string>> RequestAsync(Guid requestId, TimeOffInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (await TabletStaffSession.OfAsync(currentUser, tablets, cancellationToken) is not { } session)
        {
            return [Words.Of(Locked)];
        }
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        if (await db.TimeOffRequests.AnyAsync(r => r.Id == requestId, cancellationToken))
        {
            return [];
        }
        var today = await TodayAsync(db, session.CentreId, cancellationToken);
        var others = await RequestsAsync(db, r => r.StaffMemberId == session.StaffId && r.State != TimeOffState.Declined, cancellationToken);
        var problems = TimeOffRules.Check(input, others, today);
        if (problems.Count > 0)
        {
            return problems;
        }
        db.TimeOffRequests.Add(new TimeOffRequest
        {
            Id = requestId,
            OrganisationId = session.OrganisationId,
            CentreId = session.CentreId,
            StaffMemberId = session.StaffId,
            FirstDay = input.FirstDay!.Value,
            LastDay = input.LastDay!.Value,
            Note = string.IsNullOrWhiteSpace(input.Note) ? null : input.Note.Trim(),
            RequestedAtUtc = time.GetUtcNow(),
            RequestedByName = Shorten(AlagaClaims.DisplayNameOf(currentUser.User)),
            TabletId = session.TabletId,
            State = TimeOffState.Requested,
        });
        await db.SaveChangesAsync(cancellationToken);
        return [];
    }

    /// <summary>Approves or declines a request, once. Null when done; otherwise why not.</summary>
    public async Task<string?> DecideAsync(Guid requestId, bool approve, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var request = await db.TimeOffRequests.SingleOrDefaultAsync(r => r.Id == requestId, cancellationToken);
        if (request is null || !StaffAccess.CanManage(currentUser.User, request.CentreId))
        {
            return Words.Of(RequestNotFound);
        }
        if (request.State != TimeOffState.Requested)
        {
            return Words.Of(AlreadyDecided);
        }
        request.State = approve ? TimeOffState.Approved : TimeOffState.Declined;
        request.DecidedAtUtc = time.GetUtcNow();
        request.DecidedByName = Shorten(AlagaClaims.DisplayNameOf(currentUser.User));
        await db.SaveChangesAsync(cancellationToken);
        return null;
    }

    /// <summary>Requests that match, with the staff member's name.</summary>
    internal static async Task<List<TimeOffRow>> RequestsAsync(
        AlagaDbContext db, System.Linq.Expressions.Expression<Func<TimeOffRequest, bool>> which, CancellationToken cancellationToken)
    {
        var requests = await db.TimeOffRequests.AsNoTracking().Where(which).ToListAsync(cancellationToken);
        var ids = requests.Select(r => r.StaffMemberId).Distinct().ToList();
        var names = await db.Staff.AsNoTracking().Where(s => ids.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.FullName, cancellationToken);
        return requests
            .Select(r => new TimeOffRow(r.Id, r.StaffMemberId, names.GetValueOrDefault(r.StaffMemberId) ?? r.RequestedByName,
                r.FirstDay, r.LastDay, r.Note, r.State, r.RequestedAtUtc, r.DecidedByName))
            .ToList();
    }

    private async Task<DateOnly> TodayAsync(AlagaDbContext db, Guid centreId, CancellationToken cancellationToken)
    {
        var zone = await db.Centres.Where(c => c.Id == centreId).Select(c => c.TimeZoneId).SingleAsync(cancellationToken);
        return DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time.GetUtcNow(), TimeZoneInfo.FindSystemTimeZoneById(zone)).DateTime);
    }

    private static string Shorten(string? name)
    {
        name = string.IsNullOrWhiteSpace(name) ? "A staff member" : name.Trim();
        return name.Length <= TimeOffRequest.MaxNameLength ? name : name[..TimeOffRequest.MaxNameLength];
    }
}

/// <summary>
/// Who is using an unlocked classroom tablet, for the time clock and time off (Milestone 3.4, tasks
/// 4 and 5): the tablet's session, checked as the room screen checks it.
/// </summary>
internal sealed record TabletStaffSession(Guid OrganisationId, Guid CentreId, Guid StaffId, Guid TabletId)
{
    public static async Task<TabletStaffSession?> OfAsync(CurrentUser currentUser, TabletService tablets, CancellationToken cancellationToken)
    {
        var user = currentUser.User;
        if (TabletClaims.CentreIdOf(user) is not { } centreId || TabletClaims.StaffMemberIdOf(user) is not { } staffId
            || TabletClaims.TabletIdOf(user) is not { } tabletId || AlagaClaims.OrganisationIdOf(user) is not { } organisationId
            || !await tablets.IsSessionValidAsync(user, cancellationToken))
        {
            return null;
        }
        return new TabletStaffSession(organisationId, centreId, staffId, tabletId);
    }
}
