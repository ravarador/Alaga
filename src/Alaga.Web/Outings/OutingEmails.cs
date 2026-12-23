using Alaga.Data;
using Alaga.Data.Entities;
using Alaga.Ratios;
using Alaga.Ratios.Localization;
using Alaga.Web.Attendance;
using Alaga.Web.Email;
using Alaga.Web.Localization;
using Alaga.Web.Push;
using Alaga.Web.Reports;

namespace Alaga.Web.Outings;

/// <summary>Why a family hears about an outing.</summary>
public enum OutingNews
{
    /// <summary>It is planned, and the family is asked.</summary>
    Ask,

    /// <summary>It takes the place of one they were asked about before, so they are asked again.</summary>
    Changed,

    /// <summary>The centre still waits for their answer, or for a new one.</summary>
    Reminder,

    /// <summary>Their child isn't going after all.</summary>
    CalledOff,
}

/// <summary>
/// Tells families about an outing (gaps in the plan, task 5), whatever they turned off: without their
/// answer their child stays behind. One email for each child, because each child's consent is their own,
/// to every guardian who may see the child's records (<see cref="ReportSending"/>), and a notification.
/// </summary>
public static class OutingEmails
{
    /// <param name="before">For one that changed, what the family was asked about before.</param>
    /// <param name="awaited">For a reminder, where each child stands.</param>
    public static async Task<OutingSent> SendAsync(
        AlagaDbContext db, IEmailSender email, FamilyPushQueue? toFamilies, Centre centre, OutingPlan plan, Guid outingId, IReadOnlyList<Child> children,
        OutingNews news, string? linkBase, OutingPlan? before = null, IReadOnlyDictionary<Guid, OutingChildRow>? awaited = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(email);
        ArgumentNullException.ThrowIfNull(centre);
        ArgumentNullException.ThrowIfNull(children);
        var guardians = await ReportSending.FamilyEmailsAsync(db, children.Select(c => c.Id).ToList(), FamilyNews.Outing, cancellationToken);
        var sent = 0;
        var problems = new List<string>();
        foreach (var child in children)
        {
            var name = AttendanceNoticeService.GoesBy(child);
            toFamilies?.Enqueue(FamilyPush.About(centre.OrganisationId, FamilyNews.Outing, child.Id, () => new FamilyNote(
                centre.Name, Subject(name, plan, news), OutingService.FamilyPathOf(child.Id), $"outing-{outingId:N}-{child.Id:N}")));
            var link = linkBase is null ? null : linkBase.TrimEnd('/') + OutingService.FamilyPathOf(child.Id);
            foreach (var to in FamilyRecipient.Distinct(guardians[child.Id]))
            {
                try
                {
                    await email.SendAsync(
                        Languages.In(to.Language, () => Email(to.Email, name, centre.Name, plan, news, link, before, awaited?.GetValueOrDefault(child.Id))), cancellationToken);
                    sent++;
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    // One bad address or a mail server hiccup mustn't stop the other families' emails.
                    problems.Add(Words.Of("The email to {0} didn't go out.", to.Email));
                }
            }
        }
        return new OutingSent(children.Count, sent, problems);
    }

    public static string Subject(string childName, OutingPlan plan, OutingNews news) => news == OutingNews.CalledOff
        ? Words.Of("Outing called off for {0}: {1}", childName, OutingWords.Title(plan))
        : Words.Of("Outing for {0}: {1}. Please answer.", childName, OutingWords.Title(plan));

    public static EmailMessage Email(
        string to, string childName, string centreName, OutingPlan plan, OutingNews news, string? link, OutingPlan? before = null, OutingChildRow? awaited = null)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var parts = OutingWords.Parts(plan).Select(p => Words.Of("{0}: {1}", p.Heading, p.Text));
        if (news == OutingNews.CalledOff)
        {
            return new EmailMessage(to, Subject(childName, plan, news), string.Join("\n",
            [
                Words.Of("{0} isn't going on this outing with {1} after all. There's nothing you need to do.", childName, centreName),
                "",
                // Where and when are enough to know which one.
                .. parts.Take(2),
            ]));
        }
        var lines = new List<string>
        {
            (news, awaited) switch
            {
                (OutingNews.Reminder, { EndsSoon: { } last }) =>
                    Words.Of("Your consent to this outing for {0} is good until {1}. Please sign it again before then.", childName, Dates.Format(last, "MMMM d, yyyy")),
                (OutingNews.Reminder, { Standing: OutingStanding.Ended }) =>
                    Words.Of("Your consent to this outing for {0} was good for a year, and the year is over. Please sign it again.", childName),
                (OutingNews.Reminder, _) => Words.Of("{0} still needs your answer about this outing for {1}.", centreName, childName),
                _ when plan.Kind == OutingKind.Regular =>
                    Words.Of("{0} would like to take {1} here regularly. Please say whether {1} may go. Your consent is good for a year, and you can take it back at any time.", centreName, childName),
                _ => Words.Of("{0} plans an outing for {1}. Please say whether {1} may go, before the children leave.", centreName, childName),
            },
        };
        if (before is not null)
        {
            lines.Add(Words.Of("It takes the place of one you were asked about before ({0}), so please answer again, whatever you said then.", OutingWords.Title(before)));
        }
        lines.AddRange(["", .. parts, "", Words.Of("A child whose family hasn't said yes stays at the centre."), "",
            link is null ? Words.Of("You can answer in Alaga, under My children.") : Words.Of("Answer in Alaga:")]);
        return new EmailMessage(to, Subject(childName, plan, news), string.Join("\n", lines), link);
    }
}
