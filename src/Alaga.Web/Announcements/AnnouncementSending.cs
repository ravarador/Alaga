using System.Globalization;
using Alaga.Data;
using Alaga.Data.Auditing;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Web.Demo;
using Alaga.Web.Email;
using Alaga.Web.Push;
using Alaga.Web.Reports;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Alaga.Ratios.Localization;
using Alaga.Ratios;

namespace Alaga.Web.Announcements;

/// <summary>
/// Wakes the announcement send early: when one is scheduled, or the demo clock moves. Otherwise it
/// checks once a minute.
/// </summary>
public sealed class AnnouncementWake : BackgroundWake
{
    /// <summary>How often the send looks for announcements whose time has come.</summary>
    public static readonly TimeSpan CheckEvery = TimeSpan.FromMinutes(1);
}

/// <summary>
/// Sends announcements (Milestone 1.5, task 2). An announcement reaches the children at its centre,
/// or in its room, when it goes; each child is recorded, so their guardians see it on their pages,
/// and each guardian with an email address gets one email, even with several children in it. The
/// guardians are the same as for daily reports (<see cref="ReportSending"/>): not one marked "may
/// not pick up". Marking it sent is a concurrency check, so it goes once even from two servers, and
/// never after it was cancelled. Times follow the app's clock, so the demo clock can move past a
/// scheduled time. One whose time passed while the website was down goes when it is back.
/// </summary>
public static class AnnouncementSending
{
    /// <summary>The name the audit log shows for the scheduled send.</summary>
    public const string ActorName = "Announcement send";

    /// <summary>Sends every announcement whose time has come. Returns how many went.</summary>
    /// <param name="linkBase">The app's address for the link in the email, or null to leave the link out.</param>
    public static async Task<int> SendDueAsync(
        DbContextOptions<AlagaDbContext> options, IEmailSender email, TimeProvider time, string? linkBase, ILogger logger,
        FamilyPushQueue? push = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);
        var now = time.GetUtcNow();
        List<(Guid Id, Guid OrganisationId)> due;
        await using (var system = new AlagaDbContext(options, new FixedTenantContext(TenantScope.System), FixedAuditActor.System, time))
        {
            var waiting = await system.Announcements.AsNoTracking()
                .Where(a => a.SentAtUtc == null && a.CancelledAtUtc == null)
                .Select(a => new { a.Id, a.OrganisationId, a.SendAtLocal, a.TimeZoneId })
                .ToListAsync(cancellationToken);
            due = waiting
                .Where(a => UtcOf(a.SendAtLocal, a.TimeZoneId) <= now)
                .OrderBy(a => UtcOf(a.SendAtLocal, a.TimeZoneId))
                .Select(a => (a.Id, a.OrganisationId))
                .ToList();
        }

