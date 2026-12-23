using System.Globalization;
using Alaga.Data;
using Alaga.Data.Auditing;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Ratios;
using Alaga.Shared.Reports;
using Alaga.Web.Email;
using Alaga.Web.Push;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Alaga.Ratios.Localization;

namespace Alaga.Web.Reports;

/// <summary>Wakes the supply alert send as soon as a supply alert is recorded (Milestone 1.3, task 5).</summary>
public sealed class SupplyAlertWake : BackgroundWake
{
    /// <summary>How often the send looks for alerts even when nothing woke it, such as after a restart.</summary>
    public static readonly TimeSpan CheckEvery = TimeSpan.FromMinutes(1);
}

/// <summary>
/// Sends supply alerts to families right away (Milestone 1.3, task 5), rather than with the
/// evening report: "diapers running low" is something to bring tomorrow morning. An alert goes to
/// the same guardians as the daily report (<see cref="ReportSending"/>): each one not marked "may not
/// pick up" sees it on their child's page, and each with an email address gets an email. Each sent
/// alert is stored as a <see cref="SupplyAlertSend"/> before its emails go out, so an alert is
/// never sent twice, even by two servers at once. A correction of an alert is sent as an update; an
/// alert corrected or removed before it was sent isn't sent. Alerts received more than
/// <see cref="MaxAge"/> ago aren't sent, so a server that was down overnight doesn't send stale ones.
/// </summary>
public static class SupplyAlertSending
{
    /// <summary>The name the audit log shows for the send.</summary>
    public const string ActorName = "Supply alert send";

    /// <summary>The oldest alert, by when the server received it, that is still sent.</summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromHours(12);

    /// <summary>Where a guardian sees the child's page, with its supply alerts, under the app's address.</summary>
    public static string FamilyChildPath(Guid childId) => $"/app/family/{childId}";

    /// <summary>Sends every supply alert not sent yet. Returns how many went.</summary>
    /// <param name="linkBase">The app's address for the link in the email, or null to leave the link out.</param>
    public static async Task<int> SendDueAsync(
        DbContextOptions<AlagaDbContext> options, IEmailSender email, TimeProvider time, string? linkBase, ILogger logger,
        FamilyPushQueue? push = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(email);
        ArgumentNullException.ThrowIfNull(logger);
        var now = time.GetUtcNow();
        var since = now - MaxAge;
        List<(Guid Id, Guid OrganisationId)> due;
        await using (var system = new AlagaDbContext(options, new FixedTenantContext(TenantScope.System), FixedAuditActor.System, time))
        {
            due = (await system.ReportEntries.AsNoTracking()
                    .Where(e => e.Kind == ReportEntryKind.SupplyAlert && e.ReceivedAtUtc >= since)
                    .Where(e => !system.SupplyAlertSends.Any(s => s.ReportEntryId == e.Id))
                    .Where(e => !system.ReportEntries.Any(r => r.ReplacesEntryId == e.Id))
                    .OrderBy(e => e.ReceivedAtUtc)
                    .Select(e => new { e.Id, e.OrganisationId })
                    .ToListAsync(cancellationToken))
                .Select(e => (e.Id, e.OrganisationId))
                .ToList();
        }

        var sent = 0;
        foreach (var organisation in due.GroupBy(e => e.OrganisationId))
        {
            try
            {
                await using var db = new AlagaDbContext(
                    options, new FixedTenantContext(TenantScope.ForOrganisation(organisation.Key)), new FixedAuditActor(null, ActorName), time);
                var result = await SendAsync(db, email, organisation.Select(e => e.Id).ToList(), linkBase, now, push, cancellationToken);
                sent += result.Sent;
                foreach (var problem in result.Problems)
                {
                    logger.LogWarning("Supply alert send in organisation {OrganisationId}: {Problem}", organisation.Key, problem);
                }
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                // One organisation's failure mustn't stop the others' alerts.
                logger.LogError(e, "Supply alert send failed in organisation {OrganisationId}.", organisation.Key);
            }
        }
        return sent;
    }

