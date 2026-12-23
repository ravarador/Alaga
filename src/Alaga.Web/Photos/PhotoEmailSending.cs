using System.Globalization;
using Alaga.Data;
using Alaga.Data.Auditing;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Web.Children;
using Alaga.Web.Email;
using Alaga.Web.Push;
using Alaga.Web.Reports;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Alaga.Ratios.Localization;

namespace Alaga.Web.Photos;

/// <summary>Wakes the photo email send early, when the demo clock moves. Otherwise it checks once a minute.</summary>
public sealed class PhotoEmailWake : BackgroundWake
{
    /// <summary>How often the send looks for new photos.</summary>
    public static readonly TimeSpan CheckEvery = TimeSpan.FromMinutes(1);
}

/// <summary>What one run of the photo email send did.</summary>
/// <param name="Sent">Children whose new photos were recorded as told to the family.</param>
/// <param name="Delivered">Emails that went out.</param>
public sealed record PhotoEmailResult(int Sent, int Delivered, IReadOnlyList<string> Problems);

/// <summary>
/// Tells a child's guardians by email that new photos of the child were shared (Milestone 1.5,
/// task 3, "photo updates", read as this by Claude and listed for Ravni). A photo counts once its
/// family may see it (<see cref="PhotoSharing"/>, with the consent answers as they are when the
/// email goes) and it reached the server at least <see cref="Settles"/> earlier, so a burst of
/// photos goes in one email and one taken out straight away isn't mentioned. A child's family gets
/// at most one an hour: the next waits until <see cref="AtMostEvery"/> after the last, and then
/// covers every photo since. The guardians are those of daily reports (<see cref="ReportSending"/>)
/// who haven't turned photo emails off; the send is recorded even when none of them gets an email,
/// so the audit log shows it. Each send names the child's send before it, unique per child, so two
/// servers can't both send the next one. Photos that reached the server more than
/// <see cref="LooksBack"/> earlier (for example while the website was down) aren't mentioned.
/// </summary>
public static class PhotoEmailSending
{
    /// <summary>The name the audit log shows for the send.</summary>
    public const string ActorName = "Photo email send";

    public static readonly TimeSpan AtMostEvery = TimeSpan.FromHours(1);

    public static readonly TimeSpan Settles = TimeSpan.FromMinutes(5);

    public static readonly TimeSpan LooksBack = TimeSpan.FromDays(1);

    /// <summary>Sends every photo email that is due, in every organisation. Returns how many children's families were told.</summary>
    /// <param name="linkBase">The app's address for the link in the email, or null to leave the link out.</param>
    public static async Task<int> SendDueAsync(
        DbContextOptions<AlagaDbContext> options, IEmailSender email, TimeProvider time, string? linkBase, ILogger logger,
        FamilyPushQueue? push = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);
        var now = time.GetUtcNow();
        List<Guid> organisations;
        await using (var system = new AlagaDbContext(options, new FixedTenantContext(TenantScope.System), FixedAuditActor.System, time))
        {
            var (from, until) = Window(now);
            organisations = await system.Photos.AsNoTracking()
                .Where(p => p.ReceivedAtUtc > from && p.ReceivedAtUtc <= until)
                .Select(p => p.OrganisationId)
                .Distinct()
                .ToListAsync(cancellationToken);
        }

