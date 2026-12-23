using System.Globalization;
using Alaga.Data.Entities;
using Alaga.Ratios;
using Alaga.Ratios.Localization;
using Alaga.Web.Incidents;

namespace Alaga.Web.Staff;

/// <summary>A policy or procedure on a province's list.</summary>
/// <param name="Section">The section of O. Reg. 137/15 that asks for it, or null for one named in Alberta's licensing handbook.</param>
/// <param name="RequiredFrom">The day a centre first has to have it, or null when it always had to.</param>
public sealed record ListedPolicy(string Key, string? Section, DateOnly? RequiredFrom = null);

/// <summary>What a centre has said about one of its policies: a row of <see cref="CentrePolicy"/>.</summary>
public sealed record PolicySaid(
    string Key, string? Title, bool IsUsed, DateOnly? ChangedOn, DateOnly? TrainedSince, int? RepeatMonths, string? Note, DateTimeOffset RecordedAtUtc);

/// <summary>One of a centre's policies as it stands.</summary>
/// <param name="Listed">Its place on the province's list, or null for one the centre added.</param>
/// <param name="TrainedSince">Training before this day no longer counts.</param>
public sealed record PolicyNow(
    string Key, string Name, ListedPolicy? Listed, bool IsUsed, DateOnly? ChangedOn, DateOnly? TrainedSince, int? RepeatMonths, string? Note)
{
    /// <summary>Whether staff had to be trained on the last change.</summary>
    public bool ChangeNeedsTraining => ChangedOn is not null && TrainedSince == ChangedOn;
}

/// <summary>Why somebody has training to do on a policy.</summary>
public enum TrainingNeed
{
    /// <summary>They are trained, and nothing asks for it again yet.</summary>
    None,

    /// <summary>No training on it is recorded.</summary>
    Missing,

    /// <summary>The policy has changed since.</summary>
    Changed,

    /// <summary>The centre repeats it, and the time is up.</summary>
    Again,
}

/// <summary>Where one person stands on one policy.</summary>
/// <param name="TrainedOn">The last day they were trained on it.</param>
/// <param name="AgainBy">The last day it holds, when the centre repeats the training.</param>
public sealed record TrainingState(PolicyNow Policy, DateOnly? TrainedOn, TrainingNeed Need, DateOnly? AgainBy)
{
    public bool IsToDo => Need != TrainingNeed.None;
}

/// <summary>Where a staff member stands on each of their centre's policies.</summary>
/// <param name="StartsOn">Their first day, when it is still to come.</param>
/// <param name="IsAsked">Whether they are among the staff who have to be trained (<see cref="TrainingRules.IsAsked"/>).</param>
public sealed record PersonTraining(Guid StaffId, string FullName, StaffKind Kind, DateOnly? StartsOn, bool IsAsked, IReadOnlyList<TrainingState> States)
{
    /// <summary>What they have to be trained on now: nothing before their first day, and nothing for those who aren't asked.</summary>
    public IReadOnlyList<TrainingState> ToDo => IsAsked && StartsOn is null ? States.Where(s => s.IsToDo).ToList() : [];
}

/// <summary>A policy as a centre describes it.</summary>
/// <param name="Key">The policy, or null to add one of the centre's own.</param>
/// <param name="Title">The name of a new policy.</param>
/// <param name="TrainAgain">Whether staff have to be trained on what changed.</param>
/// <param name="Note">What changed, or why the centre has no such policy.</param>
public sealed record PolicyInput(string? Key, string? Title, bool IsUsed, DateOnly? ChangedOn, bool TrainAgain, int? RepeatMonths, string? Note);

/// <summary>A training to record: everyone in it was trained on every policy in it.</summary>
public sealed record TrainingInput(DateOnly? HeldOn, string? How, IReadOnlyCollection<Guid> StaffIds, IReadOnlyCollection<string> PolicyKeys);

