using System.Security.Claims;
using Alaga.Data.Entities;
using Alaga.Ratios.Localization;
using Alaga.Web.Identity;

namespace Alaga.Web.Claims;

/// <summary>
/// Who may open a centre's monthly claim: its owner and its director. It is under Billing, which
/// regional managers and educators never see, and it names children, whom billing admins never see
/// (<see cref="AppAreas"/>).
/// </summary>
public static class ClaimAccess
{
    public static readonly IReadOnlySet<Role> Roles = new HashSet<Role> { Role.Owner, Role.Director };

    public static bool CanOpen(ClaimsPrincipal user, Guid centreId) =>
        AlagaClaims.RolesOf(user).Any(r => Roles.Contains(r.Role) && (r.CentreId is null || r.CentreId == centreId));
}

public sealed record ClaimCentre(Guid Id, string Name);

/// <summary>A child's line of a claim as it was sent. Stored as JSON, so its names can't change.</summary>
public sealed record SentChild(Guid Id, string Name, int Minutes);

/// <summary>An educator's line of a claim as it was sent. Stored as JSON, so its names can't change.</summary>
public sealed record SentEducator(Guid Id, string Name, int ChildcareMinutes, int AdministrativeMinutes, int VacationMinutes, decimal? HourlyRate);

/// <summary>What a claim said when it was sent, or what it would say now.</summary>
public sealed record SentLines(IReadOnlyList<SentChild> Children, IReadOnlyList<SentEducator> Educators);

/// <summary>A claim, or an adjustment to one, that somebody recorded as sent.</summary>
public sealed record SentClaim(Guid Id, DateOnly SentOn, string? Reference, DateTimeOffset RecordedAtUtc, string RecordedByName, SentLines Lines);

/// <summary>Something to look at before sending the claim, and everyone it is about.</summary>
public sealed record ClaimCheck(string Text, IReadOnlyList<ClaimCheckPerson> People);

/// <summary>One of them, with the days when it is about some days only: "Nov 12, Nov 20".</summary>
public sealed record ClaimCheckPerson(Guid Id, string Name, string? Days);

/// <summary>A month's claim for a centre, as far as Alaga can tell now.</summary>
/// <param name="NotOnClaim">Staff who worked, or hold a certificate, and still aren't on the claim.</param>
/// <param name="Sent">What was recorded as sent and not taken back, the latest first.</param>
/// <param name="Closings">When the centre or some of its rooms were closed that month by its calendar, a line each (gaps in the plan, task 7).</param>
/// <param name="ClosedUnplanned">Whether the whole centre closed at a time nobody saw coming.</param>
public sealed record ClaimSheet(
    Guid CentreId, string CentreName, string TimeZoneId, DateOnly Month, DateOnly Today, bool HasOpeningHours, bool RemindersOff,
    IReadOnlyList<ClaimChild> Children, IReadOnlyList<ClaimEducator> Educators, IReadOnlyList<ClaimEducator> NotOnClaim, IReadOnlyList<SentClaim> Sent,
    IReadOnlyList<string> Closings, bool ClosedUnplanned)
{
    public bool IsOver => Today >= ClaimCalendar.OpensOn(Month);

    /// <summary>The hours and wages to type in, as they are now.</summary>
    public SentLines Lines => new(
        [.. Children.Select(c => new SentChild(c.Id, c.Name, c.AttendedMinutes))],
        [.. Educators.Select(e => new SentEducator(e.Id, e.Name, e.ChildcareMinutes, e.AdministrativeMinutes, e.VacationMinutes, e.Wage?.HourlyRate))]);
}

/// <summary>A month's claim nobody has marked as sent, for the home page.</summary>
public sealed record ClaimReminder(Guid CentreId, string CentreName, DateOnly Month, string Text);

/// <summary>An educator's wage to record: dollars an hour before the top-up, from a day.</summary>
public sealed record WageInput(decimal? HourlyRate, DateOnly? StartsOn, bool IsSalaried);

/// <summary>Hours to add to the claim by hand, or to take off it when below zero, and why.</summary>
public sealed record HoursInput(ClaimHoursKind? Kind, decimal? Hours, string? Reason);

/// <summary>That a claim was sent: the day, and the number the portal gave it, if any.</summary>
public sealed record SentInput(DateOnly? SentOn, string? Reference);

/// <summary>What can be entered on the claim worksheet, and what it says about itself (Alberta plan, task 11).</summary>
public static class MonthlyClaimRules
{
    /// <summary>How many days a check names before it only counts the rest.</summary>
    private const int DaysNamed = 3;

    /// <summary>"Childcare hours", as the portal calls them.</summary>
    public static string Describe(ClaimHoursKind kind) => kind switch
    {
        ClaimHoursKind.Attendance => Words.Of("Hours attended"),
        ClaimHoursKind.Childcare => Words.Of("Childcare hours"),
        ClaimHoursKind.Administrative => Words.Of("Administrative hours"),
        ClaimHoursKind.Vacation => Words.Of("Vacation hours"),
        _ => kind.ToString(),
    };

