using Alaga.Ratios.Localization;

namespace Alaga.Ratios;

/// <summary>
/// What a family said about their child's coming or going, or what staff did to find out (gaps in the
/// plan, task 2). Stored by name.
/// </summary>
public enum AttendanceNoticeKind
{
    /// <summary>The child doesn't come, from one day to another.</summary>
    Away,

    /// <summary>The child comes that day at about a time, later than usual.</summary>
    Late,

    /// <summary>That day the child goes home with someone the parent names, or at about a time, or both.</summary>
    Pickup,

    /// <summary>Staff tried to reach the family, and nobody answered.</summary>
    NoAnswer,
}

/// <summary>Why a child is away. Stored by name.</summary>
public enum AwayReason
{
    Sick,
    Vacation,
    Other,
}

/// <summary>How a family's word reached the centre. Stored by name.</summary>
public enum HeardBy
{
    /// <summary>A guardian wrote it on their own page.</summary>
    FamilyPage,

    Phone,

    InPerson,

    /// <summary>A text message, an email, or a message in Alaga.</summary>
    Message,
}

/// <summary>Someone a parent names to pick their child up on one day, who isn't on the pickup list.</summary>
/// <param name="Relationship">Who they are to the child, for example "Aunt" or "Neighbour".</param>
public sealed record NamedPerson(string Name, string Relationship, string? Phone = null);

/// <summary>A visit a child usually makes on a day, in the centre's local time.</summary>
public sealed record DayVisit(TimeOnly From, TimeOnly Until);

/// <summary>
/// One thing said about a child's coming or going, as a screen sends it and as the screens show it. The
/// device makes <paramref name="Id"/> and keeps it while it retries, so sending twice is safe.
/// </summary>
/// <param name="FirstDay">The local day it is about; for an absence, the first one.</param>
/// <param name="LastDay">For an absence, its last day; otherwise the same day.</param>
/// <param name="At">About when the child comes, or is picked up; for nobody answering, when staff tried.</param>
/// <param name="ToldBy">Who in the family said it; null when nobody answered.</param>
/// <param name="RecordedBy">Who wrote it down: the parent, or someone at the centre.</param>
/// <param name="TakenBackAtUtc">When it was taken back.</param>
/// <param name="TakenBackFrom">The first day it then no longer stands: its own first day, or the day a child is back early from an absence.</param>
public sealed record AttendanceNoticeRecord(
    Guid Id, Guid ChildId, AttendanceNoticeKind Kind, DateOnly FirstDay, DateOnly LastDay,
    TimeOnly? At = null, AwayReason? Reason = null, NamedPerson? Person = null, string? Note = null,
    string? ToldBy = null, HeardBy? Heard = null,
    DateTimeOffset RecordedAtUtc = default, string? RecordedBy = null,
    DateTimeOffset? TakenBackAtUtc = null, string? TakenBackBy = null, DateOnly? TakenBackFrom = null)
{
    public bool IsAbout(DateOnly day) => FirstDay <= day && day <= LastDay;

    /// <summary>Whether it stands about a day: now, or at a moment before, when it may not have been said yet, or not been taken back.</summary>
    public bool StandsOn(DateOnly day, DateTimeOffset? atUtc = null) =>
        IsAbout(day)
        && (atUtc is null || RecordedAtUtc <= atUtc)
        && (TakenBackAtUtc is null || day < TakenBackFrom || TakenBackAtUtc > atUtc);

    /// <summary>Whether it stands about none of its days any more.</summary>
    public bool IsTakenBack => TakenBackAtUtc is not null && !(FirstDay < TakenBackFrom);
}

