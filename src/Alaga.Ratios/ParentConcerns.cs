using Alaga.Ratios.Localization;

namespace Alaga.Ratios;

/// <summary>How a parent brought a concern, or how the centre answered it. Stored by name.</summary>
public enum ConcernWay
{
    /// <summary>On the parent's own page in Alaga.</summary>
    InAlaga,

    InPerson,

    ByPhone,

    /// <summary>By email or in a letter.</summary>
    InWriting,
}

/// <summary>What was added to a concern after a parent raised it. Stored by name.</summary>
public enum ConcernEntryKind
{
    /// <summary>What the centre did about it, for the office alone.</summary>
    Step,

    /// <summary>What the parent was told.</summary>
    Answer,

    /// <summary>What the parent wrote back on their own page.</summary>
    Reply,

    /// <summary>The centre is done with it.</summary>
    Closed,

    /// <summary>The centre takes it up again.</summary>
    Reopened,

    /// <summary>The office wrote it down by mistake.</summary>
    TakenBack,
}

/// <summary>Where a concern stands.</summary>
public enum ConcernStanding
{
    /// <summary>Nobody has answered the parent yet.</summary>
    NoAnswer,

    /// <summary>The parent wrote back after the last answer.</summary>
    WroteBack,

    /// <summary>The parent has an answer, and the centre isn't done with it.</summary>
    Answered,

    Closed,

    TakenBack,
}

/// <summary>Something added to a concern.</summary>
/// <param name="Way">How an answer was given; null for anything else.</param>
/// <param name="On">The day it happened, at the centre: an answer at pickup may be written down the next morning.</param>
/// <param name="ByName">Who added it.</param>
public sealed record ConcernEntryRecord(ConcernEntryKind Kind, string? Text, ConcernWay? Way, DateOnly On, DateTimeOffset RecordedAt, string ByName);

/// <summary>
/// The log of parents' issues and concerns (gaps in the plan, task 11).
/// <para>
/// Ontario (O. Reg. 137/15, s. 45.1, read on ontario.ca on December 23, 2026): a licensee has written
/// policies and procedures on how it addresses parents' issues and concerns. They set out the steps a
/// parent follows, the steps the licensee and its employees follow, and when a first response is given;
/// s. 45(1)(a.2) puts a copy of them in the parent handbook. The regulation asks for no log: this is how a
/// centre shows that it does what its policy says. Alberta's licensing handbook (September 2025) says
/// nothing of either.
/// </para>
/// </summary>
public static class ParentConcernRules
{
    public const int MaxTextLength = 4000;

    public const int MaxNameLength = 200;

    /// <summary>
    /// Business days to a first answer until a centre says what its own policy has. The regulation leaves
    /// the number to the centre; two is what several Ontario policies say, such as the Region of Waterloo's
    /// (May 2025).
    /// </summary>
    public const int DefaultAnswerDays = 2;

    public const int MaxAnswerDays = 10;

    /// <summary>How long ago a concern written down now may have been raised, so that a mistyped year shows.</summary>
    public const int MaxDaysAgo = 366;

    /// <summary>
    /// The day by which the parent has a first answer: so many business days after the day they raised it.
    /// Weekends, and days the whole centre is closed, don't count.
    /// </summary>
    public static DateOnly AnswerDue(DateOnly raisedOn, int answerDays, CentreCalendar calendar)
    {
        ArgumentNullException.ThrowIfNull(calendar);
        var day = raisedOn;
        // A calendar that is closed for good mustn't keep this going.
        var last = raisedOn.AddDays(DaysLookedAt);
        for (var left = answerDays; left > 0 && day < last;)
        {
            day = day.AddDays(1);
            if (day.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday) && !calendar.IsClosed(day))
            {
                left--;
            }
        }
        return day;
    }

    /// <summary>How far ahead of the day a concern is raised <see cref="AnswerDue"/> looks: past the longest summer closing.</summary>
    public const int DaysLookedAt = 90;

    /// <summary>Where a concern stands after all that was added to it, in the order it was.</summary>
    public static ConcernStanding Standing(IEnumerable<ConcernEntryKind> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var (standing, isAnswered) = (ConcernStanding.NoAnswer, false);
        foreach (var kind in entries)
        {
            (standing, isAnswered) = kind switch
            {
                ConcernEntryKind.Answer => (ConcernStanding.Answered, true),
                ConcernEntryKind.Closed => (ConcernStanding.Closed, isAnswered),
                // A parent may add something before anyone has answered: they still wait for the first answer.
                ConcernEntryKind.Reply => (isAnswered ? ConcernStanding.WroteBack : ConcernStanding.NoAnswer, isAnswered),
                ConcernEntryKind.Reopened => (isAnswered ? ConcernStanding.Answered : ConcernStanding.NoAnswer, isAnswered),
                ConcernEntryKind.TakenBack => (ConcernStanding.TakenBack, isAnswered),
                _ => (standing, isAnswered),
            };
            if (standing == ConcernStanding.TakenBack)
            {
                break;
            }
        }
        return standing;
    }

    /// <summary>Whether the centre still has something to do about it.</summary>
    public static bool IsOpen(ConcernStanding standing) => standing is ConcernStanding.NoAnswer or ConcernStanding.WroteBack or ConcernStanding.Answered;

    /// <summary>Whether the parent waits for an answer.</summary>
    public static bool AwaitsAnswer(ConcernStanding standing) => standing is ConcernStanding.NoAnswer or ConcernStanding.WroteBack;

    /// <summary>Whether the day for a first answer went by without one.</summary>
    public static bool IsLate(ConcernStanding standing, DateOnly answerDueOn, DateOnly today) => standing == ConcernStanding.NoAnswer && today > answerDueOn;

    /// <summary>Text as typed, without the spaces around it; null when nothing is left.</summary>
    public static string? Tidy(string? text) => text?.Trim() is { Length: > 0 } left ? left : null;

    /// <summary>What is wrong with something typed, or null.</summary>
    /// <param name="ifEmpty">What to say when there is nothing.</param>
    public static string? CheckText(string? text, string ifEmpty) => Tidy(text) switch
    {
        null => ifEmpty,
        { Length: > MaxTextLength } => Words.Of("Keep it to {0} characters.", MaxTextLength),
        _ => null,
    };

    /// <summary>What is wrong with the day something happened, or null.</summary>
    /// <param name="notBefore">The first day it can have been, such as the day the parent raised it.</param>
    public static string? CheckDay(DateOnly? day, DateOnly notBefore, DateOnly today) => day switch
    {
        null => Words.Of("Choose the day."),
        { } on when on > today => Words.Of("The day can't be after today."),
        { } on when on < notBefore => Words.Of("The day can't be before {0}.", Dates.Format(notBefore, "MMMM d, yyyy")),
        _ => null,
    };

    /// <summary>What is wrong with the number of business days, or null.</summary>
    public static string? CheckAnswerDays(int days) =>
        days is < 1 or > MaxAnswerDays ? Words.Of("Choose from 1 to {0} business days.", MaxAnswerDays) : null;
}

