using System.Globalization;
using Alaga.Data;
using Alaga.Data.Entities;
using Alaga.Ratios;
using Alaga.Shared.Reports;
using Alaga.Web.Attendance;
using Alaga.Web.Email;
using Alaga.Web.Push;
using Microsoft.EntityFrameworkCore;
using Alaga.Ratios.Localization;
using Alaga.Web.Localization;

namespace Alaga.Web.Reports;

/// <summary>What a send did: reports sent, emails sent, and reports left alone, with why.</summary>
/// <param name="Sent">Reports sent.</param>
/// <param name="Emails">Emails that went out.</param>
/// <param name="Empty">Children checked in whose report has nothing in it yet, so it wasn't sent.</param>
/// <param name="AlreadySent">Reports left alone because they were already sent that day.</param>
/// <param name="NoEmail">Reports sent to a family with no guardian email on file: they see it only on their page.</param>
/// <param name="Problems">Emails that didn't go out, in words.</param>
public sealed record ReportSendResult(int Sent, int Emails, int Empty, int AlreadySent, int NoEmail, IReadOnlyList<string> Problems);

/// <summary>
/// Sends a centre's daily reports for one day to families (Milestone 1.3, task 4). A report goes
/// to the child's guardians who may see the child's records on their own page (the rule of
/// <see cref="Family.FamilyService"/>): a guardian not marked "may not pick up". Each sent report
/// is stored as a <see cref="ReportSend"/>, which lets the guardians see that day's report on their
/// page; each guardian with an email address also gets it by email. Rows are saved before any
/// email goes out, so a failed email never leads to a second send.
/// </summary>
public static class ReportSending
{
    /// <summary>Where a guardian reads one day's report, under the app's address.</summary>
    public static string FamilyReportPath(Guid childId, DateOnly date) =>
        $"/app/family/{childId}/reports/{date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}";

    /// <param name="db">A context scoped to the centre's organisation; its audit actor is who sends.</param>
    /// <param name="onlyChildren">
    /// The children to send for, even if their report was sent already; or null for every child
    /// checked in that day whose report wasn't sent yet.
    /// </param>
    /// <param name="scheduled">Sent by the scheduled send rather than by a person.</param>
    /// <param name="linkBase">The app's address for the link in the email, or null to leave the link out.</param>
    /// <param name="push">Where notifications to families' phones wait to go (gaps in the plan, task 4).</param>
    public static async Task<ReportSendResult> SendAsync(
        AlagaDbContext db, IEmailSender email, Centre centre, DateOnly date, IReadOnlyCollection<Guid>? onlyChildren,
        bool scheduled, Guid? sentByUserId, string? linkBase, DateTimeOffset now, FamilyPushQueue? push = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(email);
        ArgumentNullException.ThrowIfNull(centre);
        var zone = CentreTime.Zone(centre.TimeZoneId);
        var (from, until) = AttendanceService.DayInUtc(date, zone);

        var childIds = (await ReportService.CheckedInAsync(db, centre.Id, from, until, childId: null, cancellationToken))
            .Where(id => onlyChildren is null || onlyChildren.Contains(id))
            .ToList();
        if (childIds.Count == 0)
        {
            return new ReportSendResult(0, 0, 0, 0, 0, []);
        }
        var entries = (await ReportService.EntriesInAsync(db, centre.Id, from, until, cancellationToken)).ToLookup(e => e.ChildId);
        var alreadySent = onlyChildren is null
            ? (await db.ReportSends.AsNoTracking()
                .Where(s => s.CentreId == centre.Id && s.Date == date)
                .Select(s => s.ChildId)
                .ToListAsync(cancellationToken)).ToHashSet()
            : [];
        var children = await db.Children.AsNoTracking()
            .Where(c => childIds.Contains(c.Id))
            .Select(c => new { c.Id, c.FirstName, c.PreferredName, c.LastName })
            .ToListAsync(cancellationToken);
        var guardians = await FamilyEmailsAsync(db, childIds, FamilyNews.DailyReport, cancellationToken);

        int empty = 0, skipped = 0, noEmail = 0;
        var emails = new List<EmailMessage>();
        var pushes = new List<FamilyPush>();
        foreach (var child in children.OrderBy(c => c.FirstName, StringComparer.CurrentCultureIgnoreCase).ThenBy(c => c.LastName, StringComparer.CurrentCultureIgnoreCase))
        {
            if (alreadySent.Contains(child.Id))
            {
                skipped++;
                continue;
            }
            var report = DailyReport.ForFamily(entries[child.Id]);
            if (report.Count == 0)
            {
                empty++;
                continue;
            }
            var to = FamilyRecipient.Distinct(guardians[child.Id]);
            if (to.Count == 0)
            {
                noEmail++;
            }
            db.ReportSends.Add(new ReportSend
            {
                Id = Guid.NewGuid(), OrganisationId = centre.OrganisationId, CentreId = centre.Id, ChildId = child.Id,
                Date = date, SentAtUtc = now, IsScheduled = scheduled, SentByUserId = scheduled ? null : sentByUserId,
                EntryCount = report.Count, EmailCount = to.Count,
            });
            var name = string.IsNullOrWhiteSpace(child.PreferredName) ? child.FirstName : child.PreferredName;
            var link = linkBase is null ? null : linkBase.TrimEnd('/') + FamilyReportPath(child.Id, date);
            emails.AddRange(to.Select(r => Languages.In(r.Language, () => Email(r.Email, name, centre.Name, date, report, zone, link))));
            pushes.Add(FamilyPush.About(centre.OrganisationId, FamilyNews.DailyReport, child.Id, () =>
                new FamilyNote(centre.Name, Subject(name, date), FamilyReportPath(child.Id, date), $"report-{child.Id:N}-{date:yyyyMMdd}")));
        }
        await db.SaveChangesAsync(cancellationToken);
        pushes.ForEach(p => push?.Enqueue(p));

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
        var reports = children.Count - empty - skipped;
        return new ReportSendResult(reports, sent, empty, skipped, noEmail, problems);
    }

