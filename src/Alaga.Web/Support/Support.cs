using System.Security.Claims;
using Alaga.Data;
using Alaga.Data.Auditing;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Ratios.Localization;
using Alaga.Shared;
using Alaga.Web.Email;
using Alaga.Web.Identity;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Web.Support;

/// <summary>
/// The rules of a support session (Milestone 4.5, task 1, "Open a support session into a
/// customer's centre; they're told it was opened and why, and it's in the audit log").
/// </summary>
public static class SupportRules
{
    /// <summary>
    /// How long a session lasts before it ends by itself. Claude's choice, for Ravni to confirm:
    /// long enough for one support call, short enough that no access is left open.
    /// </summary>
    public static readonly TimeSpan SessionLength = TimeSpan.FromHours(1);

    /// <summary><see cref="SessionLength"/> in words, for the console and the emails.</summary>
    public const string SessionLengthText = "1 hour";

    /// <summary>A reason short enough to say nothing ("help", "test") is refused.</summary>
    public const int MinReasonLength = 10;

    public const string NotStaff = "Only Alaga's support staff can open a support session.";

    public const string ChooseCentre = "Choose the centre to open a session into.";

    public const string CentreNotFound = "That centre wasn't found.";

    public const string ReasonTooShort = "Write why you're opening the session, so the centre knows: at least {0} characters.";

    public const string ReasonTooLong = "The reason can be at most {0} characters.";

    /// <summary>What the audit log names a support person by: their name, then "(Alaga support)".</summary>
    public const string ActorSuffix = " (Alaga support)";

    /// <summary>The problem with a reason, in the reader's language, or null when it will do.</summary>
    public static string? CheckReason(string? reason)
    {
        var text = reason?.Trim() ?? "";
        if (text.Length < MinReasonLength)
        {
            return Words.Of(ReasonTooShort, MinReasonLength);
        }
        return text.Length > SupportSession.MaxReasonLength ? Words.Of(ReasonTooLong, SupportSession.MaxReasonLength) : null;
    }

    /// <summary>The name a support person's changes are logged under, for example "Sam Lee (Alaga support)".</summary>
    public static string ActorName(string name)
    {
        var shortened = name.Length + ActorSuffix.Length > SupportSession.MaxNameLength
            ? name[..(SupportSession.MaxNameLength - ActorSuffix.Length)]
            : name;
        return shortened + ActorSuffix;
    }

    /// <summary><see cref="ActorName"/> in the reader's language, for the audit log.</summary>
    public static string ShowActor(string actorName) =>
        actorName.EndsWith(ActorSuffix, StringComparison.Ordinal)
            ? Words.Of("{0} (Alaga support)", actorName[..^ActorSuffix.Length])
            : actorName;
}

/// <summary>The claims a support person's sign-in carries.</summary>
public static class SupportClaims
{
    /// <summary>On Alaga's support staff: may open the support console.</summary>
    public const string Staff = "alaga:support_staff";

    /// <summary>The support session the person is working in now, when their organisation comes from one.</summary>
    public const string Session = "alaga:support_session";

    public const string Policy = "Support";

    public const string ConsolePath = "/app/support";

    public const string EndPath = "/app/support/end";

    public static bool IsStaff(ClaimsPrincipal user) =>
        user.Identity?.IsAuthenticated == true && user.HasClaim(c => c.Type == Staff);

    public static Guid? SessionIdOf(ClaimsPrincipal user) =>
        user.Identity?.IsAuthenticated == true && Guid.TryParse(user.FindFirstValue(Session), out var id) ? id : null;
}

/// <summary>What opening a session came to: the session, or why it wasn't opened.</summary>
public sealed record SupportOpening(SupportSession? Session, string? Problem);

/// <summary>A support session open now at the person's organisation, for the banner.</summary>
public sealed record OpenSupportSession(Guid Id, Guid CentreId, string CentreName, string SupportName, string Reason, DateTimeOffset EndsAtUtc, string TimeZoneId);

