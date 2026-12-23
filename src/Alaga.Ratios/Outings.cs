using Alaga.Ratios.Localization;

namespace Alaga.Ratios;

/// <summary>How often children go to a place away from the centre.</summary>
public enum OutingKind
{
    /// <summary>Once: a day at the zoo. Each needs its own consent.</summary>
    OneDay,

    /// <summary>A place they go to regularly, such as a playground nearby: one consent is good for a year.</summary>
    Regular,
}

/// <summary>
/// An outing as a director writes it, which is what a parent signs (gaps in the plan, task 5).
/// </summary>
/// <param name="Day">The day of one on one day, in the centre's calendar; null for a regular one.</param>
/// <param name="LeavesAt">When they leave that day, in the centre's time.</param>
/// <param name="BackAt">When they are back that day.</param>
/// <param name="HowOften">For a regular one, how often they go and for how long: "Most mornings, for about an hour".</param>
/// <param name="Contact">How a parent reaches the centre's staff while they are out.</param>
/// <param name="Note">What else a parent should know, such as what to bring.</param>
public sealed record OutingPlan(
    OutingKind Kind, string Place, string Activity, DateOnly? Day, TimeOnly? LeavesAt, TimeOnly? BackAt, string? HowOften,
    string Transportation, string Supervision, string Contact, string? Note = null)
{
    /// <summary>Whether it is over: its day has passed. A regular one goes on until a director ends it.</summary>
    public bool IsOver(DateOnly today) => Day < today;
}

/// <summary>What a child's family said about an outing.</summary>
/// <param name="MayGo">True when the child may go along; false when they stay at the centre.</param>
/// <param name="SignedOn">The day they signed, in the centre's calendar.</param>
/// <param name="RecordedAtUtc">When it reached Alaga: at once in the app, later for a form on paper.</param>
/// <param name="SignedBy">The name they signed with.</param>
/// <param name="Relationship">Who they are to the child, when they signed in the app: "Mother".</param>
/// <param name="RecordedBy">Who typed in a form signed on paper; null when the parent signed in the app.</param>
public sealed record OutingAnswer(
    bool MayGo, DateOnly SignedOn, DateTimeOffset RecordedAtUtc, string SignedBy, string? Relationship = null, string? RecordedBy = null);

/// <summary>Where a child stands with an outing on a day.</summary>
public enum OutingStanding
{
    /// <summary>Nobody answered yet, so the child stays at the centre.</summary>
    NoAnswer,

    /// <summary>A parent's consent stands: the child may go.</summary>
    MayGo,

    /// <summary>A parent said no, or took their consent back.</summary>
    Stays,

    /// <summary>The year of a consent to a regular outing is over: it has to be signed again.</summary>
    Ended,
}

/// <summary>
/// Consents to outings (gaps in the plan, task 5).
/// </summary>
/// <remarks>
/// Alberta: a child may be taken to an activity off the premises only if the parent was advised of it,
/// "including the transportation, contact information and supervision arrangements," and consented to it
/// in writing before, and hasn't taken that back (Alta. Reg. 143/2008, Schedule 1, s. 4(1), read on
/// December 23, 2026 in the copy a daycare posts, current to September 30, 2025). A consent has the
/// child's name, what they do, how long it takes, the transportation, the supervision, how to reach the
/// program, and the parent's name, signature and date (Child care licensing handbook, facility-based
/// programs, "Written consent of parent or guardian"). Since February 1, 2021 one consent a year is
/// enough for places a program goes to regularly, unless the parent takes it back or anything about the
/// outing changes ("Changes in child care," February 2021).
/// Ontario: O. Reg. 137/15 asks for information about activities off the premises in the parent handbook
/// (s. 45(1)(a)(iv)) and names no consent for them (read on ontario.ca on December 23, 2026). So a year
/// is what Alaga uses there too, not a rule.
/// </remarks>
public static class OutingRules
{
    public const int MaxPlaceLength = 200;

    public const int MaxActivityLength = 1000;

    public const int MaxHowOftenLength = 200;

    public const int MaxTransportationLength = 500;

    public const int MaxSupervisionLength = 500;

    public const int MaxContactLength = 200;

    public const int MaxNoteLength = 1000;

    public const int MaxNameLength = 200;

