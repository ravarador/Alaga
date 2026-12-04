using System.Security.Claims;
using Alaga.Data;
using Alaga.Data.Auditing;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Web.Identity;
using Alaga.Web.Staff;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Web.Tablets;

/// <summary>A change to tablets or PINs that is refused, with a message for the person making it.</summary>
public sealed class TabletRefusedException(string message) : Exception(message);

public sealed record TabletRow(Guid Id, string Name, DateTimeOffset RegisteredAtUtc, DateTimeOffset? RevokedAtUtc);

public sealed record LockoutRow(Guid TabletId, string TabletName, Guid StaffMemberId, string StaffName, DateTimeOffset LockedUntilUtc);

public sealed record CentreTablets(Guid CentreId, string CentreName, IReadOnlyList<TabletRow> Tablets, IReadOnlyList<LockoutRow> Lockouts);

/// <summary>A registered tablet, as its device credential proves it.</summary>
public sealed record TabletIdentity(Guid OrganisationId, Guid CentreId, string CentreName, Guid TabletId, string TabletName);

/// <summary>A staff member who can unlock a tablet: current at its centre, with a PIN.</summary>
public sealed record TabletStaff(Guid Id, string FullName);

public sealed record UnlockResult(bool Succeeded, string? Message, ClaimsPrincipal? Principal);

