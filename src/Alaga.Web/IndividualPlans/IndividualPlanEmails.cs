using Alaga.Data;
using Alaga.Data.Entities;
using Alaga.Ratios.Localization;
using Alaga.Web.Attendance;
using Alaga.Web.Email;
using Alaga.Web.Localization;
using Alaga.Web.Push;
using Alaga.Web.Reports;

namespace Alaga.Web.IndividualPlans;

/// <summary>Why a family hears about their child's plan.</summary>
public enum PlanNews
{
    /// <summary>It is written, and the parent is asked to read it and agree.</summary>
    Written,

    /// <summary>Another took its place, so they are asked again.</summary>
    Changed,

    /// <summary>The centre still waits for them.</summary>
    Reminder,

    /// <summary>It is about a year since a parent agreed to it.</summary>
    Yearly,

    /// <summary>The child has no plan any more.</summary>
    Ended,
}

/// <summary>
/// Tells a family about their child's individualized plan (gaps in the plan, task 6), whatever they turned
/// off: a plan nobody agreed to isn't finished. It goes to every guardian who may see the child's records
/// (<see cref="ReportSending"/>), by email and as a notification. Neither says what the child has: that is
/// for the page, behind the parent's sign-in.
/// </summary>
public static class IndividualPlanEmails
{
    public static async Task<PlanSent> SendAsync(
        AlagaDbContext db, IEmailSender email, FamilyPushQueue? toFamilies, Child child, PlanNews news, string? linkBase, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(email);
        ArgumentNullException.ThrowIfNull(child);
        var name = AttendanceNoticeService.GoesBy(child);
        var path = IndividualPlanService.FamilyPathOf(child.Id);
        toFamilies?.Enqueue(FamilyPush.About(child.OrganisationId, FamilyNews.IndividualPlan, child.Id, () => new FamilyNote(
            child.Centre.Name, Subject(name, news), path, $"plan-{child.Id:N}")));
        var link = linkBase is null ? null : linkBase.TrimEnd('/') + path;
        var sent = 0;
        var problems = new List<string>();
        foreach (var to in FamilyRecipient.Distinct((await ReportSending.FamilyEmailsAsync(db, [child.Id], FamilyNews.IndividualPlan, cancellationToken))[child.Id]))
        {
            try
            {
                await email.SendAsync(Languages.In(to.Language, () => Email(to.Email, name, child.Centre.Name, news, link)), cancellationToken);
                sent++;
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                // One bad address or a mail server hiccup mustn't stop the other parent's email.
                problems.Add(Words.Of("The email to {0} didn't go out.", to.Email));
            }
        }
        return new PlanSent(sent, problems);
    }

    public static string Subject(string childName, PlanNews news) => news == PlanNews.Ended
        ? Words.Of("{0}'s individualized plan has ended", childName)
        : Words.Of("Please read {0}'s individualized plan", childName);

    public static EmailMessage Email(string to, string childName, string centreName, PlanNews news, string? link)
    {
        if (news == PlanNews.Ended)
        {
            return new EmailMessage(to, Subject(childName, news), string.Join("\n",
            [
                Words.Of("{0} has ended {1}'s individualized plan, so staff don't follow one for {1} any more.", centreName, childName),
                Words.Of("If {0} still needs one, please tell the centre before the next visit.", childName),
            ]));
        }
        return new EmailMessage(to, Subject(childName, news), string.Join("\n",
        [
            news switch
            {
                PlanNews.Changed => Words.Of("{0} has changed {1}'s individualized plan. Please read it as it is now, and agree to it again.", centreName, childName),
                PlanNews.Reminder => Words.Of("{0} still needs a parent to read {1}'s individualized plan and agree to it.", centreName, childName),
                PlanNews.Yearly => Words.Of("It is about a year since a parent agreed to {1}'s individualized plan. {0} asks you to go through it again, and to agree if it is still right.", centreName, childName),
                _ => Words.Of("{0} has written an individualized plan for {1}: what staff watch for, and what they do. Please read it and agree to it.", centreName, childName),
            },
            Words.Of("If something in it isn't right, tell the centre before you agree."),
            "",
            link is null ? Words.Of("You can read it in Alaga, under My children.") : Words.Of("Read it in Alaga:"),
        ]), link);
    }
}