    /// <summary>
    /// Sends the given supply alert entries, skipping any already sent, corrected or removed.
    /// </summary>
    /// <param name="db">A context scoped to the entries' organisation; its audit actor is who sends.</param>
    public static async Task<ReportSendResult> SendAsync(
        AlagaDbContext db, IEmailSender email, IReadOnlyCollection<Guid> entryIds, string? linkBase, DateTimeOffset now,
        FamilyPushQueue? push = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(email);
        ArgumentNullException.ThrowIfNull(entryIds);
        var entries = await db.ReportEntries.AsNoTracking()
            .Where(e => entryIds.Contains(e.Id) && e.Kind == ReportEntryKind.SupplyAlert)
            .Where(e => !db.SupplyAlertSends.Any(s => s.ReportEntryId == e.Id))
            .Where(e => !db.ReportEntries.Any(r => r.ReplacesEntryId == e.Id))
            .OrderBy(e => e.ReceivedAtUtc)
            .ToListAsync(cancellationToken);
        if (entries.Count == 0)
        {
            return new ReportSendResult(0, 0, 0, 0, 0, []);
        }
        var childIds = entries.Select(e => e.ChildId).Distinct().ToList();
        var centreIds = entries.Select(e => e.CentreId).Distinct().ToList();
        var children = await db.Children.AsNoTracking()
            .Where(c => childIds.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, c => string.IsNullOrWhiteSpace(c.PreferredName) ? c.FirstName : c.PreferredName, cancellationToken);
        var centres = await db.Centres.AsNoTracking()
            .Where(c => centreIds.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, cancellationToken);
        var guardians = await ReportSending.FamilyEmailsAsync(db, childIds, FamilyNews.SupplyAlert, cancellationToken);

        int sentAlerts = 0, noEmail = 0, already = 0;
        var emails = new List<EmailMessage>();
        foreach (var entry in entries)
        {
            var to = FamilyRecipient.Distinct(guardians[entry.ChildId]);
            var row = new SupplyAlertSend
            {
                Id = Guid.NewGuid(), OrganisationId = entry.OrganisationId, CentreId = entry.CentreId, ChildId = entry.ChildId,
                ReportEntryId = entry.Id, SentAtUtc = now, EmailCount = to.Count,
            };
            db.SupplyAlertSends.Add(row);
            try
            {
                // One at a time: if another server sent this alert a moment ago, only this one is skipped.
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException e) when (e.InnerException is SqlException { Number: 2601 or 2627 })
            {
                // 2601 and 2627: SQL Server's duplicate-key errors. The alert was sent already.
                db.Entry(row).State = EntityState.Detached;
                already++;
                continue;
            }
            sentAlerts++;
            var centre = centres[entry.CentreId];
            var zone = CentreTime.Zone(centre.TimeZoneId);
            // What to bring is said at once: it is what they need at the shop.
            push?.Enqueue(FamilyPush.About(entry.OrganisationId, FamilyNews.SupplyAlert, entry.ChildId, () => new FamilyNote(
                centre.Name, Words.Of("{0}: {1}", children[entry.ChildId], ReportWords.Describe(entry.ToRecord(), zone)),
                FamilyChildPath(entry.ChildId), $"supply-{entry.ReplacesEntryId ?? entry.Id:N}")));
            if (to.Count == 0)
            {
                noEmail++;
                continue;
            }
            var link = linkBase is null ? null : linkBase.TrimEnd('/') + FamilyChildPath(entry.ChildId);
            emails.AddRange(to.Select(r => Alaga.Web.Localization.Languages.In(r.Language, () =>
                Email(r.Email, children[entry.ChildId], centre.Name, entry.ToRecord(), isUpdate: entry.ReplacesEntryId is not null, zone, link))));
        }

        var sent = 0;
        var problems = new List<string>();
        foreach (var message in emails)
        {
            try
            {
                await email.SendAsync(message, cancellationToken);
                sent++;
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                // One bad address or a mail server hiccup mustn't stop the other families' emails.
                problems.Add($"The email to {message.To} didn't go out: {(e is EmailNotSentException ? e.Message : "the address or the mail server refused it.")}");
            }
        }
        return new ReportSendResult(sentAlerts, sent, 0, already, noEmail, problems);
    }

    /// <summary>The email: what to bring, when it was asked, and the link to the child's page.</summary>
    /// <param name="isUpdate">The alert corrects an earlier one.</param>
    public static EmailMessage Email(
        string to, string childName, string centreName, ReportEntryRecord alert, bool isUpdate, TimeZoneInfo zone, string? link)
    {
        ArgumentNullException.ThrowIfNull(alert);
        var at = TimeZoneInfo.ConvertTime(alert.OccurredAtUtc, zone);
        var lines = new List<string>
        {
            isUpdate
                ? Words.Of("{0} changed a supply alert for {1}. It now says:", centreName, childName)
                : Words.Of("{0} asks you to bring something for {1}:", centreName, childName),
            "",
            ReportWords.Describe(alert, zone),
            "",
            Words.Of("Sent at {0}.", Dates.Format(at, "h:mm tt 'on' dddd, MMMM d")),
            link is null
                ? Words.Of("You can also see it in Alaga, under My children.")
                : Words.Of("You can also see it in Alaga:"),
        };
        return new EmailMessage(to, isUpdate ? Words.Of("Changed supply alert for {0}", childName) : Words.Of("Supply alert for {0}", childName), string.Join("\n", lines), link);
    }
}

/// <summary>Runs <see cref="SupplyAlertSending"/> as soon as a supply alert is recorded, and once a minute.</summary>
public sealed class SupplyAlertSender(
    IServiceScopeFactory scopes, SupplyAlertWake wake, TimeProvider time, IConfiguration configuration,
    FamilyPushQueue push, ILogger<SupplyAlertSender> logger) : BackgroundService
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
                await SupplyAlertSending.SendDueAsync(
                    options, email, time, configuration[ScheduledReportSender.PublicBaseUrlSetting], logger, push, stoppingToken);
            }
            catch (Exception e) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(e, "The supply alert send couldn't run; it tries again in a minute.");
            }

            try
            {
                await wake.WaitAsync(SupplyAlertWake.CheckEvery, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }
}