/// <summary>
/// The rules of staff training on policies (gaps in the plan, task 1), by province.
/// <para>
/// Ontario: from January 1, 2027, a licensee's written policies on staff training and development "must
/// provide for training in respect of each policy and procedure" it has to have under the regulation (O. Reg.
/// 137/15, s. 58(1.1), added by O. Reg. 197/26, s. 16; read on ontario.ca on December 23, 2026). The
/// regulation sets no interval and asks for no record, so how often training is repeated is the centre's own
/// choice, and what Alaga keeps is its evidence. The list is the 15 policies in the introduction of the
/// ministry's Child Care Centre Licensing Manual, and the two that O. Reg. 197/26 adds on the same day.
/// </para>
/// <para>
/// Alberta: no such rule was found in its regulation. The Child Care Licensing Handbook: Facility-based
/// Programs (September 2025, page 19) has the program plan describe "an orientation process for staff with
/// respect to the policies and procedures". The list is the policies and procedures that page names.
/// </para>
/// </summary>
public static class TrainingRules
{
    /// <summary>How many policies of its own a centre can add. Alaga's limit.</summary>
    public const int MaxOwnPolicies = 40;

    /// <summary>An earlier day is a slip in the year, such as 0026. Alaga's limit.</summary>
    public static readonly DateOnly Earliest = new(1990, 1, 1);

    private const string OwnPrefix = "own-";

    private static readonly DateOnly NewYear2027 = new(2027, 1, 1);

    // O. Reg. 137/15, each section read on ontario.ca or e-Laws between December 5 and 23, 2026.
    private static readonly IReadOnlyList<ListedPolicy> OntarioPolicies =
    [
        // s. 11(2), added by O. Reg. 197/26, s. 2: counting children, higher-risk times, a child unaccounted for.
        new("supervision", "11(2)", NewYear2027),
        // s. 68.2(1), added by O. Reg. 197/26, s. 18.
        new("missing-child", "68.2(1)", NewYear2027),
        new("safe-arrival", "50"),
        new("anaphylaxis", "39(1)"),
        new("medication", "40(1)(a)"),
        new("sleep", "33.1(2)(c)"),
        new("playground", "24(5)(a)"),
        new("serious-occurrences", "38(1)(a)"),
        new("fire", "68(1)(a)"),
        new("emergencies", "68.1(2)"),
        new("program-statement", "49"),
        new("volunteers", "11.1(2)"),
        new("parents-concerns", "45.1"),
        new("record-checks", "65"),
        new("staff-training", "58(1)"),
        new("monitoring", "6.1(7)"),
        new("waiting-list", "75.1(2)"),
    ];

    private static readonly IReadOnlyList<ListedPolicy> AlbertaPolicies =
    [
        new("child-guidance", null),
        new("emergencies", null),
        new("staff-screening", null),
        new("staff-under-18", null),
    ];

    /// <summary>The policies the province asks its centres to have; none for a province Alaga has no list for.</summary>
    public static IReadOnlyList<ListedPolicy> ListedIn(string province) => province switch
    {
        Provinces.Ontario => OntarioPolicies,
        Provinces.Alberta => AlbertaPolicies,
        _ => [],
    };

    /// <summary>The first day the province has staff trained on every policy, or null where no such rule was found.</summary>
    public static DateOnly? RequiredFrom(string province) => province == Provinces.Ontario ? NewYear2027 : null;

    /// <summary>Whether training that is missing is something an inspector would find today.</summary>
    public static bool IsRequired(string province, DateOnly today) => RequiredFrom(province) <= today;