/// <summary>
/// Classroom tablets and staff PINs (Milestone 1.2, task 4; docs/design/phase-1-spike.md, section 5).
/// Owners, regional managers and directors register and revoke tablets, set PINs and clear lockouts
/// for the centres they manage (<see cref="StaffAccess"/>). The tablet side works with no account:
/// it opens a context scoped to the organisation named in its credential, and finds nothing
/// unless the credential's secret matches, so a forged credential sees no data.
/// Every change, every unlock and every wrong PIN is a row in the tenant-scoped context, so it
/// lands in the audit log.
/// </summary>
public sealed class TabletService(
    IDbContextFactory<AlagaDbContext> dbFactory,
    Microsoft.EntityFrameworkCore.DbContextOptions<AlagaDbContext> options,
    CurrentUser currentUser,
    IPasswordHasher<StaffMember> pinHasher,
    TimeProvider time)
{
    /// <summary>Wrong PINs older than this are forgotten when working out a lockout.</summary>
    private static readonly TimeSpan TriesRemembered = TimeSpan.FromDays(1);

    // ---- The office side: the signed-in director ----

    /// <summary>The tablets and current lockouts of every centre the signed-in person manages.</summary>
    public async Task<IReadOnlyList<CentreTablets>> LoadAsync(CancellationToken cancellationToken = default)
    {
        var user = currentUser.User;
        var now = time.GetUtcNow();
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var centres = (await db.Centres.AsNoTracking().OrderBy(c => c.Name).ToListAsync(cancellationToken))
            .Where(c => StaffAccess.CanManage(user, c.Id))
            .ToList();
        var ids = centres.Select(c => c.Id).ToList();
        var tablets = await db.ClassroomTablets.AsNoTracking().Where(t => ids.Contains(t.CentreId)).ToListAsync(cancellationToken);
        var since = now - TriesRemembered;
        var tries = await db.TabletUnlocks.AsNoTracking()
            .Where(u => ids.Contains(u.CentreId) && u.OccurredAtUtc >= since)
            .ToListAsync(cancellationToken);
        var staffIds = tries.Select(t => t.StaffMemberId).Distinct().ToList();
        var names = await db.Staff.AsNoTracking().Where(s => staffIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.FullName, cancellationToken);

        return centres.Select(c =>
        {
            var here = tablets.Where(t => t.CentreId == c.Id).ToList();
            var lockouts = tries
                .Where(t => t.CentreId == c.Id)
                .GroupBy(t => (t.TabletId, t.StaffMemberId))
                .Select(g => (g.Key, Until: TabletRules.LockedUntil(g.Select(t => (t.Outcome, t.OccurredAtUtc)), now)))
                .Where(x => x.Until is not null)
                .Select(x => new LockoutRow(
                    x.Key.TabletId, here.Single(t => t.Id == x.Key.TabletId).Name,
                    x.Key.StaffMemberId, names.GetValueOrDefault(x.Key.StaffMemberId, "A staff member"), x.Until!.Value))
                .OrderBy(l => l.StaffName, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
            return new CentreTablets(
                c.Id, c.Name,
                here.OrderBy(t => t.RevokedAtUtc is not null).ThenBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase)
                    .Select(t => new TabletRow(t.Id, t.Name, t.RegisteredAtUtc, t.RevokedAtUtc)).ToList(),
                lockouts);
        }).ToList();
    }

    /// <summary>Registers this device as a classroom tablet for one centre, and returns the credential it keeps.</summary>
    public async Task<TabletAuthentication.DeviceCredential> RegisterAsync(Guid centreId, string? name, CancellationToken cancellationToken = default)
    {
        Require(centreId);
        var trimmed = name?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            throw new TabletRefusedException("Give the tablet a name staff will recognise, like \"Busy Bees tablet\".");
        }
        if (trimmed.Length > ClassroomTablet.MaxNameLength)
        {
            throw new TabletRefusedException($"Keep the name under {ClassroomTablet.MaxNameLength} characters.");
        }

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var centre = await db.Centres.AsNoTracking().SingleOrDefaultAsync(c => c.Id == centreId, cancellationToken)
            ?? throw new TabletRefusedException("Centre not found.");
        var tabletId = Guid.NewGuid();
        var credential = TabletAuthentication.DeviceCredential.New(centre.OrganisationId, tabletId);
        db.ClassroomTablets.Add(new ClassroomTablet
        {
            Id = tabletId,
            OrganisationId = centre.OrganisationId,
            CentreId = centre.Id,
            Name = trimmed,
            SecretHash = credential.SecretHash,
            RegisteredAtUtc = time.GetUtcNow(),
            RegisteredByUserId = AlagaClaims.UserIdOf(currentUser.User),
        });
        await db.SaveChangesAsync(cancellationToken);
        return credential;
    }

    /// <summary>Revokes a tablet: its credential, and any session on it, stop at the next request.</summary>
    public async Task RevokeAsync(Guid tabletId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var tablet = await db.ClassroomTablets.SingleOrDefaultAsync(t => t.Id == tabletId, cancellationToken)
            ?? throw new TabletRefusedException("Tablet not found.");
        Require(tablet.CentreId);
        if (tablet.IsRevoked)
        {
            return;
        }
        tablet.RevokedAtUtc = time.GetUtcNow();
        tablet.RevokedByUserId = AlagaClaims.UserIdOf(currentUser.User);
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>Clears one person's lockout on one tablet, so they can try their PIN again now.</summary>
    public async Task ClearLockoutAsync(Guid tabletId, Guid staffMemberId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var tablet = await db.ClassroomTablets.AsNoTracking().SingleOrDefaultAsync(t => t.Id == tabletId, cancellationToken)
            ?? throw new TabletRefusedException("Tablet not found.");
        Require(tablet.CentreId);
        if (!await db.Staff.AnyAsync(s => s.Id == staffMemberId && s.CentreId == tablet.CentreId, cancellationToken))
        {
            throw new TabletRefusedException("Staff member not found.");
        }
        db.TabletUnlocks.Add(new TabletUnlock
        {
            Id = Guid.NewGuid(),
            OrganisationId = tablet.OrganisationId,
            CentreId = tablet.CentreId,
            TabletId = tablet.Id,
            StaffMemberId = staffMemberId,
            Outcome = TabletUnlockOutcome.Cleared,
            OccurredAtUtc = time.GetUtcNow(),
            ClearedByUserId = AlagaClaims.UserIdOf(currentUser.User),
        });
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>Sets a staff member's tablet PIN, or removes it when <paramref name="pin"/> is null.</summary>
    public async Task SetPinAsync(Guid staffMemberId, string? pin, CancellationToken cancellationToken = default)
    {
        if (pin is not null && TabletRules.CheckPin(pin) is { } problem)
        {
            throw new TabletRefusedException(problem);
        }
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var member = await db.Staff.SingleOrDefaultAsync(s => s.Id == staffMemberId, cancellationToken)
            ?? throw new TabletRefusedException("Staff member not found.");
        Require(member.CentreId);
        member.PinHash = pin is null ? null : pinHasher.HashPassword(member, pin);
        await db.SaveChangesAsync(cancellationToken);
    }

    private void Require(Guid centreId)
    {
        if (!StaffAccess.CanManage(currentUser.User, centreId))
        {
            throw new TabletRefusedException("You can't manage tablets at this centre.");
        }
    }

    // ---- The tablet side: no account, only the device credential ----

    /// <summary>The tablet a device credential proves, or null when it is unknown, forged or revoked.</summary>
    public async Task<TabletIdentity?> IdentifyAsync(TabletAuthentication.DeviceCredential? credential, CancellationToken cancellationToken = default)
    {
        if (credential is null)
        {
            return null;
        }
        await using var db = TabletContext(credential.OrganisationId, FixedAuditActor.System);
        var tablet = await db.ClassroomTablets.AsNoTracking().Include(t => t.Centre)
            .SingleOrDefaultAsync(t => t.Id == credential.TabletId, cancellationToken);
        return tablet is not null && !tablet.IsRevoked && credential.Matches(tablet.SecretHash)
            ? new TabletIdentity(tablet.OrganisationId, tablet.CentreId, tablet.Centre.Name, tablet.Id, tablet.Name)
            : null;
    }

    /// <summary>The staff who can unlock this tablet: current at its centre, with a PIN set.</summary>
    public async Task<IReadOnlyList<TabletStaff>> StaffForAsync(TabletIdentity tablet, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tablet);
        await using var db = TabletContext(tablet.OrganisationId, FixedAuditActor.System);
        var today = await TodayAtAsync(db, tablet.CentreId, cancellationToken);
        return (await db.Staff.AsNoTracking()
                .Where(s => s.CentreId == tablet.CentreId && s.PinHash != null && (s.EndDate == null || s.EndDate >= today))
                .Select(s => new TabletStaff(s.Id, s.FullName))
                .ToListAsync(cancellationToken))
            .OrderBy(s => s.FullName, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// Tries a staff member's PIN on this tablet. Right: the tablet session's principal. Wrong: a
    /// message, and after five in a row, a 15-minute lockout on this tablet. Each try is recorded.
    /// </summary>
    public async Task<UnlockResult> UnlockAsync(TabletIdentity tablet, Guid staffMemberId, string? pin, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tablet);
        var now = time.GetUtcNow();
        StaffMember? member;
        await using (var read = TabletContext(tablet.OrganisationId, FixedAuditActor.System))
        {
            var today = await TodayAtAsync(read, tablet.CentreId, cancellationToken);
            member = await read.Staff.AsNoTracking().SingleOrDefaultAsync(
                s => s.Id == staffMemberId && s.CentreId == tablet.CentreId && s.PinHash != null && (s.EndDate == null || s.EndDate >= today),
                cancellationToken);
        }
        if (member is null)
        {
            return new UnlockResult(false, "Choose your name from the list.", null);
        }

        await using var db = TabletContext(tablet.OrganisationId, new FixedAuditActor(null, $"{member.FullName} on tablet {tablet.TabletName}"));
        var since = now - TriesRemembered;
        var tries = await db.TabletUnlocks.AsNoTracking()
            .Where(u => u.TabletId == tablet.TabletId && u.StaffMemberId == member.Id && u.OccurredAtUtc >= since)
            .Select(u => new { u.Outcome, u.OccurredAtUtc })
            .ToListAsync(cancellationToken);
        var lockedUntil = TabletRules.LockedUntil(tries.Select(t => (t.Outcome, t.OccurredAtUtc)), now);

        TabletUnlockOutcome outcome;
        if (lockedUntil is not null)
        {
            outcome = TabletUnlockOutcome.WhileLockedOut;
        }
        else
        {
            var verified = pin is not null && TabletRules.CheckPin(pin) is null
                ? pinHasher.VerifyHashedPassword(member, member.PinHash!, pin)
                : PasswordVerificationResult.Failed;
            outcome = verified == PasswordVerificationResult.Failed ? TabletUnlockOutcome.WrongPin : TabletUnlockOutcome.Unlocked;
            if (verified == PasswordVerificationResult.SuccessRehashNeeded)
            {
                // The hasher's settings changed since the PIN was set: store it again with the new ones.
                var stored = await db.Staff.SingleAsync(s => s.Id == member.Id, cancellationToken);
                stored.PinHash = pinHasher.HashPassword(stored, pin!);
            }
        }

        db.TabletUnlocks.Add(new TabletUnlock
        {
            Id = Guid.NewGuid(),
            OrganisationId = tablet.OrganisationId,
            CentreId = tablet.CentreId,
            TabletId = tablet.TabletId,
            StaffMemberId = member.Id,
            Outcome = outcome,
            OccurredAtUtc = now,
        });
        await db.SaveChangesAsync(cancellationToken);

        return outcome switch
        {
            TabletUnlockOutcome.Unlocked => new UnlockResult(true, null, TabletClaims.Principal(
                tablet.OrganisationId, tablet.CentreId, tablet.TabletId, tablet.TabletName, member.Id, member.FullName)),
            TabletUnlockOutcome.WhileLockedOut => new UnlockResult(false, TabletRules.LockedOutMessage, null),
            _ when TabletRules.LockedUntil(tries.Select(t => (t.Outcome, t.OccurredAtUtc)).Append((TabletUnlockOutcome.WrongPin, now)), now) is not null
                => new UnlockResult(false, TabletRules.LockedOutMessage, null),
            _ => new UnlockResult(false, "That PIN isn't right. Try again.", null),
        };
    }

    /// <summary>
    /// Whether a tablet session still holds: the tablet isn't revoked, and the staff member is
    /// still current at its centre with a PIN. Checked on every request and when an open page
    /// revalidates.
    /// </summary>
    public async Task<bool> IsSessionValidAsync(ClaimsPrincipal principal, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(principal);
        if (AlagaClaims.OrganisationIdOf(principal) is not { } organisationId
            || TabletClaims.TabletIdOf(principal) is not { } tabletId
            || TabletClaims.StaffMemberIdOf(principal) is not { } staffMemberId)
        {
            return false;
        }
        await using var db = TabletContext(organisationId, FixedAuditActor.System);
        var tablet = await db.ClassroomTablets.AsNoTracking().SingleOrDefaultAsync(t => t.Id == tabletId, cancellationToken);
        if (tablet is null || tablet.IsRevoked)
        {
            return false;
        }
        var today = await TodayAtAsync(db, tablet.CentreId, cancellationToken);
        return await db.Staff.AnyAsync(
            s => s.Id == staffMemberId && s.CentreId == tablet.CentreId && s.PinHash != null && (s.EndDate == null || s.EndDate >= today),
            cancellationToken);
    }

    /// <summary>A context scoped to one organisation, for the tablet side, which has no signed-in account.</summary>
    private AlagaDbContext TabletContext(Guid organisationId, IAuditActor actor) =>
        new(options, new FixedTenantContext(TenantScope.ForOrganisation(organisationId)), actor, time);

    private async Task<DateOnly> TodayAtAsync(AlagaDbContext db, Guid centreId, CancellationToken cancellationToken)
    {
        var zoneId = await db.Centres.Where(c => c.Id == centreId).Select(c => c.TimeZoneId).SingleAsync(cancellationToken);
        return DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time.GetUtcNow(), TimeZoneInfo.FindSystemTimeZoneById(zoneId)).DateTime);
    }
}