    /// <summary>How long before the year of a consent is over it can be signed again.</summary>
    public const int RenewWithinDays = 30;

    /// <summary>A copy without blanks around the words, and without what belongs to the other kind.</summary>
    public static OutingPlan Tidy(OutingPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var once = plan.Kind == OutingKind.OneDay;
        return plan with
        {
            Place = plan.Place?.Trim() ?? "",
            Activity = plan.Activity?.Trim() ?? "",
            Day = once ? plan.Day : null,
            LeavesAt = once ? plan.LeavesAt : null,
            BackAt = once ? plan.BackAt : null,
            HowOften = once ? null : TextOrNull(plan.HowOften),
            Transportation = plan.Transportation?.Trim() ?? "",
            Supervision = plan.Supervision?.Trim() ?? "",
            Contact = plan.Contact?.Trim() ?? "",
            Note = TextOrNull(plan.Note),
        };
    }

    /// <summary>What is missing or wrong in a tidied plan, in words for the director, or null.</summary>
    /// <param name="now">The time now at the centre.</param>
    public static string? Check(OutingPlan plan, DateTime now)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (plan.Place.Length == 0)
        {
            return Words.Of("Say where the children go.");
        }
        if (plan.Activity.Length == 0)
        {
            return Words.Of("Say what they do there.");
        }
        if (plan.Kind == OutingKind.OneDay)
        {
            if (plan.Day is not { } day)
            {
                return Words.Of("Choose the day.");
            }
            if (plan.LeavesAt is not { } leaves || plan.BackAt is not { } back)
            {
                return Words.Of("Say when they leave and when they are back.");
            }
            if (back <= leaves)
            {
                return Words.Of("They have to be back after they leave, on the same day.");
            }
            if (day.ToDateTime(leaves) <= now)
            {
                return Words.Of("That time has passed. A parent has to agree before the children leave.");
            }
            if (day > DateOnly.FromDateTime(now).AddYears(1))
            {
                return Words.Of("That's more than a year away. Choose a day within the next year.");
            }
        }
        else if (plan.HowOften is null)
        {
            return Words.Of("Say how often they go, and for how long.");
        }
        if (plan.Transportation.Length == 0)
        {
            return Words.Of("Say how they get there.");
        }
        if (plan.Supervision.Length == 0)
        {
            return Words.Of("Say who watches the children.");
        }
        if (plan.Contact.Length == 0)
        {
            return Words.Of("Say how parents reach you while you are out.");
        }
        return plan.Place.Length > MaxPlaceLength || plan.Activity.Length > MaxActivityLength || plan.HowOften?.Length > MaxHowOftenLength
            || plan.Transportation.Length > MaxTransportationLength || plan.Supervision.Length > MaxSupervisionLength
            || plan.Contact.Length > MaxContactLength || plan.Note?.Length > MaxNoteLength
            ? Words.Of("Something you wrote is too long. Shorten it.")
            : null;
    }

    /// <summary>What a family said last: the answer signed latest, and of two on one day the one that came later.</summary>
    public static OutingAnswer? Latest(IEnumerable<OutingAnswer> answers) =>
        answers.OrderByDescending(a => a.SignedOn).ThenByDescending(a => a.RecordedAtUtc).FirstOrDefault();

    /// <summary>Where a child stands on a day, by the family's latest answer.</summary>
    public static OutingStanding StandingOn(OutingKind kind, OutingAnswer? latest, DateOnly day) => latest switch
    {
        null => OutingStanding.NoAnswer,
        { MayGo: false } => OutingStanding.Stays,
        _ when kind == OutingKind.Regular && day > LastDay(latest.SignedOn) => OutingStanding.Ended,
        _ => OutingStanding.MayGo,
    };

    /// <summary>The last day a consent to a regular outing is good for: a year from the day it was signed.</summary>
    public static DateOnly LastDay(DateOnly signedOn) => signedOn.AddYears(1).AddDays(-1);

    /// <summary>The day a consent ends, when that is soon enough to sign it again; otherwise null.</summary>
    public static DateOnly? EndsSoon(OutingKind kind, OutingAnswer? latest, DateOnly today) =>
        kind == OutingKind.Regular && StandingOn(kind, latest, today) == OutingStanding.MayGo
        && LastDay(latest!.SignedOn) is var last && last <= today.AddDays(RenewWithinDays)
            ? last
            : null;

    /// <summary>Whether a child of a room that goes is asked about: one who starts at the centre after that day isn't there yet.</summary>
    /// <param name="startsOn">The child's first day, when the centre knows it.</param>
    public static bool IsThere(OutingPlan plan, DateOnly? startsOn)
    {
        ArgumentNullException.ThrowIfNull(plan);
        return plan.Day is not { } day || startsOn is not { } start || start <= day;
    }

    /// <summary>Whether a parent can still answer: a consent has to come before the children leave.</summary>
    /// <param name="now">The time now at the centre.</param>
    public static bool TakesAnswers(OutingPlan plan, DateTime now)
    {
        ArgumentNullException.ThrowIfNull(plan);
        return plan.Day is not { } day || plan.LeavesAt is not { } leaves || now < day.ToDateTime(leaves);
    }

    private static string? TextOrNull(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}