        var sent = 0;
        foreach (var organisationId in organisations)
        {
            try
            {
                await using var db = new AlagaDbContext(
                    options, new FixedTenantContext(TenantScope.ForOrganisation(organisationId)), new FixedAuditActor(null, ActorName), time);
                var result = await SendAsync(db, email, linkBase, now, push, cancellationToken);
                sent += result.Sent;
                foreach (var problem in result.Problems)
                {
                    logger.LogWarning("Photo email send in organisation {OrganisationId}: {Problem}", organisationId, problem);
                }
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                // One organisation's failure mustn't stop the others' emails.
                logger.LogError(e, "Photo email send failed in organisation {OrganisationId}.", organisationId);
            }
        }
        return sent;
    }

    /// <summary>The photos that may be mentioned at <paramref name="now"/>: received after the first instant, up to the second.</summary>
    private static (DateTimeOffset From, DateTimeOffset Until) Window(DateTimeOffset now) => (now - LooksBack, now - Settles);

    /// <summary>Sends the photo emails that are due in one organisation.</summary>
    /// <param name="db">A context scoped to the organisation; its audit actor is who sends.</param>
    public static async Task<PhotoEmailResult> SendAsync(
        AlagaDbContext db, IEmailSender email, string? linkBase, DateTimeOffset now, FamilyPushQueue? push = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(email);
        var (from, until) = Window(now);
        var children = await db.PhotoTags.AsNoTracking()
            .Where(t => t.Photo.ReceivedAtUtc > from && t.Photo.ReceivedAtUtc <= until)
            .Select(t => t.ChildId)
            .Distinct()
            .ToListAsync(cancellationToken);
        // Each child's latest send: the one no later send follows.
        var latest = await db.PhotoEmailSends.AsNoTracking()
            .Where(s => children.Contains(s.ChildId) && !db.PhotoEmailSends.Any(n => n.ChildId == s.ChildId && n.PreviousSendId == s.Id))
            .ToDictionaryAsync(s => s.ChildId, cancellationToken);

        var sent = 0;
        var emails = new List<EmailMessage>();
        foreach (var childId in children)
        {
            var last = latest.GetValueOrDefault(childId);
            // A send later than now means the demo clock was moved back; it doesn't hold this one.
            var lastCounts = last is not null && last.SentAtUtc <= now;
            if (lastCounts && now < last!.SentAtUtc + AtMostEvery)
            {
                continue;
            }
            var since = lastCounts && last!.UpToUtc > from ? last.UpToUtc : from;
            var photos = await db.Photos.AsNoTracking()
                .Where(p => p.ReceivedAtUtc > since && p.ReceivedAtUtc <= until && p.Tags.Any(t => t.ChildId == childId))
                .Select(p => p.Tags.Select(t => t.ChildId).ToList())
                .ToListAsync(cancellationToken);
            if (photos.Count == 0)
            {
                continue;
            }
            var withConsent = await PhotoConsents.GivenAsync(db, photos.SelectMany(p => p).Distinct().ToList(), cancellationToken);
            var shared = photos.Count(p => PhotoSharing.IsSharedWithFamilyOf(childId, p, withConsent));
            if (shared == 0)
            {
                continue;
            }

            var child = await db.Children.AsNoTracking().Include(c => c.Centre).SingleAsync(c => c.Id == childId, cancellationToken);
            var to = FamilyRecipient.Distinct((await ReportSending.FamilyEmailsAsync(db, [childId], FamilyNews.Photos, cancellationToken))[childId]
                .OrderBy(r => r.Email, StringComparer.OrdinalIgnoreCase));
            var send = new PhotoEmailSend
            {
                Id = Guid.NewGuid(), OrganisationId = child.OrganisationId, CentreId = child.CentreId, ChildId = childId,
                SentAtUtc = now, UpToUtc = until, PreviousSendId = last?.Id, PhotoCount = shared, EmailCount = to.Count,
            };
            db.PhotoEmailSends.Add(send);
            try
            {
                // One child at a time: if another server sent this child's a moment ago, only this one is skipped.
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException e) when (e.InnerException is SqlException { Number: 2601 or 2627 })
            {
                // 2601, 2627: SQL Server's duplicate-key errors. Another send followed the same
                // latest send first.
                db.Entry(send).State = EntityState.Detached;
                continue;
            }
            sent++;
            push?.Enqueue(FamilyPush.About(child.OrganisationId, FamilyNews.Photos, childId, () =>
                new FamilyNote(child.Centre.Name, Capitalised(NewPhotos(child, shared)), $"{Identity.AppAreas.FamilyPath}/{childId}", $"photos-{childId:N}")));
            var link = linkBase is null ? null : $"{linkBase.TrimEnd('/')}{Identity.AppAreas.FamilyPath}/{childId}";
            emails.AddRange(to.Select(r => Alaga.Web.Localization.Languages.In(r.Language, () => Email(r.Email, child, shared, link))));
        }

        var delivered = 0;
        var problems = new List<string>();
        foreach (var message in emails)
        {
            try
            {
                await email.SendAsync(message, cancellationToken);
                delivered++;
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                // One bad address or a mail server hiccup mustn't stop the other families' emails.
                problems.Add($"The email to {message.To} didn't go out: {(e is EmailNotSentException ? e.Message : "the address or the mail server refused it.")}");
            }
        }
        return new PhotoEmailResult(sent, delivered, problems);
    }

    /// <summary>The email: how many new photos of whom, how to turn these emails off, and the link to the child's page.</summary>
    public static EmailMessage Email(string to, Child child, int photos, string? link)
    {
        ArgumentNullException.ThrowIfNull(child);
        var first = GoesBy(child);
        var what = NewPhotos(child, photos);
        var lines = new List<string>
        {
            Words.Of("{0} shared {1}.", child.Centre.Name, what),
            "",
            Words.Of("You get this email at most once an hour. To stop it, open Emails and notifications from My children in Alaga."),
            "",
            (photos, link) switch
            {
                (1, null) => Words.Of("See it on {0}'s page in Alaga.", first),
                (1, _) => Words.Of("See it on {0}'s page in Alaga:", first),
                (_, null) => Words.Of("See them on {0}'s page in Alaga.", first),
                _ => Words.Of("See them on {0}'s page in Alaga:", first),
            },
        };
        return new EmailMessage(to, Capitalised(what), string.Join("\n", lines), link);
    }

    private static string GoesBy(Child child) => string.IsNullOrWhiteSpace(child.PreferredName) ? child.FirstName : child.PreferredName;

    private static string NewPhotos(Child child, int photos) => photos == 1
        ? Words.Of("a new photo of {0}", GoesBy(child))
        : Words.Of("{0} new photos of {1}", photos.ToString(CultureInfo.InvariantCulture), GoesBy(child));

    private static string Capitalised(string text) => $"{char.ToUpperInvariant(text[0])}{text[1..]}";
}

/// <summary>Runs <see cref="PhotoEmailSending"/> once a minute, and when nudged.</summary>
public sealed class PhotoEmailSender(
    IServiceScopeFactory scopes, PhotoEmailWake wake, TimeProvider time, IConfiguration configuration,
    FamilyPushQueue push, ILogger<PhotoEmailSender> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var options = scope.ServiceProvider.GetRequiredService<DbContextOptions<AlagaDbContext>>();
                var email = scope.ServiceProvider.GetRequiredService<IEmailSender>();
                await PhotoEmailSending.SendDueAsync(
                    options, email, time, configuration[ScheduledReportSender.PublicBaseUrlSetting], logger, push, stoppingToken);
            }
            catch (Exception e) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(e, "The photo email send couldn't run; it tries again in a minute.");
            }

            try
            {
                await wake.WaitAsync(PhotoEmailWake.CheckEvery, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }
}