    /// <summary>The name of a policy on a province's list.</summary>
    public static string NameOf(string key) => key switch
    {
        "supervision" => Words.Of("Supervising children"),
        "missing-child" => Words.Of("When a child goes missing"),
        "safe-arrival" => Words.Of("Safe arrival and dismissal"),
        "anaphylaxis" => Words.Of("Severe allergies (anaphylaxis)"),
        "medication" => Words.Of("Giving medication"),
        "sleep" => Words.Of("Sleep supervision"),
        "playground" => Words.Of("Playground safety"),
        "serious-occurrences" => Words.Of("Serious occurrences"),
        "fire" => Words.Of("Fire safety and evacuation"),
        "emergencies" => Words.Of("Emergencies"),
        "program-statement" => Words.Of("Program statement and prohibited practices"),
        "volunteers" => Words.Of("Volunteers and students"),
        "parents-concerns" => Words.Of("Parents' issues and concerns"),
        "record-checks" => Words.Of("Police record checks"),
        "staff-training" => Words.Of("Staff training and development"),
        "monitoring" => Words.Of("Checking that policies are followed"),
        "waiting-list" => Words.Of("Waiting list"),
        "child-guidance" => Words.Of("Child guidance"),
        "staff-screening" => Words.Of("Screening staff and volunteers"),
        "staff-under-18" => Words.Of("Staff who are 16 or 17"),
        _ => key,
    };

    /// <summary>A key for a policy a centre adds.</summary>
    public static string NewOwnKey() => OwnPrefix + Guid.NewGuid().ToString("N");

    /// <summary>What the province asks for, to start the page with.</summary>
    public static string Asks(string province, DateOnly today) => province switch
    {
        Provinces.Ontario => today < NewYear2027
            ? Words.Of("From January 1, 2027, Ontario asks that your staff be trained on every policy and procedure the regulation has you keep (O. Reg. 137/15, s. 58(1.1)). It doesn't say how often, so your own training policy sets that.")
            : Words.Of("Ontario asks that your staff be trained on every policy and procedure the regulation has you keep (O. Reg. 137/15, s. 58(1.1)). It doesn't say how often, so your own training policy sets that."),
        Provinces.Alberta => Words.Of("Alberta's licensing handbook has your program plan describe how staff get to know your policies and procedures (page 19). It asks for no record of it; this is your own."),
        _ => Words.Of("Keep a record of who was trained on which of your policies, and when."),
    };

    /// <summary>
    /// Whether someone is among the staff who have to be trained. Ontario's s. 58(1) is about a centre's
    /// employees, so students on placement, volunteers, resource consultants and duty parents aren't asked;
    /// the ministry's manual calls an orientation for volunteers and students a best practice. Training
    /// recorded for them still shows.
    /// </summary>
    public static bool IsAsked(StaffKind kind) => kind is StaffKind.Employee or StaffKind.Supervisor or StaffKind.StudentEmployee or StaffKind.Other;

    /// <summary>
    /// A centre's policies, the province's list first and then its own by name, from all it has said about
    /// them. For each the latest row stands. One it added and no longer uses isn't listed.
    /// </summary>
    public static IReadOnlyList<PolicyNow> PoliciesOf(string province, IEnumerable<PolicySaid> said)
    {
        var latest = said.GroupBy(s => s.Key).ToDictionary(g => g.Key, g => g.MaxBy(s => s.RecordedAtUtc)!);
        PolicyNow Now(string key, string name, ListedPolicy? listed) => latest.GetValueOrDefault(key) is { } row
            ? new(key, name, listed, row.IsUsed, row.ChangedOn, row.TrainedSince, row.RepeatMonths, row.Note)
            : new(key, name, listed, true, null, null, null, null);
        var listed = ListedIn(province);
        return
        [
            .. listed.Select(p => Now(p.Key, NameOf(p.Key), p)),
            .. latest.Values
                .Where(s => s is { IsUsed: true, Title: not null } && listed.All(p => p.Key != s.Key))
                .OrderBy(s => s.Title, StringComparer.CurrentCultureIgnoreCase)
                .Select(s => Now(s.Key, s.Title!, null)),
        ];
    }

