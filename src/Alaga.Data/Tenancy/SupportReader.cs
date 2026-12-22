using Alaga.Data.Auditing;
using Alaga.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Data.Tenancy;

/// <summary>One customer centre, as the support console lists it: names only, no records.</summary>
public sealed record SupportCentre(Guid OrganisationId, string OrganisationName, Guid CentreId, string CentreName);

/// <summary>One support session, as the support console lists it, with the centre's time zone.</summary>
public sealed record SupportSessionSummary(
    Guid Id,
    string OrganisationName,
    string CentreName,
    string TimeZoneId,
    Guid SupportUserId,
    string SupportName,
    string Reason,
    DateTimeOffset OpenedAtUtc,
    DateTimeOffset EndsAtUtc,
    DateTimeOffset? EndedAtUtc,
    string? EndedByName);

/// <summary>
/// What Alaga's support console reads across customers (Milestone 4.5, task 1): who is support
/// staff, the customers' centres by name, and the support sessions. Like
/// <see cref="MembershipReader"/>, it opens its own short-lived context with
/// <see cref="TenantScope.System"/>, and only these queries run in it: none reads a centre's
/// records. A support person sees those only through an open session, which scopes them to that
/// one organisation like any of its own staff.
/// </summary>
public sealed class SupportReader(DbContextOptions<AlagaDbContext> options)
{
    private AlagaDbContext Open() => new(options, new FixedTenantContext(TenantScope.System), FixedAuditActor.System);

    /// <summary>Whether <paramref name="userId"/> is on Alaga's support staff.</summary>
    public async Task<bool> IsStaffAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        await using var db = Open();
        return await db.SupportStaff.AnyAsync(s => s.UserId == userId, cancellationToken);
    }

    /// <summary>Every customer centre, by organisation then centre name.</summary>
    public async Task<IReadOnlyList<SupportCentre>> CentresAsync(CancellationToken cancellationToken = default)
    {
        await using var db = Open();
        var centres = await db.Centres
            .AsNoTracking()
            .Select(c => new SupportCentre(c.OrganisationId, c.Organisation.Name, c.Id, c.Name))
            .ToListAsync(cancellationToken);
        return centres
            .OrderBy(c => c.OrganisationName, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(c => c.CentreName, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    /// <summary>One customer centre, or null when there is none with that id.</summary>
    public async Task<SupportCentre?> CentreAsync(Guid centreId, CancellationToken cancellationToken = default)
    {
        await using var db = Open();
        return await db.Centres
            .AsNoTracking()
            .Where(c => c.Id == centreId)
            .Select(c => new SupportCentre(c.OrganisationId, c.Organisation.Name, c.Id, c.Name))
            .SingleOrDefaultAsync(cancellationToken);
    }

    /// <summary>The latest support sessions at every customer, newest first.</summary>
    public async Task<IReadOnlyList<SupportSessionSummary>> SessionsAsync(int count, CancellationToken cancellationToken = default)
    {
        await using var db = Open();
        return await db.SupportSessions
            .AsNoTracking()
            .OrderByDescending(s => s.OpenedAtUtc)
            .Take(count)
            .Select(s => new SupportSessionSummary(
                s.Id, s.Centre.Organisation.Name, s.Centre.Name, s.Centre.TimeZoneId, s.SupportUserId, s.SupportName, s.Reason,
                s.OpenedAtUtc, s.EndsAtUtc, s.EndedAtUtc, s.EndedByName))
            .ToListAsync(cancellationToken);
    }

    /// <summary>
    /// Whether <paramref name="sessionId"/> is <paramref name="userId"/>'s own session and still
    /// open at <paramref name="nowUtc"/>: checked on each request made in it.
    /// </summary>
    public async Task<bool> IsOpenAsync(Guid sessionId, Guid userId, DateTimeOffset nowUtc, CancellationToken cancellationToken = default)
    {
        await using var db = Open();
        return await db.SupportSessions.AnyAsync(
            s => s.Id == sessionId && s.SupportUserId == userId && s.EndedAtUtc == null && s.EndsAtUtc > nowUtc,
            cancellationToken);
    }

    /// <summary><paramref name="userId"/>'s sessions not yet ended, newest first, with their organisation.</summary>
    public async Task<IReadOnlyList<(Guid Id, Guid OrganisationId)>> OpenSessionsAsync(Guid userId, DateTimeOffset nowUtc, CancellationToken cancellationToken = default)
    {
        await using var db = Open();
        var sessions = await db.SupportSessions
            .Where(s => s.SupportUserId == userId && s.EndedAtUtc == null && s.EndsAtUtc > nowUtc)
            .OrderByDescending(s => s.OpenedAtUtc)
            .Select(s => new { s.Id, s.OrganisationId })
            .ToListAsync(cancellationToken);
        return sessions.Select(s => (s.Id, s.OrganisationId)).ToList();
    }
}