    /// <summary>What is wrong with a wage to record, in the form's order, or nothing.</summary>
    public static IReadOnlyList<string> CheckWage(WageInput input, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(input);
        var problems = new List<string>();
        if (input.HourlyRate is not ({ } rate and > 0))
        {
            problems.Add(Words.Of("Enter the hourly wage."));
        }
        else if (rate > StaffWage.MaxHourlyRate)
        {
            problems.Add(Words.Of("Check the wage: it is over {0} an hour.", ClaimEducators.Money(StaffWage.MaxHourlyRate)));
        }
        else if (decimal.Round(rate, 2) != rate)
        {
            problems.Add(Words.Of("Enter the wage in dollars and cents."));
        }
        if (input.StartsOn is not { } startsOn)
        {
            problems.Add(Words.Of("Choose the first day of this wage."));
        }
        else if (startsOn > today.AddYears(1))
        {
            problems.Add(Words.Of("The first day can't be more than a year away."));
        }
        return problems;
    }

    /// <summary>What is wrong with hours to add by hand, in the form's order, or nothing.</summary>
    /// <param name="staff">The educator they are for, or null for a child.</param>
    /// <param name="isSalaried">Whether the educator's wage that month is a salary.</param>
    /// <param name="vacationMinutes">Their vacation already on the year's claims.</param>
    public static IReadOnlyList<string> CheckHours(HoursInput input, StaffKind? staff, bool isSalaried, int vacationMinutes, DateOnly month)
    {
        ArgumentNullException.ThrowIfNull(input);
        var problems = new List<string>();
        if (input.Kind is not { } kind || (staff is null) != (kind == ClaimHoursKind.Attendance))
        {
            problems.Add(Words.Of("Choose the kind of hours."));
        }
        else if (kind == ClaimHoursKind.Administrative && staff != StaffKind.Supervisor)
        {
            problems.Add(Words.Of("Administrative hours can be claimed only for the program supervisor."));
        }
        else if (kind == ClaimHoursKind.Vacation && !isSalaried)
        {
            problems.Add(Words.Of("Vacation hours can be claimed only for someone on a salary. Record that with their wage first."));
        }
        if (input.Hours is not { } hours || MinutesOf(hours) == 0)
        {
            problems.Add(Words.Of("Enter the hours."));
        }
        else if (Math.Abs(hours) > ClaimHours.MaxMinutes / 60)
        {
            problems.Add(Words.Of("That is more hours than a month has."));
        }
        else if (input.Kind == ClaimHoursKind.Vacation && hours < 0)
        {
            problems.Add(Words.Of("Enter the vacation hours taken. To correct an entry, remove it."));
        }
        else if (input.Kind == ClaimHoursKind.Vacation && vacationMinutes + MinutesOf(hours) > ClaimEducators.MaxYearVacationMinutes)
        {
            problems.Add(Words.Of("Only 120 vacation hours a year can be claimed, and {0} of {1} are on a claim already.", ClaimCalendar.Hours(vacationMinutes), month.Year));
        }
        if (string.IsNullOrWhiteSpace(input.Reason))
        {
            problems.Add(Words.Of("Say why."));
        }
        else if (input.Reason.Trim().Length > ClaimHours.MaxReasonLength)
        {
            problems.Add(Words.Of("Keep the reason to {0} characters.", ClaimHours.MaxReasonLength));
        }
        return problems;
    }

    /// <summary>7.25 hours in minutes. Checked against the most there can be first, so a slip of the finger can't overflow.</summary>
    public static int MinutesOf(decimal hours) =>
        (int)decimal.Round(Math.Clamp(hours, -1_000_000m, 1_000_000m) * 60, MidpointRounding.AwayFromZero);

    /// <summary>What is wrong with marking a month's claim as sent, or nothing.</summary>
    public static IReadOnlyList<string> CheckSent(SentInput input, DateOnly month, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(input);
        var problems = new List<string>();
        if (input.SentOn is not { } sentOn)
        {
            problems.Add(Words.Of("Choose the day it was sent."));
        }
        else if (sentOn > today)
        {
            problems.Add(Words.Of("The day it was sent can't be in the future."));
        }
        else if (sentOn < ClaimCalendar.OpensOn(month))
        {
            problems.Add(Words.Of("The portal takes this claim from {0}.", ClaimCalendar.Day(ClaimCalendar.OpensOn(month))));
        }
        if (input.Reference?.Trim().Length > MonthlyClaim.MaxReferenceLength)
        {
            problems.Add(Words.Of("Keep the confirmation number to {0} characters.", MonthlyClaim.MaxReferenceLength));
        }
        return problems;
    }