/// <summary>Outings in words: the same on the tablet, in the office, on a family's page, in emails and on paper.</summary>
public static class OutingWords
{
    /// <summary>"Calgary Zoo, Tuesday, January 5", or the place alone for a regular one.</summary>
    public static string Title(OutingPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        return plan.Day is { } day ? Words.Of("{0}, {1}", plan.Place, Dates.Format(day, "dddd, MMMM d")) : plan.Place;
    }

    /// <summary>"Calgary Zoo, 9:30 AM to 2:00 PM", where the day is said already, as in a calendar.</summary>
    public static string PlaceAndTimes(OutingPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        return plan is { LeavesAt: { } leaves, BackAt: { } back }
            ? Words.Of("{0}, {1} to {2}", plan.Place, Dates.Format(leaves, "h:mm tt"), Dates.Format(back, "h:mm tt"))
            : plan.Place;
    }

    /// <summary>"Tuesday, January 5, 2027, 9:30 AM to 2:00 PM", or how often they go.</summary>
    public static string When(OutingPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        return plan is { Day: { } day, LeavesAt: { } leaves, BackAt: { } back }
            ? Words.Of("{0}, {1} to {2}", Dates.Format(day, "dddd, MMMM d, yyyy"), Dates.Format(leaves, "h:mm tt"), Dates.Format(back, "h:mm tt"))
            : plan.HowOften ?? "";
    }

    /// <summary>Everything a parent signs, each part with its heading.</summary>
    public static IReadOnlyList<(string Heading, string Text)> Parts(OutingPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var parts = new List<(string, string)>
        {
            (Words.Of("Where"), plan.Place),
            (plan.Kind == OutingKind.OneDay ? Words.Of("When") : Words.Of("How often"), When(plan)),
            (Words.Of("What they do"), plan.Activity),
            (Words.Of("How they get there"), plan.Transportation),
            (Words.Of("Who watches them"), plan.Supervision),
            (Words.Of("How to reach staff"), plan.Contact),
        };
        if (plan.Note is { } note)
        {
            parts.Add((Words.Of("Good to know"), note));
        }
        return parts;
    }

    /// <summary>Where a child stands with an outing on a day.</summary>
    public static string Standing(OutingKind kind, OutingAnswer? latest, DateOnly day) => OutingRules.StandingOn(kind, latest, day) switch
    {
        OutingStanding.MayGo => Words.Of("May go"),
        OutingStanding.Stays => Words.Of("Stays at the centre"),
        OutingStanding.Ended => Words.Of("Consent ended on {0}", Dates.Format(OutingRules.LastDay(latest!.SignedOn), "MMMM d, yyyy")),
        _ => Words.Of("No answer yet"),
    };

    /// <summary>Who signed, how and when: "Ana Santos (Mother), in the app on January 4, 2027".</summary>
    public static string Signed(OutingAnswer answer)
    {
        ArgumentNullException.ThrowIfNull(answer);
        var who = answer.Relationship is { } relationship ? $"{answer.SignedBy} ({relationship})" : answer.SignedBy;
        var on = Dates.Format(answer.SignedOn, "MMMM d, yyyy");
        return answer.RecordedBy is { } by
            ? Words.Of("{0}, on paper on {1} (typed in by {2})", who, on, by)
            : Words.Of("{0}, in the app on {1}", who, on);
    }
}