/// <summary>Opens and ends support sessions, and tells the centre.</summary>
public sealed class SupportService(
    DbContextOptions<AlagaDbContext> options,
    IDbContextFactory<AlagaDbContext> dbFactory,
    SupportReader reader,
    IEmailSender email,
    TimeProvider time,
    ILogger<SupportService> logger)
{
    /// <summary>
    /// Opens a session into <paramref name="centreId"/> for <paramref name="user"/>, who must be
    /// on the support staff, ending any session they still have open. The centre's owners,
    /// regional managers and directors are emailed, each in their own language.
    /// </summary>
    public async Task<SupportOpening> OpenAsync(ClaimsPrincipal user, Guid? centreId, string? reason, string? linkBase, CancellationToken cancellationToken = default)
    {
        if (AlagaClaims.UserIdOf(user) is not { } userId || !await reader.IsStaffAsync(userId, cancellationToken))
        {
            return new(null, Words.Of(SupportRules.NotStaff));
        }
        if (centreId is not { } id)
        {
            return new(null, Words.Of(SupportRules.ChooseCentre));
        }
        if (SupportRules.CheckReason(reason) is { } problem)
        {
            return new(null, problem);
        }
        if (await reader.CentreAsync(id, cancellationToken) is not { } centre)
        {
            return new(null, Words.Of(SupportRules.CentreNotFound));
        }

        var name = AlagaClaims.DisplayNameOf(user);
        await EndAsync(user, cancellationToken);
        var now = time.GetUtcNow();
        var session = new SupportSession
        {
            Id = Guid.NewGuid(),
            OrganisationId = centre.OrganisationId,
            CentreId = centre.CentreId,
            SupportUserId = userId,
            SupportName = name.Length > SupportSession.MaxNameLength ? name[..SupportSession.MaxNameLength] : name,
            Reason = reason!.Trim(),
            OpenedAtUtc = now,
            EndsAtUtc = now + SupportRules.SessionLength,
        };

        string zoneId;
        List<(string Email, string? Language)> managers;
        // Written in the customer's own organisation, so the opening is in their audit log.
        await using (var db = Open(centre.OrganisationId, user))
        {
            db.SupportSessions.Add(session);
            await db.SaveChangesAsync(cancellationToken);
            zoneId = await db.Centres.Where(c => c.Id == centre.CentreId).Select(c => c.TimeZoneId).SingleAsync(cancellationToken);
            managers = await db.RoleAssignments
                .Where(r => r.OrganisationId == centre.OrganisationId
                    && (r.Role == Role.Owner || ((r.Role == Role.RegionalManager || r.Role == Role.Director) && r.CentreId == centre.CentreId))
                    && r.User.Email != null)
                .Select(r => new { r.User.Email, r.User.Language })
                .Distinct()
                .Select(r => ValueTuple.Create(r.Email!, r.Language))
                .ToListAsync(cancellationToken);
        }
        logger.LogInformation("Support session {SessionId} opened into centre {CentreId}", session.Id, centre.CentreId);

        var zone = TimeZoneInfo.FindSystemTimeZoneById(zoneId);
        var link = linkBase is null ? null : linkBase.TrimEnd('/') + AppAreas.AuditLog.Path;
        foreach (var (to, language) in managers.DistinctBy(m => m.Item1, StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                await email.SendAsync(Localization.Languages.In(language, () => Email(to, session, centre.CentreName, zone, link)), cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // The session is open and in the audit log either way; one email failing doesn't undo it.
                logger.LogWarning(ex, "Could not email a manager about support session {SessionId}", session.Id);
            }
        }
        return new(session, null);
    }

    /// <summary>The email that tells a centre's manager a session was opened, in the current language.</summary>
    public static EmailMessage Email(string to, SupportSession session, string centreName, TimeZoneInfo zone, string? link) => new(
        to,
        Words.Of("{0} support opened a session at {1}", Product.Name, centreName),
        Words.Of("{0} from {1} support opened a session at {2} on {3}, for this reason: \"{4}\"", session.SupportName, Product.Name, centreName, DisplayTime.Format(session.OpenedAtUtc, zone), session.Reason)
            + "\n\n"
            + Words.Of("Until it ends, at {0} at the latest, they can see and change {1}'s records as its director can. Everything they change is in your audit log under their name.", DisplayTime.Format(session.EndsAtUtc, zone), centreName)
            + "\n\n"
            + Words.Of("If you didn't expect this session, contact {0} support.", Product.Name),
        link);

    /// <summary>Ends every session <paramref name="user"/> has open. Returns how many.</summary>
    public async Task<int> EndAsync(ClaimsPrincipal user, CancellationToken cancellationToken = default)
    {
        if (AlagaClaims.UserIdOf(user) is not { } userId)
        {
            return 0;
        }
        var now = time.GetUtcNow();
        var ended = 0;
        foreach (var (sessionId, organisationId) in await reader.OpenSessionsAsync(userId, now, cancellationToken))
        {
            await using var db = Open(organisationId, user);
            var session = await db.SupportSessions.SingleAsync(s => s.Id == sessionId, cancellationToken);
            session.EndedAtUtc = now;
            session.EndedByName = session.SupportName;
            await db.SaveChangesAsync(cancellationToken);
            logger.LogInformation("Support session {SessionId} ended", sessionId);
            ended++;
        }
        return ended;
    }

    /// <summary>The support sessions open now at the signed-in person's organisation, for the banner.</summary>
    public async Task<IReadOnlyList<OpenSupportSession>> OpenHereAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var now = time.GetUtcNow();
        return await db.SupportSessions
            .Where(s => s.EndedAtUtc == null && s.EndsAtUtc > now)
            .OrderBy(s => s.OpenedAtUtc)
            .Select(s => new OpenSupportSession(s.Id, s.CentreId, s.Centre.Name, s.SupportName, s.Reason, s.EndsAtUtc, s.Centre.TimeZoneId))
            .ToListAsync(cancellationToken);
    }

    /// <summary>
    /// A context in the customer's organisation, with the support person as the audit actor:
    /// "Sam Lee (Alaga support)".
    /// </summary>
    private AlagaDbContext Open(Guid organisationId, ClaimsPrincipal user) => new(
        options,
        new FixedTenantContext(TenantScope.ForOrganisation(organisationId)),
        new FixedAuditActor(AlagaClaims.UserIdOf(user), SupportRules.ActorName(AlagaClaims.DisplayNameOf(user))),
        time);
}
