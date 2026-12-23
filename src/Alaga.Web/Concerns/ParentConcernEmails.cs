using Alaga.Ratios;
using Alaga.Ratios.Localization;
using Alaga.Web.Email;

namespace Alaga.Web.Concerns;

/// <summary>
/// The emails about a parent's concern (gaps in the plan, task 11), in the reader's language. None says who
/// raised it, about which child, or what anybody wrote: that is on the page, behind the reader's sign-in.
/// </summary>
public static class ParentConcernEmails
{
    /// <summary>To whoever is to answer.</summary>
    /// <param name="wroteBack">Whether the parent wrote back about one they raised before.</param>
    public static EmailMessage ToOffice(string to, string centreName, DateOnly answerDueOn, bool ownerOnly, bool wroteBack, string? link)
    {
        var lines = new List<string>
        {
            wroteBack
                ? Words.Of("A parent at {0} wrote back about a concern they had raised.", centreName)
                : Words.Of("A parent at {0} raised a concern. Your policy gives them a first answer by {1}.", centreName, Dates.Format(answerDueOn, "dddd, MMMM d")),
        };
        if (ownerOnly)
        {
            lines.Add(Words.Of("The parent asked that only the owner reads it, so the centre's directors don't see it."));
        }
        lines.Add("");
        lines.Add(link is null ? Words.Of("You can read it in Alaga, under Concerns.") : Words.Of("Read it in Alaga:"));
        return new EmailMessage(
            to, wroteBack ? Words.Of("A parent wrote back about a concern: {0}", centreName) : Words.Of("A parent raised a concern: {0}", centreName),
            string.Join("\n", lines), link);
    }

    /// <summary>What the notification on their phone says too, under the centre's name.</summary>
    public static string Subject() => Words.Of("There is an answer to the concern you raised");

    public static EmailMessage ToParent(string to, string centreName, string? link) => new(to, Subject(), string.Join("\n",
    [
        Words.Of("{0} answered the concern you raised.", centreName),
        Words.Of("If it isn't settled for you, you can write back there."),
        "",
        link is null ? Words.Of("You can read it in Alaga, under My children.") : Words.Of("Read it in Alaga:"),
    ]), link);
}
