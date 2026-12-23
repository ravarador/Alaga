using System.Security.Claims;
using Alaga.Data;
using Alaga.Data.Auditing;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Ratios;
using Alaga.Web.Identity;
using Alaga.Web.Staff;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Alaga.Ratios.Localization;

namespace Alaga.Web.Tablets;

/// <summary>A change to tablets or PINs that is refused, with a message for the person making it.</summary>
public sealed class TabletRefusedException(string message) : Exception(message);

public sealed record TabletRow(Guid Id, string Name, DateTimeOffset RegisteredAtUtc, DateTimeOffset? RevokedAtUtc);

public sealed record LockoutRow(Guid TabletId, string TabletName, Guid StaffMemberId, string StaffName, DateTimeOffset LockedUntilUtc);

/// <param name="ParentsCheckIn">Whether parents may check their children in and out themselves here (gaps in the plan, task 3).</param>
public sealed record CentreTablets(
    Guid CentreId, string CentreName, string TimeZoneId, IReadOnlyList<TabletRow> Tablets, IReadOnlyList<LockoutRow> Lockouts, bool ParentsCheckIn = false);

/// <summary>A registered tablet, as its device credential proves it.</summary>
/// <param name="DoorKey">What the codes it shows parents are made of (<see cref="DoorCodes"/>), when its centre uses them; null when it doesn't.</param>
public sealed record TabletIdentity(Guid OrganisationId, Guid CentreId, string CentreName, Guid TabletId, string TabletName, byte[]? DoorKey = null)
{
    /// <summary>Whether parents may check their children in and out themselves, with a code on this tablet (gaps in the plan, task 3).</summary>
    public bool ParentsCheckIn => DoorKey is not null;
}

/// <summary>A staff member who can unlock a tablet: current at its centre, with a PIN.</summary>
public sealed record TabletStaff(Guid Id, string FullName);

public sealed record UnlockResult(bool Succeeded, string? Message, ClaimsPrincipal? Principal);

/// <summary>
/// A staff member's PIN as the app keeps it to unlock with no connection (Milestone 1.7, task 5):
/// the salted, slow hash the server stores, and their tries on this tablet that still count.
/// </summary>
public sealed record OfflinePin(Guid Id, string FullName, string PinHash, IReadOnlyList<PinTry> Tries);

/// <summary>A try the app made with no connection, as it sends it later. The app makes <paramref name="Id"/>.</summary>
public sealed record OfflineTry(Guid Id, Guid StaffMemberId, TabletUnlockOutcome Outcome, DateTimeOffset OccurredAtUtc);