/// <summary>The words about parents' concerns, the same wherever they show.</summary>
public static class ParentConcernWords
{
    /// <summary>How a parent brought it: "In person".</summary>
    public static string Way(ConcernWay way) => way switch
    {
        ConcernWay.InAlaga => Words.Of("[a concern] On their page"),
        ConcernWay.InPerson => Words.Of("[a concern] In person"),
        ConcernWay.ByPhone => Words.Of("[a concern] By phone"),
        _ => Words.Of("[a concern] By email or letter"),
    };

    /// <summary>What was added to a concern: "Answer, by phone".</summary>
    public static string Entry(ConcernEntryKind kind, ConcernWay? way) => (kind, way) switch
    {
        (ConcernEntryKind.Answer, ConcernWay.InAlaga) => Words.Of("[a concern] Answer, on their page"),
        (ConcernEntryKind.Answer, ConcernWay.InPerson) => Words.Of("[a concern] Answer, in person"),
        (ConcernEntryKind.Answer, ConcernWay.ByPhone) => Words.Of("[a concern] Answer, by phone"),
        (ConcernEntryKind.Answer, _) => Words.Of("[a concern] Answer, by email or letter"),
        (ConcernEntryKind.Step, _) => Words.Of("[a concern] What was done"),
        (ConcernEntryKind.Reply, _) => Words.Of("[a concern] The parent wrote back"),
        (ConcernEntryKind.Closed, _) => Words.Of("[a concern] Closed"),
        (ConcernEntryKind.Reopened, _) => Words.Of("[a concern] Opened again"),
        _ => Words.Of("[a concern] Taken back: written down by mistake"),
    };

    /// <summary>For the office: "No answer yet. The first one is due by Tuesday, January 5."</summary>
    /// <param name="entries">In the order they were added.</param>
    public static string Standing(ConcernStanding standing, IReadOnlyList<ConcernEntryRecord> entries, DateOnly answerDueOn, DateOnly today) => standing switch
    {
        ConcernStanding.NoAnswer => today > answerDueOn
            ? Words.Of("No answer yet. The first one was due by {0}.", CalendarWords.DayOf(answerDueOn, today))
            : Words.Of("No answer yet. The first one is due by {0}.", CalendarWords.DayOf(answerDueOn, today)),
        ConcernStanding.WroteBack => Words.Of("The parent wrote back on {0}.", LastDay(entries, ConcernEntryKind.Reply, today)),
        ConcernStanding.Answered => Words.Of("Answered on {0}, and still open.", LastDay(entries, ConcernEntryKind.Answer, today)),
        ConcernStanding.Closed => Words.Of("Closed on {0}.", LastDay(entries, ConcernEntryKind.Closed, today)),
        _ => Words.Of("Taken back on {0}: it was written down by mistake.", LastDay(entries, ConcernEntryKind.TakenBack, today)),
    };

    /// <summary>For the parent who raised it.</summary>
    public static string ForParent(ConcernStanding standing, IReadOnlyList<ConcernEntryRecord> entries, DateOnly answerDueOn, DateOnly today) => standing switch
    {
        ConcernStanding.NoAnswer => today > answerDueOn
            ? Words.Of("You were to have a first answer by {0}. If you haven't heard from the centre, call it.", CalendarWords.DayOf(answerDueOn, today))
            : Words.Of("The centre gives you a first answer by {0}.", CalendarWords.DayOf(answerDueOn, today)),
        ConcernStanding.WroteBack => Words.Of("The centre has what you wrote back."),
        ConcernStanding.Answered => Words.Of("The centre answered you."),
        _ => Words.Of("The centre closed this on {0}. If it isn't settled for you, write back and it opens again.", LastDay(entries, ConcernEntryKind.Closed, today)),
    };

    /// <summary>What a parent reads of an answer they were given somewhere else than on their page.</summary>
    public static string AnsweredElsewhere(ConcernWay way) => way switch
    {
        ConcernWay.InPerson => Words.Of("The centre spoke with you about this in person."),
        ConcernWay.ByPhone => Words.Of("The centre spoke with you about this by phone."),
        _ => Words.Of("The centre answered you by email or letter."),
    };

    private static string LastDay(IReadOnlyList<ConcernEntryRecord> entries, ConcernEntryKind kind, DateOnly today) =>
        CalendarWords.DayOf(entries.Last(e => e.Kind == kind).On, today);
}
