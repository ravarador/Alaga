using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Alaga.Ratios;
using Alaga.Ratios.Localization;
using Alaga.Shared.Classroom;
using Alaga.Shared.Reports;

namespace Alaga.Web.Family;

/// <summary>Where a child is today, as their family sees it.</summary>
public enum FamilyTodayStatus
{
    /// <summary>Not checked in today, or not yet.</summary>
    NotIn,

    /// <summary>At the centre now.</summary>
    AtTheCentre,

    Absent,

    /// <summary>Checked out for the day.</summary>
    Left,
}

/// <summary>What a line of a child's day is about, in the order lines with the same time go.</summary>
public enum FamilyMomentKind
{
    CheckedIn,

    /// <summary>An entry of the day's report.</summary>
    Entry,

    /// <summary>A dose of medication given.</summary>
    Dose,

    Photo,

    CheckedOut,
}

/// <summary>A dose of a medication the family authorized.</summary>
public sealed record FamilyDose(Guid Id, DateTimeOffset GivenAtUtc, string Medication, string Amount);

/// <summary>One line of a child's day.</summary>
/// <param name="Key">
/// Names what the line shows. Nothing it shows is ever edited: a correction is a new entry, so a
/// line with other words has another key, and a line with the same key can stay on the page as it is.
/// </param>
/// <param name="LeftFor">Where a child went who was checked out with nobody from their pickup list.</param>
public sealed record FamilyMoment(
    string Key, FamilyMomentKind Kind, DateTimeOffset AtUtc,
    ReportEntryRecord? Entry = null, FamilyDose? Dose = null, FamilyPhoto? Photo = null, LeavingFor? LeftFor = null)
{
    /// <summary>The line in words, with times in the centre's time zone.</summary>
    public string Text(TimeZoneInfo zone) => this switch
    {
        { Entry: { } entry } => ReportWords.Describe(entry, zone),
        { Dose: { } dose } => Words.Of("Medication given: {0}, {1}.", dose.Medication, dose.Amount),
        { Photo: { } photo } => photo.Caption ?? Words.Of("Photo"),
        { LeftFor: LeavingFor.School } => Words.Of("Left for school."),
        { LeftFor: LeavingFor.Home } => Words.Of("Left on their own."),
        { Kind: FamilyMomentKind.CheckedOut } => Words.Of("Checked out."),
        _ => Words.Of("Checked in."),
    };
}