    /// <summary>
    /// What to look at before sending the claim, each thing said once with everyone it is about:
    /// children first, in the worksheet's order. A centre new to Alaga can have forty children without a
    /// usual week, which is one thing to do and not forty.
    /// </summary>
    public static IReadOnlyList<ClaimCheck> Checks(ClaimSheet sheet)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        return
        [
            .. sheet.Children.SelectMany(c => ToCheck(c.Id, c.Name, c.Notes, c.Days.Select(d => (d.Day, d.Notes))))
                .Concat(sheet.Educators.SelectMany(e => ToCheck(e.Id, e.Name, e.Notes, e.Days.Select(d => (d.Day, d.Notes)))))
                .GroupBy(c => c.Text, c => c.Person)
                .Select(g => new ClaimCheck(g.Key, [.. g])),
        ];
    }

    /// <summary>What to check on one person's line: its own notes, then those of its days.</summary>
    private static IEnumerable<(string Text, ClaimCheckPerson Person)> ToCheck(
        Guid id, string name, IReadOnlyList<ClaimNote> notes, IEnumerable<(DateOnly Day, IReadOnlyList<ClaimNote> Notes)> days) =>
        notes.Where(n => n.ToCheck).Select(n => (n.Text, new ClaimCheckPerson(id, name, null)))
            .Concat(days.SelectMany(d => d.Notes.Where(n => n.ToCheck).Select(n => (d.Day, n.Text)))
                .GroupBy(n => n.Text)
                .Select(g => (g.Key, new ClaimCheckPerson(id, name, DayList([.. g.Select(n => n.Day)])))));

    /// <summary>"Nov 12", "Nov 12, Nov 20" or "Nov 3, Nov 4, Nov 5 and 9 more days".</summary>
    private static string DayList(IReadOnlyList<DateOnly> days)
    {
        var named = string.Join(", ", days.Take(DaysNamed).Select(d => Dates.Format(d, "MMM d")));
        return (days.Count - DaysNamed) switch
        {
            <= 0 => named,
            1 => Words.Of("{0} and 1 more day", named),
            var more => Words.Of("{0} and {1} more days", named, more),
        };
    }

    /// <summary>
    /// What is different now from what was sent, in words, or nothing: a late correction to a punch or
    /// a check-in added by hand is something to ask the province to adjust.
    /// </summary>
    public static IReadOnlyList<string> Changes(SentLines sent, SentLines now)
    {
        ArgumentNullException.ThrowIfNull(sent);
        ArgumentNullException.ThrowIfNull(now);
        var changes = new List<string>();
        var children = now.Children.ToDictionary(c => c.Id);
        var educators = now.Educators.ToDictionary(e => e.Id);
        foreach (var was in sent.Children)
        {
            Attended(was.Name, was.Minutes, children.Remove(was.Id, out var child) ? child.Minutes : 0);
        }
        // Someone who wasn't on it: only what they would add.
        foreach (var child in now.Children.Where(c => children.ContainsKey(c.Id)))
        {
            Attended(child.Name, 0, child.Minutes);
        }
        foreach (var was in sent.Educators.Concat(now.Educators.Where(e => sent.Educators.All(s => s.Id != e.Id)).Select(e => new SentEducator(e.Id, e.Name, 0, 0, 0, e.HourlyRate))))
        {
            var educator = educators.GetValueOrDefault(was.Id);
            Compare(was.ChildcareMinutes, educator?.ChildcareMinutes ?? 0, (before, after) => Words.Of("{0}: childcare hours were {1}, now {2}", was.Name, before, after));
            Compare(was.AdministrativeMinutes, educator?.AdministrativeMinutes ?? 0, (before, after) => Words.Of("{0}: administrative hours were {1}, now {2}", was.Name, before, after));
            Compare(was.VacationMinutes, educator?.VacationMinutes ?? 0, (before, after) => Words.Of("{0}: vacation hours were {1}, now {2}", was.Name, before, after));
            if (educator is not null && educator.HourlyRate != was.HourlyRate)
            {
                changes.Add(Words.Of("{0}: hourly wage was {1}, now {2}", was.Name, Wage(was.HourlyRate), Wage(educator.HourlyRate)));
            }
        }
        return changes;

        void Attended(string name, int minutesBefore, int minutesAfter) =>
            Compare(minutesBefore, minutesAfter, (before, after) => Words.Of("{0}: hours attended were {1}, now {2}", name, before, after));

        void Compare(int before, int after, Func<string, string, string> say)
        {
            if (before != after)
            {
                changes.Add(say(ClaimCalendar.DecimalHours(before), ClaimCalendar.DecimalHours(after)));
            }
        }

        static string Wage(decimal? rate) => rate is { } amount ? ClaimEducators.Money(amount) : Words.Of("[wage] not recorded");
    }
}