        var sent = 0;
        foreach (var organisation in due.GroupBy(a => a.OrganisationId))
        {
            try
            {
                await using var db = new AlagaDbContext(
                    options, new FixedTenantContext(TenantScope.ForOrganisation(organisation.Key)), new FixedAuditActor(null, ActorName), time);
                var result = await SendAsync(db, email, organisation.Select(a => a.Id).ToList(), linkBase, now, push, cancellationToken);
                sent += result.Sent;
                foreach (var problem in result.Problems)
                {
                    logger.LogWarning("Announcement send in organisation {OrganisationId}: {Problem}", organisation.Key, problem);
                }
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                // One organisation's failure mustn't stop the others' announcements.
                logger.LogError(e, "Announcement send failed in organisation {OrganisationId}.", organisation.Key);
            }
        }
        return sent;
    }

    /// <summary>
    /// Sends the given announcements, skipping any already sent or cancelled.
    /// </summary>
    /// <param name="db">A context scoped to the announcements' organisation; its audit actor is who sends.</param>
    public static async Task<AnnouncementSendResult> SendAsync(
        AlagaDbContext db, IEmailSender email, IReadOnlyCollection<Guid> announcementIds, string? linkBase, DateTimeOffset now,
        FamilyPushQueue? push = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(email);
        ArgumentNullException.ThrowIfNull(announcementIds);
        var announcements = await db.Announcements
            .Where(a => announcementIds.Contains(a.Id) && a.SentAtUtc == null && a.CancelledAtUtc == null)
            .ToListAsync(cancellationToken);
        var sent = 0;
        var emails = new List<EmailMessage>();
        foreach (var announcement in announcements)
        {
            var children = await db.Children.AsNoTracking()
                .Where(c => c.CentreId == announcement.CentreId && (announcement.RoomId == null || c.RoomId == announcement.RoomId))
                .Select(c => c.Id)
                .ToListAsync(cancellationToken);
            var to = FamilyRecipient.Distinct((await ReportSending.FamilyEmailsAsync(db, children, FamilyNews.Announcement, cancellationToken))
                .SelectMany(g => g)
                .OrderBy(r => r.Email, StringComparer.OrdinalIgnoreCase));
            announcement.SentAtUtc = now;
            announcement.EmailCount = to.Count;
            announcement.Recipients.AddRange(children.Select(childId => new AnnouncementRecipient
            {
                Id = Guid.NewGuid(), OrganisationId = announcement.OrganisationId, AnnouncementId = announcement.Id, ChildId = childId,
            }));
            try
            {
                // One at a time: if another server sent this one, or it was cancelled, a moment ago, only this one is skipped.
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (Exception e) when (e is DbUpdateConcurrencyException
                || (e is DbUpdateException && e.InnerException is SqlException { Number: 2601 or 2627 or 1205 })
                || (e is InvalidOperationException && e.InnerException is DbUpdateException { InnerException: SqlException { Number: 1205 } }))
            {
                // Sent or cancelled by someone else since it was loaded: the marked row changed, or
                // (2601, 2627: SQL Server's duplicate-key errors) its recipients were recorded already.
                // 1205: SQL Server chose this save as a deadlock's victim, while another server sent
                // or cancelled it at the same moment, and rolled it back; nothing of it is stored, so
                // if the other didn't send it, the next scheduled pass does.
                // Only this one is let go: the others in the list are still to send.
                foreach (var recipient in announcement.Recipients.ToList())
                {
                    db.Entry(recipient).State = EntityState.Detached;
                }
                db.Entry(announcement).State = EntityState.Detached;
                continue;
            }
            sent++;
            var centre = await db.Centres.AsNoTracking().SingleAsync(c => c.Id == announcement.CentreId, cancellationToken);
            var room = announcement.RoomId is { } roomId
                ? await db.Rooms.AsNoTracking().Where(r => r.Id == roomId).Select(r => r.Name).SingleOrDefaultAsync(cancellationToken)
                : null;
            // One for each guardian, however many of their children are in it.
            push?.Enqueue(FamilyPush.About(announcement.OrganisationId, FamilyNews.Announcement, children, () =>
                new FamilyNote(centre.Name, announcement.Title, Identity.AppAreas.FamilyPath, $"announcement-{announcement.Id:N}")));
            var zone = CentreTime.Zone(announcement.TimeZoneId);
            var link = linkBase is null ? null : linkBase.TrimEnd('/') + Identity.AppAreas.FamilyPath;
            emails.AddRange(to.Select(r => Alaga.Web.Localization.Languages.In(r.Language, () => Email(r.Email, announcement, centre.Name, room, zone, link))));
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
        return new AnnouncementSendResult(sent, delivered, problems);
    }

    /// <summary>The email: who sent it to whom, the title and words, when, and the link to the family's pages.</summary>
    public static EmailMessage Email(string to, Announcement announcement, string centreName, string? roomName, TimeZoneInfo zone, string? link)
    {
        ArgumentNullException.ThrowIfNull(announcement);
        var at = TimeZoneInfo.ConvertTime(announcement.SentAtUtc ?? announcement.CreatedAtUtc, zone);
        var lines = new List<string>
        {
            roomName is null
                ? Words.Of("{0} at {1} sent this to every family at the centre:", announcement.CreatedByName, centreName)
                : Words.Of("{0} at {1} sent this to the families in {2}:", announcement.CreatedByName, centreName, roomName),
            "",
            announcement.Title,
            "",
            announcement.Text,
            "",
            Words.Of("Sent at {0}.", Dates.Format(at, "h:mm tt 'on' dddd, MMMM d")),
            link is null
                ? Words.Of("You can also see it in Alaga, under My children.")
                : Words.Of("You can also see it in Alaga:"),
        };
        return new EmailMessage(to, $"{centreName}: {announcement.Title}", string.Join("\n", lines), link);
    }

    /// <summary>When a local time in a time zone happens. A time the clocks skipped (refused when scheduling) counts as an hour later.</summary>
    public static DateTimeOffset UtcOf(DateTime local, string timeZoneId)
    {
        var zone = CentreTime.Zone(timeZoneId);
        var (utc, _) = DemoClock.UtcFor(DateOnly.FromDateTime(local), TimeOnly.FromDateTime(local), zone);
        if (utc is null)
        {
            var later = local.AddHours(1);
            (utc, _) = DemoClock.UtcFor(DateOnly.FromDateTime(later), TimeOnly.FromDateTime(later), zone);
        }
        return utc!.Value;
    }
}

/// <summary>Runs <see cref="AnnouncementSending"/> once a minute, and when nudged.</summary>
public sealed class AnnouncementSender(
    IServiceScopeFactory scopes, AnnouncementWake wake, TimeProvider time, IConfiguration configuration,
    FamilyPushQueue push, ILogger<AnnouncementSender> logger) : BackgroundService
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
                await AnnouncementSending.SendDueAsync(
                    options, email, time, configuration[ScheduledReportSender.PublicBaseUrlSetting], logger, push, stoppingToken);
            }
            catch (Exception e) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(e, "The announcement send couldn't run; it tries again in a minute.");
            }

            try
            {
                await wake.WaitAsync(AnnouncementWake.CheckEvery, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }
}