/// <summary>What stands about one child on one day.</summary>
/// <param name="Arrival">The last word on whether they come: that they are away, or come late. Null without one.</param>
/// <param name="Pickups">Who picks them up, or when, by each parent's last word, in the order said.</param>
/// <param name="NoAnswers">The times nobody answered, in order.</param>
public sealed record DayNotices(
    AttendanceNoticeRecord? Arrival, IReadOnlyList<AttendanceNoticeRecord> Pickups, IReadOnlyList<AttendanceNoticeRecord> NoAnswers)
{
    public static readonly DayNotices None = new(null, [], []);

    public bool IsAway => Arrival?.Kind == AttendanceNoticeKind.Away;

    /// <summary>About when the child comes, if their family said they come late.</summary>
    public TimeOnly? ComesAt => Arrival?.Kind == AttendanceNoticeKind.Late ? Arrival.At : null;

    /// <summary>The latest time a parent said the child is picked up, if any did.</summary>
    public TimeOnly? PickedUpAt => Pickups.Max(p => p.At);

    /// <summary>All of it, for a list: about the arrival, then the pickup, then the calls nobody answered.</summary>
    public IReadOnlyList<AttendanceNoticeRecord> All => [.. Arrival is null ? [] : new[] { Arrival }, .. Pickups, .. NoAnswers];

    /// <summary>The last time staff tried to reach the family and nobody answered.</summary>
    public TimeOnly? LastTriedAt => NoAnswers.Max(n => n.At);

    /// <summary>
    /// What still counts once the child came or left: a word about their arrival, or a call, from before
    /// that is out of date. Who picks them up isn't, nor a later time they come again, as after school.
    /// </summary>
    /// <param name="utc">When the child last came or left that day, and <paramref name="local"/> the time then at the centre.</param>
    public DayNotices Since(DateTimeOffset utc, TimeOnly local) => this with
    {
        Arrival = Arrival is { } arrival && (arrival.RecordedAtUtc >= utc || arrival.At > local) ? arrival : null,
        NoAnswers = [.. NoAnswers.Where(n => n.RecordedAtUtc >= utc)],
    };

    /// <summary>What stands on a day, from everything recorded about the child.</summary>
    /// <param name="atUtc">With a moment, what stood then: nothing said later, or taken back by then, counts.</param>
    public static DayNotices On(IEnumerable<AttendanceNoticeRecord> notices, DateOnly day, DateTimeOffset? atUtc = null)
    {
        ArgumentNullException.ThrowIfNull(notices);
        var standing = notices.Where(n => n.StandsOn(day, atUtc)).OrderBy(n => n.RecordedAtUtc).ThenBy(n => n.Id).ToList();
        return new DayNotices(
            standing.LastOrDefault(n => n.Kind is AttendanceNoticeKind.Away or AttendanceNoticeKind.Late),
            // What one parent says about a day takes the place of what they said about it before: a
            // second person named isn't one more who may come.
            standing.Where(n => n.Kind == AttendanceNoticeKind.Pickup)
                .GroupBy(n => n.ToldBy?.Trim(), StringComparer.OrdinalIgnoreCase)
                .Select(g => g.Last())
                .OrderBy(n => n.RecordedAtUtc).ThenBy(n => n.Id)
                .ToList(),
            standing.Where(n => n.Kind == AttendanceNoticeKind.NoAnswer).OrderBy(n => n.At).ToList());
    }
}

/// <summary>
/// The shape of a family's word about a child's day, checked the same way on the tablet, on the family's
/// page, in the office and on the server. The lengths and limits are Alaga's, not a regulation's.
/// </summary>
/// <remarks>
/// Ontario's rule on the safe arrival and dismissal of children asks a licensee for a policy that says,
/// among other things, that staff release a child only "to individuals specified by a child's parent", and
/// "the steps that must be taken if" a child doesn't arrive as expected, or isn't picked up as expected
/// (O. Reg. 137/15, s. 50, read on ontario.ca on December 22, 2026). The steps are the centre's own; Alaga
/// keeps what the family said and when nobody answered. No such rule was found in Alberta's regulation
/// (Alta. Reg. 143/2008) or licensing handbook, but a child missing without a word is a reportable
/// incident there.
/// </remarks>
public static class AttendanceNoticeRules
{
    public const int MaxNoteLength = 300;

    public const int MaxNameLength = 200;

    public const int MaxRelationshipLength = 100;

    public const int MaxPhoneLength = 50;

    /// <summary>How long one absence can be: about three months.</summary>
    public const int MaxDaysAway = 92;

    /// <summary>How far ahead a day can be: a year.</summary>
    public const int MaxDaysAhead = 366;

    /// <summary>
    /// How long after the usual time staff are asked to find out, when a child isn't here, or is still
    /// here, and nobody said why. A centre's own policy can say sooner.
    /// </summary>
    public static readonly TimeSpan AskAfter = TimeSpan.FromMinutes(30);

    /// <summary>The notice with its text trimmed, its empty parts taken out, and nothing its kind doesn't have.</summary>
    public static AttendanceNoticeRecord Tidy(AttendanceNoticeRecord notice)
    {
        ArgumentNullException.ThrowIfNull(notice);
        var isAway = notice.Kind == AttendanceNoticeKind.Away;
        var isPickup = notice.Kind == AttendanceNoticeKind.Pickup;
        var isWord = notice.Kind != AttendanceNoticeKind.NoAnswer;
        var person = notice.Person is { } p ? new NamedPerson(p.Name?.Trim() ?? "", p.Relationship?.Trim() ?? "", Optional(p.Phone)) : null;
        return notice with
        {
            LastDay = isAway ? notice.LastDay : notice.FirstDay,
            At = isAway ? null : notice.At,
            Reason = isAway ? notice.Reason : null,
            Person = isPickup && person is not { Name: "", Relationship: "", Phone: null } ? person : null,
            Note = Optional(notice.Note),
            ToldBy = isWord ? Optional(notice.ToldBy) : null,
            Heard = isWord ? notice.Heard : null,
        };
    }