/// <summary>
/// A child's day at their centre so far, as their guardians see it while it happens (decision
/// 2026-12-22): when the child was checked in and out, what the day's report holds, the medication
/// given and the photos the family may see, the newest first. As in the report sent in the evening,
/// what staff corrected shows corrected, what they took out is gone, and sleep checks, who recorded
/// a line and who picked the child up aren't shown (<see cref="DailyReport.ForFamily"/>).
/// </summary>
/// <param name="Date">Today, at the centre.</param>
/// <param name="SinceUtc">When the child came or left; null when they are neither here nor gone home.</param>
/// <param name="LeftFor">Where a child went who left with nobody from their pickup list (Alberta plan, task 18).</param>
/// <param name="Said">
/// What was said about today's coming and going that still counts, by either guardian or to the staff, and
/// the times the centre called and nobody answered (gaps in the plan, task 2).
/// </param>
/// <param name="Calendar">What the centre's calendar has today for the child's room (gaps in the plan, task 7).</param>
public sealed record FamilyToday(
    Guid ChildId, Guid CentreId, DateOnly Date, TimeZoneInfo TimeZone,
    FamilyTodayStatus Status, DateTimeOffset? SinceUtc, IReadOnlyList<FamilyMoment> Moments, LeavingFor? LeftFor = null,
    IReadOnlyList<AttendanceNoticeRecord>? Said = null, IReadOnlyList<CalendarEntry>? Calendar = null)
{
    /// <summary>
    /// Tells two states of the day apart: the same as long as the page would show the same. A
    /// photo's link isn't part of it, since each load makes a new one.
    /// </summary>
    public string Version { get; } = VersionOf(CentreId, Date, Status, SinceUtc, Moments, Said ?? [], Calendar ?? []);

    /// <summary>Why the child's room is closed today, when that is why they aren't there.</summary>
    public CalendarEntry? Closing => Status == FamilyTodayStatus.NotIn ? Calendar?.FirstOrDefault(e => e.Kind == CalendarKind.Closed) : null;

    /// <summary>What else the calendar has for today, a line each: without what <see cref="StatusText"/> says already.</summary>
    public IReadOnlyList<string> CalendarLines => [.. (Calendar ?? []).Where(e => e != Closing).Select(CalendarWords.Today)];

    /// <summary>That the child doesn't come, as their family said, when that is so and the centre is open.</summary>
    public AttendanceNoticeRecord? Away => Status == FamilyTodayStatus.NotIn && Closing is null ? Said?.FirstOrDefault(n => n.Kind == AttendanceNoticeKind.Away) : null;

    /// <summary>What was said, a line each, and by whom: without what <see cref="StatusText"/> says already.</summary>
    public IReadOnlyList<(string? What, string Who)> SaidLines =>
        [.. (Said ?? []).Select(n => (NoticeWords.ForFamily(n, Date, withoutWhat: n == Away), n.Kind == AttendanceNoticeKind.NoAnswer ? "" : NoticeWords.Source(n, Date, TimeZone)))];

    /// <summary>Where the child is, in a few words.</summary>
    public string StatusText => Status switch
    {
        FamilyTodayStatus.AtTheCentre => Words.Of("At the centre since {0}", ReportWords.Time(SinceUtc!.Value, TimeZone)),
        FamilyTodayStatus.Left when LeftFor is not null => LeavingWords.LeftAt(LeftFor, ReportWords.Time(SinceUtc!.Value, TimeZone)),
        FamilyTodayStatus.Left => Words.Of("Left the centre at {0}", ReportWords.Time(SinceUtc!.Value, TimeZone)),
        FamilyTodayStatus.Absent => Words.Of("Marked absent today"),
        _ when Closing is { } closing => CalendarWords.Today(closing),
        _ when Away is { } away => NoticeWords.Today(away, Date),
        _ => Words.Of("Not checked in today"),
    };

    /// <param name="attendance">The child's attendance events of the day that weren't undone.</param>
    /// <param name="entries">The day's report entries for the child, with every correction, as stored.</param>
    /// <param name="photos">The day's photos of the child that their family may see.</param>
    /// <param name="notices">What was said about the child's day, with what no longer stands.</param>
    /// <param name="calendar">What the centre's calendar has that day for the child's room.</param>
    public static FamilyToday Of(
        Guid childId, Guid centreId, DateOnly date, TimeZoneInfo zone,
        IEnumerable<AttendanceRecord> attendance, IEnumerable<ReportEntryRecord> entries, IEnumerable<FamilyDose> doses, IEnumerable<FamilyPhoto> photos,
        IEnumerable<AttendanceNoticeRecord>? notices = null, IEnumerable<CalendarEntry>? calendar = null)
    {
        ArgumentNullException.ThrowIfNull(zone);
        ArgumentNullException.ThrowIfNull(attendance);
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentNullException.ThrowIfNull(doses);
        ArgumentNullException.ThrowIfNull(photos);

        var moments = new List<FamilyMoment>();
        var status = FamilyTodayStatus.NotIn;
        DateTimeOffset? since = null;
        LeavingFor? leftFor = null;
        // A line only when the child comes or goes: a room move, or a second tablet that checked the
        // same child in, isn't news to the family.
        foreach (var e in attendance.OrderBy(e => e.OccurredAtUtc).ThenBy(e => e.ReceivedAtUtc).ThenBy(e => e.Id))
        {
            switch (e.Kind)
            {
                case AttendanceKind.ChildCheckedIn or AttendanceKind.ChildMoved when status != FamilyTodayStatus.AtTheCentre:
                    (status, since) = (FamilyTodayStatus.AtTheCentre, e.OccurredAtUtc);
                    moments.Add(new FamilyMoment($"a-{e.Id:N}", FamilyMomentKind.CheckedIn, e.OccurredAtUtc));
                    break;
                case AttendanceKind.ChildCheckedOut when status != FamilyTodayStatus.Left:
                    (status, since, leftFor) = (FamilyTodayStatus.Left, e.OccurredAtUtc, e.LeftFor);
                    moments.Add(new FamilyMoment($"a-{e.Id:N}", FamilyMomentKind.CheckedOut, e.OccurredAtUtc, LeftFor: e.LeftFor));
                    break;
                case AttendanceKind.ChildAbsent:
                    (status, since) = (FamilyTodayStatus.Absent, null);
                    break;
            }
        }
        moments.AddRange(DailyReport.ForFamily(entries).Select(e => new FamilyMoment($"e-{e.Id:N}", FamilyMomentKind.Entry, e.ShownAtUtc, Entry: e)));
        moments.AddRange(doses.Select(d => new FamilyMoment($"d-{d.Id:N}", FamilyMomentKind.Dose, d.GivenAtUtc, Dose: d)));
        moments.AddRange(photos.Select(p => new FamilyMoment($"p-{p.Id:N}", FamilyMomentKind.Photo, p.TakenAt.ToUniversalTime(), Photo: p)));

        // The sort is stable, so entries with the same time keep the report's order.
        var ordered = moments.OrderBy(m => m.AtUtc).ThenBy(m => m.Kind).ToList();
        ordered.Reverse();
        leftFor = status == FamilyTodayStatus.Left ? leftFor : null;
        return new FamilyToday(
            childId, centreId, date, zone, status, since, ordered, leftFor, StillCounts(DayNotices.On(notices ?? [], date), status, since, leftFor, zone),
            [.. calendar ?? []]);
    }

    /// <summary>
    /// What is worth showing with where the child is: once they are there, who picks them up; once they have
    /// left, only what is about their coming back.
    /// </summary>
    private static List<AttendanceNoticeRecord> StillCounts(
        DayNotices said, FamilyTodayStatus status, DateTimeOffset? since, LeavingFor? leftFor, TimeZoneInfo zone)
    {
        if (since is not { } at)
        {
            return [.. said.All];
        }
        var after = said.Since(at, TimeOnly.FromDateTime(TimeZoneInfo.ConvertTime(at, zone).DateTime));
        return status switch
        {
            FamilyTodayStatus.AtTheCentre => [.. after.Pickups, .. after.NoAnswers],
            _ when leftFor == LeavingFor.School || after.Arrival is not null => [.. after.All],
            _ => [],
        };
    }

    private static string VersionOf(
        Guid centreId, DateOnly date, FamilyTodayStatus status, DateTimeOffset? since, IReadOnlyList<FamilyMoment> moments, IReadOnlyList<AttendanceNoticeRecord> said,
        IReadOnlyList<CalendarEntry> calendar)
    {
        var shown = string.Join('\n', [
            centreId.ToString("N"), date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), status.ToString(),
            since?.UtcTicks.ToString(CultureInfo.InvariantCulture) ?? "", .. moments.Select(m => m.Key), .. said.Select(n => $"n-{n.Id:N}"),
            .. calendar.Select(e => $"c-{e.Id:N}-{e.Kind}-{e.StartsAt?.Ticks}-{e.EndsAt?.Ticks}-{e.Title}")]);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(shown)))[..16];
    }
}