    /// <summary>
    /// The email addresses of each child's guardians who may see the child's records on their own
    /// page (not marked "may not pick up") and who haven't turned off this kind of email (Milestone
    /// 1.5, task 3), trimmed; a child with none has no entry. What can't wait always goes. Each comes with
    /// the language the guardian chose on their account, if they have one (Milestone 4.4), so the
    /// email is written in it.
    /// </summary>
    internal static async Task<ILookup<Guid, FamilyRecipient>> FamilyEmailsAsync(
        AlagaDbContext db, IReadOnlyCollection<Guid> childIds, FamilyNews kind, CancellationToken cancellationToken) =>
        (await db.ChildContacts.AsNoTracking()
            .Where(l => childIds.Contains(l.ChildId) && l.IsGuardian && l.Pickup != PickupPermission.MayNotPickUp
                && l.Contact.Email != null && l.Contact.Email != "")
            .Where(l => kind == FamilyNews.SupplyAlert || kind == FamilyNews.Incident || kind == FamilyNews.Outing || kind == FamilyNews.IndividualPlan || kind == FamilyNews.Closing
                || (kind == FamilyNews.DailyReport && !l.Contact.ReportEmailsOff)
                || (kind == FamilyNews.Message && !l.Contact.MessageEmailsOff)
                || (kind == FamilyNews.Announcement && !l.Contact.AnnouncementEmailsOff)
                || (kind == FamilyNews.Photos && !l.Contact.PhotoEmailsOff))
            .Select(l => new { l.ChildId, l.Contact.Email, Language = l.Contact.User == null ? null : l.Contact.User.Language })
            .ToListAsync(cancellationToken))
        .ToLookup(l => l.ChildId, l => new FamilyRecipient(l.Email!.Trim(), l.Language));

    /// <summary>The email: the day's entries, each with its time, and the link to the report on the family's page.</summary>
    public static EmailMessage Email(
        string to, string childName, string centreName, DateOnly date, IReadOnlyList<ReportEntryRecord> report, TimeZoneInfo zone, string? link)
    {
        var lines = new List<string>
        {
            Words.Of("Here is {0}'s day at {1} on {2}.", childName, centreName, Dates.Format(date, "dddd, MMMM d, yyyy")),
            "",
        };
        lines.AddRange(report.Select(e => Words.Of("{0}: {1}", ReportWords.Time(e.ShownAtUtc, zone), ReportWords.Describe(e, zone))));
        lines.Add("");
        lines.Add(link is null
            ? Words.Of("You can also read it in Alaga, under My children.")
            : Words.Of("You can also read it in Alaga:"));
        return new EmailMessage(to, Subject(childName, date), string.Join("\n", lines), link);
    }

    private static string Subject(string childName, DateOnly date) =>
        Words.Of("{0}'s daily report for {1}", childName, Dates.Format(date, "dddd, MMMM d"));
}

/// <summary>A guardian an email goes to, and the language they chose (Milestone 4.4): null for none, so English.</summary>
public sealed record FamilyRecipient(string Email, string? Language)
{
    /// <summary>One per address: an address shared by two guardians gets one email, in the first one's language.</summary>
    public static List<FamilyRecipient> Distinct(IEnumerable<FamilyRecipient> recipients) =>
        recipients.DistinctBy(r => r.Email, StringComparer.OrdinalIgnoreCase).ToList();
}

/// <summary>
/// What a family hears about, for their settings: by email (Milestone 1.5, task 3) and as a notification
/// on their phone (gaps in the plan, task 4).
/// </summary>
public enum FamilyNews
{
    DailyReport,

    /// <summary>Always sent: what to bring tomorrow can't wait for the page.</summary>
    SupplyAlert,

    Message,

    Announcement,

    Photos,

    /// <summary>Always sent: the family is told of an incident and asked to sign the report (Milestone 1.6, task 2).</summary>
    Incident,

    /// <summary>Always sent, to whoever pays: an invoice, or that one is cancelled (Alberta plan, tasks 14 and 16).</summary>
    Invoice,

    /// <summary>Always sent, to the parent who named someone to pick their child up: if it wasn't them, they learn of it.</summary>
    Pickup,

    /// <summary>Always sent: an outing to say yes or no to, or that one is called off. Without an answer the child stays behind (gaps in the plan, task 5).</summary>
    Outing,

    /// <summary>Always sent: a child's plan for a severe allergy or a medical need to read and agree to, or that it ended (gaps in the plan, task 6).</summary>
    IndividualPlan,

    /// <summary>Always sent: a day the centre is closed or closes early, or the schools are, or that it isn't so after all (gaps in the plan, task 7).</summary>
    Closing,

    /// <summary>Always sent, to the parent who raised a concern: the centre answered it (gaps in the plan, task 11).</summary>
    Concern,
}