    /// <summary>What is wrong with a notice, in words, or null when it can be stored. Check it tidied.</summary>
    /// <param name="today">The day at the centre, and <paramref name="now"/> the time there.</param>
    /// <param name="earliest">The first day an absence or a call may be about: today, or for the office a day past.</param>
    /// <param name="opensAt">The centre's opening time, if it has one: a child can't arrive outside the opening hours.</param>
    public static string? Check(AttendanceNoticeRecord notice, DateOnly today, TimeOnly now, DateOnly earliest, TimeOnly? opensAt = null, TimeOnly? closesAt = null)
    {
        ArgumentNullException.ThrowIfNull(notice);
        if (notice.Id == Guid.Empty)
        {
            return Words.Of("This has no id, so it can't be saved.");
        }
        if (notice.Kind == AttendanceNoticeKind.Away && notice.Reason is null)
        {
            return Words.Of("Choose why the child is away.");
        }
        // Only what already happened can be written down after the day.
        var from = notice.Kind is AttendanceNoticeKind.Away or AttendanceNoticeKind.NoAnswer ? earliest : today;
        if (notice.FirstDay < from)
        {
            return from == today
                ? Words.Of("That day has passed. Choose today or a later day.")
                : Words.Of("That day is too long ago. Choose {0} or a later day.", Dates.Format(from, "MMMM d"));
        }
        if (notice.Kind == AttendanceNoticeKind.NoAnswer)
        {
            return CheckCall(notice, today, now);
        }
        if (notice.FirstDay > today.AddDays(MaxDaysAhead))
        {
            return Words.Of("Choose a day within a year from now.");
        }
        if (notice.LastDay < notice.FirstDay)
        {
            return Words.Of("The last day can't be before the first.");
        }
        if (notice.LastDay.DayNumber - notice.FirstDay.DayNumber >= MaxDaysAway)
        {
            return Words.Of("One absence can be {0} days at most. For a longer one, add the rest as a second absence.", MaxDaysAway);
        }
        if (notice is { Kind: AttendanceNoticeKind.Late, At: null })
        {
            return Words.Of("Enter about when the child arrives.");
        }
        if (notice is { Kind: AttendanceNoticeKind.Pickup, Person: null, At: null })
        {
            return Words.Of("Enter who picks the child up, or about when.");
        }
        if (notice.Person is { } person && Wrong(person) is { } wrong)
        {
            return wrong;
        }
        if (notice.At is { } at)
        {
            if (notice.Kind == AttendanceNoticeKind.Late && opensAt is { } opens && closesAt is { } closes && opens < closes && (at < opens || at >= closes))
            {
                return Words.Of("The centre is open from {0} to {1}.", Dates.Format(opens, "h:mm tt"), Dates.Format(closes, "h:mm tt"));
            }
            if (notice.FirstDay == today && at <= now)
            {
                return Words.Of("That time has passed. Enter a later one.");
            }
        }
        if (notice.ToldBy is null)
        {
            return Words.Of("Enter who in the family said so.");
        }
        if (notice.ToldBy.Length > MaxNameLength)
        {
            return Words.Of("Who said so can be at most {0} characters.", MaxNameLength);
        }
        if (notice.Heard is null)
        {
            return Words.Of("Choose how they told the centre.");
        }
        return CheckNote(notice.Note);
    }

    /// <summary>A call nobody answered: when it was, and never one still to come.</summary>
    private static string? CheckCall(AttendanceNoticeRecord call, DateOnly today, TimeOnly now) => call switch
    {
        { At: null } => Words.Of("Enter when you tried to reach the family."),
        { At: { } at } when call.FirstDay > today || (call.FirstDay == today && at > now) => Words.Of("That time is later than now."),
        _ => CheckNote(call.Note),
    };

    private static string? CheckNote(string? note) =>
        note is { Length: > MaxNoteLength } ? Words.Of("The note can be at most {0} characters.", MaxNoteLength) : null;

    private static string? Wrong(NamedPerson person) => person switch
    {
        { Name: "" } => Words.Of("Enter the person's full name."),
        { Name.Length: > MaxNameLength } => Words.Of("The person's name can be at most {0} characters.", MaxNameLength),
        { Relationship: "" } => Words.Of("Enter who they are to the child, such as an aunt or a neighbour."),
        { Relationship.Length: > MaxRelationshipLength } => Words.Of("Who they are to the child can be at most {0} characters.", MaxRelationshipLength),
        { Phone.Length: > MaxPhoneLength } => Words.Of("The phone number can be at most {0} characters.", MaxPhoneLength),
        _ => null,
    };