    /// <summary>
    /// From which day training counts, once a centre says this about a policy: from the change when staff
    /// have to be trained on it, and otherwise as before that change.
    /// </summary>
    public static DateOnly? TrainedSince(PolicyInput input, IEnumerable<PolicySaid> earlier)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (!input.IsUsed || input.ChangedOn is not { } changed)
        {
            return null;
        }
        return input.TrainAgain ? changed : earlier.Where(e => e.IsUsed && e.ChangedOn != changed).MaxBy(e => e.RecordedAtUtc)?.TrainedSince;
    }

    /// <summary>Where someone stands on a policy, given the days they were trained on it.</summary>
    public static TrainingState StateOf(PolicyNow policy, IReadOnlyCollection<DateOnly> trainedOn, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentNullException.ThrowIfNull(trainedOn);
        if (trainedOn.Count == 0)
        {
            return new(policy, null, TrainingNeed.Missing, null);
        }
        var last = trainedOn.Max();
        if (last < policy.TrainedSince)
        {
            return new(policy, last, TrainingNeed.Changed, null);
        }
        var againBy = policy.RepeatMonths is { } months ? last.AddMonths(months) : (DateOnly?)null;
        return new(policy, last, againBy < today ? TrainingNeed.Again : TrainingNeed.None, againBy);
    }

    /// <summary>What is wrong with a training to record, in the form's order, or nothing.</summary>
    public static IReadOnlyList<string> Check(TrainingInput input, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(input);
        var problems = new List<string>();
        if (input.HeldOn is not { } day)
        {
            problems.Add(Words.Of("Enter the day of the training."));
        }
        else if (day < Earliest)
        {
            problems.Add(Words.Of("Check the year: that day is too long ago."));
        }
        else if (day > today)
        {
            problems.Add(Words.Of("The day of the training can't be in the future."));
        }
        if (input.How?.Trim().Length > StaffTraining.MaxHowLength)
        {
            problems.Add(Words.Of("How it was done can be at most {0} characters.", StaffTraining.MaxHowLength));
        }
        if (input.StaffIds.Count == 0)
        {
            problems.Add(Words.Of("Tick who was trained."));
        }
        if (input.PolicyKeys.Count == 0)
        {
            problems.Add(Words.Of("Tick the policies it was about."));
        }
        return problems;
    }

    /// <summary>What is wrong with what a centre says about a policy, in the form's order, or nothing.</summary>
    /// <param name="policies">The centre's policies as they stand.</param>
    public static IReadOnlyList<string> Check(PolicyInput input, IReadOnlyList<PolicyNow> policies, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(policies);
        var problems = new List<string>();
        var policy = policies.FirstOrDefault(p => p.Key == input.Key);
        if (input.Key is not null && policy is null)
        {
            return [Words.Of("That policy is no longer on the list. Open the page again.")];
        }
        if (input.Key is null)
        {
            var title = input.Title?.Trim() ?? "";
            if (title.Length == 0)
            {
                problems.Add(Words.Of("Give the policy a name."));
            }
            else if (title.Length > CentrePolicy.MaxTitleLength)
            {
                problems.Add(Words.Of("The name can be at most {0} characters.", CentrePolicy.MaxTitleLength));
            }
            else if (policies.FirstOrDefault(p => string.Equals(p.Name, title, StringComparison.CurrentCultureIgnoreCase)) is { } same)
            {
                problems.Add(Words.Of("{0} is already on the list.", same.Name));
            }
            if (policies.Count(p => p.Listed is null) >= MaxOwnPolicies)
            {
                problems.Add(Words.Of("A centre can add at most {0} policies of its own.", MaxOwnPolicies));
            }
        }
        if (input.ChangedOn < Earliest)
        {
            problems.Add(Words.Of("Check the year: that day is too long ago."));
        }
        else if (input.ChangedOn > today)
        {
            problems.Add(Words.Of("The day it last changed can't be in the future."));
        }
        if (input is { IsUsed: false } && policy?.Listed is not null && string.IsNullOrWhiteSpace(input.Note))
        {
            problems.Add(Words.Of("Say why the centre has no such policy."));
        }
        if (input.Note?.Trim().Length > CentrePolicy.MaxNoteLength)
        {
            problems.Add(Words.Of("The note can be at most {0} characters.", CentrePolicy.MaxNoteLength));
        }
        if (input.RepeatMonths is not null && !Repeats.Contains(input.RepeatMonths))
        {
            problems.Add(Words.Of("Choose how often training is repeated from the list."));
        }
        return problems;
    }

    /// <summary>How often a centre can have training repeated, in months; null when only a change asks for it again.</summary>
    public static IReadOnlyList<int?> Repeats { get; } = [null, 6, 12, 24, 36];

    public static string RepeatText(int? months) => months switch
    {
        null => Words.Of("Only when the policy changes"),
        6 => Words.Of("Every 6 months"),
        12 => Words.Of("Every year"),
        { } some when some % 12 == 0 => Words.Of("Every {0} years", some / 12),
        { } some => Words.Of("Every {0} months", some),
    };

    public static string Day(DateOnly day) => Dates.Format(day, "MMMM d, yyyy");

    /// <summary>Where the province asks for the policy, and since when if that is still to come: "O. Reg. 137/15, s. 11(2), from January 1, 2027".</summary>
    public static string? SourceText(PolicyNow policy, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(policy);
        if (policy.Listed is not { } listed)
        {
            return null;
        }
        var source = listed.Section is { } section ? Words.Of("O. Reg. 137/15, s. {0}", section) : Words.Of("Child Care Licensing Handbook, September 2025, page 19");
        return listed.RequiredFrom is { } from && from > today ? Words.Of("{0}, from {1}", source, Day(from)) : source;
    }

    /// <summary>How a state reads after the policy's name: "trained November 3, 2026".</summary>
    public static string Text(TrainingState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return state switch
        {
            { Need: TrainingNeed.Changed, TrainedOn: { } day } => Words.Of("trained {0}, before the change of {1}", Day(day), Day(state.Policy.TrainedSince!.Value)),
            { Need: TrainingNeed.Again, TrainedOn: { } day } => Words.Of("trained {0}; it was due again by {1}", Day(day), Day(state.AgainBy!.Value)),
            { TrainedOn: { } day, AgainBy: { } again } => Words.Of("trained {0}; again by {1}", Day(day), Day(again)),
            { TrainedOn: { } day } => Words.Of("trained {0}", Day(day)),
            _ => Words.Of("not trained yet"),
        };
    }

    /// <summary>Where a person stands on the whole: "3 of 17 policies to do".</summary>
    public static string Text(PersonTraining person)
    {
        ArgumentNullException.ThrowIfNull(person);
        var (done, all) = (person.States.Count(s => !s.IsToDo), person.States.Count);
        if (!person.IsAsked)
        {
            return done == 0 ? Words.Of("not needed for their kind of staff") : Words.Of("trained on {0} of {1} policies; not needed for their kind of staff", done, all);
        }
        return person.StartsOn is { } first ? Words.Of("starts {0}; trained on {1} of {2} policies", Day(first), done, all)
            : all == 0 ? Words.Of("no policies on the list yet")
            : done == all ? Words.Of("trained on every policy")
            : all - done == 1 ? Words.Of("1 of {0} policies to do", all)
            : Words.Of("{0} of {1} policies to do", all - done, all);
    }

    /// <summary>Where a centre stands: "2 of 5 staff members have training to do."</summary>
    public static string Text(IReadOnlyCollection<PersonTraining> people)
    {
        ArgumentNullException.ThrowIfNull(people);
        var asked = people.Where(p => p is { IsAsked: true, StartsOn: null }).ToList();
        var toDo = asked.Count(p => p.ToDo.Count > 0);
        return asked.Count == 0 ? Words.Of("Nobody on staff has to be trained yet.")
            : asked[0].States.Count == 0 ? Words.Of("There are no policies on the list yet.")
            : toDo == 0 ? Words.Of("Everyone is trained on every policy.")
            : toDo == 1 ? Words.Of("1 of {0} staff members has training to do.", asked.Count)
            : Words.Of("{0} of {1} staff members have training to do.", toDo, asked.Count);
    }

    /// <summary>The record as a document for an inspector: what the PDF says, in order.</summary>
    public static IReadOnlyList<(IncidentPdfMaker.Style Style, string Text)> Parts(CentreTraining training)
    {
        ArgumentNullException.ThrowIfNull(training);
        var used = training.Policies.Where(p => p.IsUsed).ToList();
        var parts = new List<(IncidentPdfMaker.Style, string)>
        {
            (IncidentPdfMaker.Style.Title, Words.Of("Staff training on policies and procedures")),
            (IncidentPdfMaker.Style.Subtitle, Words.Of("{0}, {1}", training.CentreName, Day(training.Today))),
            (IncidentPdfMaker.Style.Text, Text(training.People)),
            (IncidentPdfMaker.Style.Heading, Words.Of("Who is trained")),
        };
        foreach (var person in training.People.Where(p => p.IsAsked || p.States.Any(s => s.TrainedOn is not null)))
        {
            parts.Add((IncidentPdfMaker.Style.Label, Words.Of("{0}, {1}: {2}", person.FullName, StaffService.KindText(person.Kind, training.Province).ToLowerInvariant(), Text(person))));
            if (string.Join("\n", Lines(person)) is { Length: > 0 } lines)
            {
                parts.Add((IncidentPdfMaker.Style.Text, lines));
            }
        }
        parts.Add((IncidentPdfMaker.Style.Heading, Words.Of("The policies")));
        parts.Add((IncidentPdfMaker.Style.Text, string.Join("\n", used.Select(p => PolicyLine(p, training.Today)))));
        if (training.Policies.Where(p => !p.IsUsed).ToList() is { Count: > 0 } unused)
        {
            parts.Add((IncidentPdfMaker.Style.Label, Words.Of("Not kept at this centre")));
            parts.Add((IncidentPdfMaker.Style.Text, string.Join("\n", unused.Select(p => Words.Of("{0}: {1}", p.Name, p.Note)))));
        }
        parts.Add((IncidentPdfMaker.Style.Heading, Words.Of("The trainings")));
        var held = training.Trainings.Where(t => t.TakenBackAtUtc is null).ToList();
        foreach (var row in held)
        {
            parts.Add((IncidentPdfMaker.Style.Label, row.How is null ? Day(row.HeldOn) : Words.Of("{0}: {1}", Day(row.HeldOn), row.How)));
            parts.Add((IncidentPdfMaker.Style.Text, Words.Of("Who: {0}", string.Join(", ", row.People)) + "\n" + Words.Of("About: {0}", string.Join(", ", row.Policies))
                + "\n" + Words.Of("Recorded by {0}.", row.RecordedByName)));
        }
        if (held.Count == 0)
        {
            parts.Add((IncidentPdfMaker.Style.Text, Words.Of("None recorded yet.")));
        }
        return parts;
    }

    /// <summary>
    /// Where a person stands in the document, a line for each day they were trained and what is to do first:
    /// "Not trained yet: Giving medication, Sleep supervision". What nobody asks of them isn't listed as missing.
    /// </summary>
    private static IEnumerable<string> Lines(PersonTraining person)
    {
        var toDo = person.ToDo;
        return person.States
            .Where(s => s.TrainedOn is not null || toDo.Contains(s))
            .OrderByDescending(toDo.Contains)
            .ThenByDescending(s => s.TrainedOn ?? DateOnly.MaxValue)
            .GroupBy(Text)
            .Select(g => Words.Of("{0}: {1}", char.ToUpper(g.Key[0], CultureInfo.CurrentCulture) + g.Key[1..], string.Join(", ", g.Select(s => s.Policy.Name))));
    }

    /// <summary>"Sleep supervision (O. Reg. 137/15, s. 33.1(2)(c)), last changed November 3, 2026".</summary>
    private static string PolicyLine(PolicyNow policy, DateOnly today)
    {
        var name = SourceText(policy, today) is { } source ? $"{policy.Name} ({source})" : policy.Name;
        return policy.ChangedOn is { } changed ? Words.Of("{0}, last changed {1}", name, Day(changed)) : name;
    }
}