/// <summary>What became of the offline tries a tablet sent: each is recorded, was already, or is refused.</summary>
public sealed record OfflineTriesResult(int Recorded, int AlreadyRecorded, IReadOnlyList<Guid> Refused);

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
                .Select(g => (g.Key, Until: TabletRules.LockedUntil(g.Select(t => new PinTry(t.Outcome, t.OccurredAtUtc, t.Offline)), now)))
                .Where(x => x.Until is not null)
                .Select(x => new LockoutRow(
                    x.Key.TabletId, here.Single(t => t.Id == x.Key.TabletId).Name,
                    x.Key.StaffMemberId, names.GetValueOrDefault(x.Key.StaffMemberId, "A staff member"), x.Until!.Value))
                .OrderBy(l => l.StaffName, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
            return new CentreTablets(
                c.Id, c.Name, c.TimeZoneId,
                here.OrderBy(t => t.RevokedAtUtc is not null).ThenBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase)
                    .Select(t => new TabletRow(t.Id, t.Name, t.RegisteredAtUtc, t.RevokedAtUtc)).ToList(),
                lockouts, c.ParentsCheckIn);
        }).ToList();
    }

    /// <summary>
    /// Lets a centre's parents check their children in and out themselves, with a code on its tablets
    /// (gaps in the plan, task 3), or leaves it to staff again.
    /// </summary>
    public async Task SetParentsCheckInAsync(Guid centreId, bool isOn, CancellationToken cancellationToken = default)
    {
        Require(centreId);
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var centre = await db.Centres.SingleOrDefaultAsync(c => c.Id == centreId, cancellationToken)
            ?? throw new TabletRefusedException(Words.Of("Centre not found."));
        centre.ParentsCheckIn = isOn;
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>Registers this device as a classroom tablet for one centre, and returns the credential it keeps.</summary>
    public async Task<TabletAuthentication.DeviceCredential> RegisterAsync(Guid centreId, string? name, CancellationToken cancellationToken = default)
    {
        Require(centreId);
        var trimmed = name?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            throw new TabletRefusedException(Words.Of("Give the tablet a name staff will recognise, like \"Busy Bees tablet\"."));
        }
        if (trimmed.Length > ClassroomTablet.MaxNameLength)
        {
            throw new TabletRefusedException(Words.Of("Keep the name under {0} characters.", ClassroomTablet.MaxNameLength));
        }

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var centre = await db.Centres.AsNoTracking().SingleOrDefaultAsync(c => c.Id == centreId, cancellationToken)
            ?? throw new TabletRefusedException(Words.Of("Centre not found."));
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
            ?? throw new TabletRefusedException(Words.Of("Tablet not found."));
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
            ?? throw new TabletRefusedException(Words.Of("Tablet not found."));
        Require(tablet.CentreId);
        if (!await db.Staff.AnyAsync(s => s.Id == staffMemberId && s.CentreId == tablet.CentreId, cancellationToken))
        {
            throw new TabletRefusedException(Words.Of("Staff member not found."));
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
            ?? throw new TabletRefusedException(Words.Of("Staff member not found."));
        Require(member.CentreId);
        member.PinHash = pin is null ? null : pinHasher.HashPassword(member, pin);
        await db.SaveChangesAsync(cancellationToken);
    }

    private void Require(Guid centreId)
    {
        if (!StaffAccess.CanManage(currentUser.User, centreId))
        {
            throw new TabletRefusedException(Words.Of("You can't manage tablets at this centre."));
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
            ? new TabletIdentity(
                tablet.OrganisationId, tablet.CentreId, tablet.Centre.Name, tablet.Id, tablet.Name, tablet.Centre.ParentsCheckIn ? tablet.SecretHash : null)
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
            return new UnlockResult(false, Words.Of("Choose your name from the list."), null);
        }

        await using var db = TabletContext(tablet.OrganisationId, new FixedAuditActor(null, $"{member.FullName} on tablet {tablet.TabletName}"));
        var since = now - TriesRemembered;
        var tries = await db.TabletUnlocks.AsNoTracking()
            .Where(u => u.TabletId == tablet.TabletId && u.StaffMemberId == member.Id && u.OccurredAtUtc >= since)
            .Select(u => new PinTry(u.Outcome, u.OccurredAtUtc, u.Offline))
            .ToListAsync(cancellationToken);
        var lockedUntil = TabletRules.LockedUntil(tries, now);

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
            _ when TabletRules.LockedUntil(tries.Append(new PinTry(TabletUnlockOutcome.WrongPin, now)), now) is not null
                => new UnlockResult(false, TabletRules.LockedOutMessage, null),
            _ => new UnlockResult(false, Words.Of("That PIN isn't right. Try again."), null),
        };
    }

    /// <summary>
    /// The PINs this tablet keeps to unlock with no connection (Milestone 1.7, task 5;
    /// docs/design/phase-1-spike.md, section 5, point 3): everyone who can unlock it now, with
    /// their tries on it that still count toward a lockout. Only for an unlocked session; the app
    /// fetches them again at each refresh, so a PIN changed or removed reaches it then.
    /// </summary>
    public async Task<IReadOnlyList<OfflinePin>> OfflinePinsAsync(TabletIdentity tablet, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tablet);
        await using var db = TabletContext(tablet.OrganisationId, FixedAuditActor.System);
        var today = await TodayAtAsync(db, tablet.CentreId, cancellationToken);
        var staff = await db.Staff.AsNoTracking()
            .Where(s => s.CentreId == tablet.CentreId && s.PinHash != null && (s.EndDate == null || s.EndDate >= today))
            .Select(s => new { s.Id, s.FullName, s.PinHash })
            .ToListAsync(cancellationToken);
        var since = time.GetUtcNow() - TriesRemembered;
        var tries = (await db.TabletUnlocks.AsNoTracking()
                .Where(u => u.TabletId == tablet.TabletId && u.OccurredAtUtc >= since)
                .Select(u => new { u.StaffMemberId, Try = new PinTry(u.Outcome, u.OccurredAtUtc, u.Offline) })
                .ToListAsync(cancellationToken))
            .ToLookup(u => u.StaffMemberId, u => u.Try);
        return staff
            .Select(s => new OfflinePin(s.Id, s.FullName, s.PinHash!, tries[s.Id].OrderBy(t => t.AtUtc).ToList()))
            .OrderBy(s => s.FullName, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    /// <summary>Most offline tries one call takes.</summary>
    public const int MaxOfflineTries = 200;

    /// <summary>How far a tablet's clock may be from the server's.</summary>
    public static readonly TimeSpan ClockAllowance = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Records the tries the app made with no connection (Milestone 1.7, task 5), each as its own
    /// row with the tablet's time and marked offline, so they land in the audit log and count toward
    /// this tablet's lockouts. Sending them again is safe. A try is refused when it can't have
    /// happened on this tablet: a staff member of another centre, a director's clear, a time before
    /// the tablet was registered or ahead of now. An offline unlock doesn't end a run of wrong PINs
    /// on the server (<see cref="PinRules.LockedUntil"/>).
    /// </summary>
    public async Task<OfflineTriesResult> RecordOfflineTriesAsync(TabletIdentity tablet, IReadOnlyList<OfflineTry> tries, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tablet);
        ArgumentNullException.ThrowIfNull(tries);
        if (tries.Count > MaxOfflineTries)
        {
            throw new TabletRefusedException(Words.Of("Send at most {0} tries at a time.", MaxOfflineTries));
        }
        var now = time.GetUtcNow();
        Dictionary<Guid, string> names;
        HashSet<Guid> known;
        DateTimeOffset registeredAt;
        await using (var read = TabletContext(tablet.OrganisationId, FixedAuditActor.System))
        {
            var staffIds = tries.Select(t => t.StaffMemberId).Distinct().ToList();
            names = await read.Staff.AsNoTracking()
                .Where(s => s.CentreId == tablet.CentreId && staffIds.Contains(s.Id))
                .ToDictionaryAsync(s => s.Id, s => s.FullName, cancellationToken);
            var ids = tries.Select(t => t.Id).ToList();
            known = (await read.TabletUnlocks.AsNoTracking().Where(u => ids.Contains(u.Id)).Select(u => u.Id).ToListAsync(cancellationToken)).ToHashSet();
            registeredAt = await read.ClassroomTablets.Where(t => t.Id == tablet.TabletId).Select(t => t.RegisteredAtUtc).SingleAsync(cancellationToken);
        }

        var refused = new List<Guid>();
        var already = 0;
        var toRecord = new List<OfflineTry>();
        foreach (var item in tries.DistinctBy(t => t.Id))
        {
            if (known.Contains(item.Id))
            {
                already++;
            }
            else if (item.Id == Guid.Empty || !names.ContainsKey(item.StaffMemberId)
                || item.Outcome is not (TabletUnlockOutcome.Unlocked or TabletUnlockOutcome.WrongPin or TabletUnlockOutcome.WhileLockedOut)
                || item.OccurredAtUtc < registeredAt - ClockAllowance || item.OccurredAtUtc > now + ClockAllowance)
            {
                refused.Add(item.Id);
            }
            else
            {
                toRecord.Add(item);
            }
        }

        // One context for each person, so the audit log says who tried, as for a try online.
        foreach (var person in toRecord.GroupBy(t => t.StaffMemberId))
        {
            await using var db = TabletContext(tablet.OrganisationId, new FixedAuditActor(null, $"{names[person.Key]} on tablet {tablet.TabletName}"));
            foreach (var item in person.OrderBy(t => t.OccurredAtUtc))
            {
                db.TabletUnlocks.Add(new TabletUnlock
                {
                    Id = item.Id,
                    OrganisationId = tablet.OrganisationId,
                    CentreId = tablet.CentreId,
                    TabletId = tablet.TabletId,
                    StaffMemberId = item.StaffMemberId,
                    Outcome = item.Outcome,
                    OccurredAtUtc = item.OccurredAtUtc,
                    Offline = true,
                });
            }
            await db.SaveChangesAsync(cancellationToken);
        }
        return new OfflineTriesResult(toRecord.Count, already, refused);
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
    /// <summary>
    /// Keeps the app tablet's push ID (Milestone 1.7, task 6), its Firebase installation ID, so the
    /// centre's messages reach it as notifications. Null or empty stops them. Sending the same ID
    /// again changes nothing. The change is in the audit log as the tablet's.
    /// </summary>
    public async Task SetPushIdAsync(TabletIdentity tablet, string? pushId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tablet);
        var id = string.IsNullOrWhiteSpace(pushId) ? null : pushId.Trim();
        if (id is not null && (id.Length > ClassroomTablet.MaxPushIdLength || !id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or ':' or '.')))
        {
            throw new TabletRefusedException(Words.Of("That push ID isn't one Firebase gives."));
        }
        await using var db = TabletContext(tablet.OrganisationId, new FixedAuditActor(null, tablet.TabletName));
        var row = await db.ClassroomTablets.SingleAsync(t => t.Id == tablet.TabletId, cancellationToken);
        if (row.PushId == id)
        {
            return;
        }
        row.PushId = id;
        row.PushIdUpdatedAtUtc = time.GetUtcNow();
        await db.SaveChangesAsync(cancellationToken);
        if (id is not null)
        {
            await DropPushIdElsewhereAsync(tablet, id, cancellationToken);
        }
    }

    /// <summary>
    /// A push ID belongs to one install of the app. When the install is registered again (in this
    /// organisation or another), the tablet it was registered as before stops getting its pushes.
    /// </summary>
    private async Task DropPushIdElsewhereAsync(TabletIdentity tablet, string pushId, CancellationToken cancellationToken)
    {
        List<(Guid OrganisationId, Guid TabletId)> others;
        await using (var system = new AlagaDbContext(options, new FixedTenantContext(TenantScope.System), FixedAuditActor.System, time))
        {
            others = (await system.ClassroomTablets.AsNoTracking()
                .Where(t => t.PushId == pushId && t.Id != tablet.TabletId)
                .Select(t => new { t.OrganisationId, t.Id })
                .ToListAsync(cancellationToken))
                .Select(t => (t.OrganisationId, t.Id)).ToList();
        }
        foreach (var organisation in others.GroupBy(o => o.OrganisationId))
        {
            var ids = organisation.Select(o => o.TabletId).ToList();
            // Named as the push service, not this tablet: the other tablet may be another organisation's.
            await using var db = TabletContext(organisation.Key, new FixedAuditActor(null, Push.TabletPushing.ActorName));
            foreach (var other in await db.ClassroomTablets.Where(t => ids.Contains(t.Id) && t.PushId == pushId).ToListAsync(cancellationToken))
            {
                other.PushId = null;
                other.PushIdUpdatedAtUtc = time.GetUtcNow();
            }
            await db.SaveChangesAsync(cancellationToken);
        }
    }

    private AlagaDbContext TabletContext(Guid organisationId, IAuditActor actor) =>
        new(options, new FixedTenantContext(TenantScope.ForOrganisation(organisationId)), actor, time);

    private async Task<DateOnly> TodayAtAsync(AlagaDbContext db, Guid centreId, CancellationToken cancellationToken)
    {
        var zoneId = await db.Centres.Where(c => c.Id == centreId).Select(c => c.TimeZoneId).SingleAsync(cancellationToken);
        return CentreTime.DayAt(time.GetUtcNow(), zoneId);
    }
}