    /// <summary>
    /// Whether a person a parent names is someone who must never be given the child: the same name,
    /// whatever its accents, case and spaces, or the same phone number.
    /// </summary>
    public static bool IsSamePerson(NamedPerson person, string name, string? phone)
    {
        ArgumentNullException.ThrowIfNull(person);
        ArgumentNullException.ThrowIfNull(name);
        return (Letters(person.Name) is { Length: > 0 } letters && letters == Letters(name))
            || (Digits(person.Phone) is { Length: >= 7 } number && number == Digits(phone));
    }

    /// <summary>
    /// What still stands from a day on, in the order of the days. Something said later about the same days
    /// takes its place, so it is left out.
    /// </summary>
    public static IReadOnlyList<AttendanceNoticeRecord> StandingFrom(IReadOnlyCollection<AttendanceNoticeRecord> notices, DateOnly day)
    {
        ArgumentNullException.ThrowIfNull(notices);
        return notices
            .Where(n => n.LastDay >= day)
            .Where(n =>
            {
                var from = n.FirstDay > day ? n.FirstDay : day;
                return Enumerable.Range(0, n.LastDay.DayNumber - from.DayNumber + 1).Any(i => DayNotices.On(notices, from.AddDays(i)).All.Contains(n));
            })
            .OrderBy(n => n.FirstDay).ThenBy(n => n.RecordedAtUtc).ThenBy(n => n.Id)
            .ToList();
    }

    /// <summary>The days of a stretch, both ends included, on which the last word is that the child is away.</summary>
    public static IReadOnlySet<DateOnly> AwayDays(IReadOnlyCollection<AttendanceNoticeRecord> notices, DateOnly from, DateOnly to)
    {
        ArgumentNullException.ThrowIfNull(notices);
        var days = new HashSet<DateOnly>();
        foreach (var away in notices.Where(n => n.Kind == AttendanceNoticeKind.Away))
        {
            for (var day = away.FirstDay > from ? away.FirstDay : from; day <= away.LastDay && day <= to; day = day.AddDays(1))
            {
                if (!days.Contains(day) && DayNotices.On(notices, day).IsAway)
                {
                    days.Add(day);
                }
            }
        }
        return days;
    }

    /// <summary>
    /// The time a child who isn't here is waited for: what their family said, or when they usually come,
    /// by the visit that isn't over yet, or the day's last one. Null when nobody knows, and for a child who
    /// is away or has been here for every visit.
    /// </summary>
    /// <param name="notices">What still counts about the day (<see cref="DayNotices.Since"/>).</param>
    /// <param name="visits">Their usual visits of the day, in order; none when they aren't known.</param>
    /// <param name="leftAt">When the child left today, for one who was here already.</param>
    public static TimeOnly? DueAt(DayNotices notices, IReadOnlyList<DayVisit> visits, TimeOnly now, TimeOnly? leftAt = null)
    {
        ArgumentNullException.ThrowIfNull(notices);
        ArgumentNullException.ThrowIfNull(visits);
        return notices switch
        {
            { IsAway: true } => null,
            { ComesAt: { } said } => said,
            _ when leftAt is { } left => visits.FirstOrDefault(v => v.From > left)?.From,
            _ => visits.Count == 0 ? null : visits.FirstOrDefault(v => v.Until > now, visits[^1]).From,
        };
    }

    /// <summary>
    /// The time a child who is here should be picked up: the latest a parent said, or the end of the day's
    /// last usual visit. A child who usually leaves for school in between may have a day off from it.
    /// </summary>
    public static TimeOnly? LeavesAt(DayNotices notices, IReadOnlyList<DayVisit> visits)
    {
        ArgumentNullException.ThrowIfNull(notices);
        ArgumentNullException.ThrowIfNull(visits);
        return notices.PickedUpAt ?? visits.LastOrDefault()?.Until;
    }

    /// <summary>
    /// Whether staff should find out now: the time was <see cref="AskAfter"/> ago or longer, and so was the
    /// last call nobody answered.
    /// </summary>
    public static bool ShouldAsk(TimeOnly? expected, TimeOnly? lastTriedAt, TimeOnly now)
    {
        bool IsLongAgo(TimeOnly at) => now.ToTimeSpan() - at.ToTimeSpan() >= AskAfter;
        return expected is { } time && IsLongAgo(time) && (lastTriedAt is not { } tried || IsLongAgo(tried));
    }

    private static string? Optional(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static string Letters(string name) => new(
        [.. name.Normalize(System.Text.NormalizationForm.FormD).Where(char.IsLetter).Select(char.ToUpperInvariant)]);

    /// <summary>A phone number's digits, without the country code of Canada and the United States.</summary>
    private static string? Digits(string? phone) => phone is null ? null : new string([.. phone.Where(char.IsAsciiDigit)]) switch
    {
        { Length: 11 } digits when digits[0] == '1' => digits[1..],
        var digits => digits,
    };
}
