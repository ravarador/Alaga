using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Alaga.Ratios;
using Alaga.Ratios.Localization;
using Alaga.Web.Incidents;
using Alaga.Web.Localization;
using Alaga.Web.Staff;

namespace Alaga.UnitTests;

/// <summary>
/// Gaps in the plan, task 1: which policies each province's staff are trained on, who has to be, and when
/// a training no longer counts.
/// </summary>
public class TrainingRulesTests
{
    private static readonly DateOnly Today = new(2026, 12, 23);

    private static readonly DateOnly NewYear = new(2027, 1, 1);

    private static PolicySaid Said(string key, DateTimeOffset at, bool isUsed = true, DateOnly? changedOn = null, DateOnly? trainedSince = null, int? repeat = null, string? title = null, string? note = null) =>
        new(key, title, isUsed, changedOn, trainedSince, repeat, note, at);

    private static DateTimeOffset At(int day) => new(2026, 11, day, 15, 0, 0, TimeSpan.Zero);

    private static PolicyNow Policy(DateOnly? trainedSince = null, int? repeat = null) =>
        new("sleep", TrainingRules.NameOf("sleep"), TrainingRules.ListedIn(Provinces.Ontario).Single(p => p.Key == "sleep"), true, trainedSince, trainedSince, repeat, null);

    private static PersonTraining Person(StaffKind kind, DateOnly? startsOn, params TrainingState[] states) =>
        new(Guid.NewGuid(), "Grace Mensah", kind, startsOn, TrainingRules.IsAsked(kind), states);

    [Fact]
    public void Ontario_HasSeventeenPolicies_TwoOfThemFrom2027_AndAlbertaFour()
    {
        var ontario = TrainingRules.ListedIn(Provinces.Ontario);
        Assert.Equal(17, ontario.Count);
        Assert.Equal(["supervision", "missing-child"], ontario.Where(p => p.RequiredFrom == NewYear).Select(p => p.Key));
        Assert.All(ontario, p => Assert.NotNull(p.Section));
        var alberta = TrainingRules.ListedIn(Provinces.Alberta);
        Assert.Equal(["child-guidance", "emergencies", "staff-screening", "staff-under-18"], alberta.Select(p => p.Key));
        Assert.All(TrainingRules.PoliciesOf(Provinces.Alberta, []), p => Assert.Equal("Child Care Licensing Handbook, September 2025, page 19", TrainingRules.SourceText(p, Today)));
        Assert.Empty(TrainingRules.ListedIn("BC"));

        // Each has a key a training can hold and a name of its own, in both languages.
        foreach (var list in new[] { ontario, alberta })
        {
            Assert.Equal(list.Count, list.Select(p => p.Key).Distinct().Count());
            foreach (var language in new[] { Languages.English, Languages.French })
            {
                var names = Languages.In(language, () => list.Select(p => TrainingRules.NameOf(p.Key)).ToList());
                Assert.Equal(list.Count, names.Distinct().Count());
                Assert.DoesNotContain(list, p => names.Contains(p.Key));
            }
            Assert.All(list, p => Assert.True(p.Key.Length <= CentrePolicy.MaxKeyLength && !p.Key.Contains(' ')));
        }
        // Every one of them, and all a centre can add, fit in one training.
        var own = Enumerable.Range(0, TrainingRules.MaxOwnPolicies).Select(_ => TrainingRules.NewOwnKey()).ToList();
        Assert.All(own, k => Assert.InRange(k.Length, 1, CentrePolicy.MaxKeyLength));
        Assert.InRange(string.Join(' ', ontario.Select(p => p.Key).Concat(own)).Length, 1, StaffTraining.MaxPoliciesLength);
    }

    [Fact]
    public void Ontario_AsksForIt_FromJanuary1_2027_AndNobodyElseDoes()
    {
        // O. Reg. 137/15, s. 58(1.1), added by O. Reg. 197/26.
        Assert.False(TrainingRules.IsRequired(Provinces.Ontario, new DateOnly(2026, 12, 31)));
        Assert.True(TrainingRules.IsRequired(Provinces.Ontario, NewYear));
        Assert.False(TrainingRules.IsRequired(Provinces.Alberta, new DateOnly(2030, 1, 1)));
        Assert.StartsWith("From January 1, 2027, Ontario asks", TrainingRules.Asks(Provinces.Ontario, Today));
        Assert.StartsWith("Ontario asks", TrainingRules.Asks(Provinces.Ontario, NewYear));
        Assert.Contains("page 19", TrainingRules.Asks(Provinces.Alberta, Today));

        var supervision = TrainingRules.PoliciesOf(Provinces.Ontario, []).Single(p => p.Key == "supervision");
        Assert.Equal("O. Reg. 137/15, s. 11(2), from January 1, 2027", TrainingRules.SourceText(supervision, Today));
        Assert.Equal("O. Reg. 137/15, s. 11(2)", TrainingRules.SourceText(supervision, NewYear));
    }

    [Fact]
    public void EmployeesAreAsked_AndVolunteersAndStudentsOnPlacementAreNot()
    {
        Assert.Equal(
            [StaffKind.Employee, StaffKind.Supervisor, StaffKind.StudentEmployee, StaffKind.Other],
            new[] { StaffKind.Employee, StaffKind.Supervisor, StaffKind.StudentEmployee, StaffKind.StudentOrVolunteer, StaffKind.ResourceConsultant, StaffKind.DutyParent, StaffKind.Other }
                .Where(TrainingRules.IsAsked));

        var missing = new TrainingState(Policy(), null, TrainingNeed.Missing, null);
        Assert.Single(Person(StaffKind.Employee, null, missing).ToDo);
        Assert.Empty(Person(StaffKind.StudentOrVolunteer, null, missing).ToDo);
        // Nothing is asked of somebody before their first day.
        Assert.Empty(Person(StaffKind.Employee, Today.AddDays(5), missing).ToDo);
    }

    [Fact]
    public void ThePolicies_AreTheProvincesListWithWhatTheCentreSaidLast_ThenItsOwnByName()
    {
        var policies = TrainingRules.PoliciesOf(Provinces.Alberta,
        [
            Said("emergencies", At(2), changedOn: new(2026, 11, 1), trainedSince: new(2026, 11, 1), repeat: 12, note: "New meeting point"),
            Said("emergencies", At(9), changedOn: new(2026, 11, 8), trainedSince: new(2026, 11, 1), repeat: 24),
            Said("staff-under-18", At(3), isUsed: false, note: "Nobody under 18 works here"),
            Said("own-2", At(4), title: "Snow days"), Said("own-1", At(5), title: "Allergy-safe baking"),
            Said("own-3", At(4), title: "Old rules"), Said("own-3", At(6), title: "Old rules", isUsed: false),
        ]);
        Assert.Equal(["Child guidance", "Emergencies", "Screening staff and volunteers", "Staff who are 16 or 17", "Allergy-safe baking", "Snow days"], policies.Select(p => p.Name));
        var emergencies = policies[1];
        Assert.Equal((new DateOnly(2026, 11, 8), new DateOnly(2026, 11, 1), 24, null), (emergencies.ChangedOn!.Value, emergencies.TrainedSince!.Value, emergencies.RepeatMonths!.Value, emergencies.Note));
        Assert.False(emergencies.ChangeNeedsTraining);
        Assert.Equal((false, "Nobody under 18 works here"), (policies[3].IsUsed, policies[3].Note));
        Assert.Null(TrainingRules.SourceText(policies[4], Today));
    }

    [Fact]
    public void AChangeStaffNeedTrainingOn_SetsFromWhenTrainingCounts_AndAnotherChangeKeepsIt()
    {
        PolicyInput Changed(DateOnly? on, bool trainAgain, bool isUsed = true) => new("sleep", null, isUsed, on, trainAgain, null, null);
        var nov3 = new DateOnly(2026, 11, 3);
        var nov20 = new DateOnly(2026, 11, 20);

        Assert.Equal(nov3, TrainingRules.TrainedSince(Changed(nov3, true), []));
        Assert.Null(TrainingRules.TrainedSince(Changed(nov3, false), []));
        Assert.Null(TrainingRules.TrainedSince(Changed(null, true), [Said("sleep", At(3), changedOn: nov3, trainedSince: nov3)]));

        // A small change after one that mattered: training still counts from the one that mattered.
        IReadOnlyList<PolicySaid> earlier = [Said("sleep", At(3), changedOn: nov3, trainedSince: nov3)];
        Assert.Equal(nov3, TrainingRules.TrainedSince(Changed(nov20, false), earlier));
        // Said again for the same change, now without training: back to what stood before that change.
        IReadOnlyList<PolicySaid> both = [.. earlier, Said("sleep", At(20), changedOn: nov20, trainedSince: nov20)];
        Assert.Equal(nov3, TrainingRules.TrainedSince(Changed(nov20, false), both));
        // Left off the list for a while in between.
        IReadOnlyList<PolicySaid> paused = [.. earlier, Said("sleep", At(10), isUsed: false)];
        Assert.Equal(nov3, TrainingRules.TrainedSince(Changed(nov20, false), paused));
        Assert.Null(TrainingRules.TrainedSince(Changed(nov20, true, isUsed: false), both));
    }

    [Fact]
    public void ATrainingCounts_UntilThePolicyChanges_OrTheCentresOwnTimeIsUp()
    {
        var none = TrainingRules.StateOf(Policy(), [], Today);
        Assert.Equal((TrainingNeed.Missing, "not trained yet"), (none.Need, TrainingRules.Text(none)));

        var trained = TrainingRules.StateOf(Policy(), [new(2025, 3, 1), new(2026, 11, 3)], Today);
        Assert.Equal((TrainingNeed.None, "trained November 3, 2026"), (trained.Need, TrainingRules.Text(trained)));

        // Trained on the day of the change counts; the day before doesn't.
        Assert.Equal(TrainingNeed.None, TrainingRules.StateOf(Policy(trainedSince: new(2026, 11, 3)), [new(2026, 11, 3)], Today).Need);
        var changed = TrainingRules.StateOf(Policy(trainedSince: new(2026, 11, 4)), [new(2026, 11, 3)], Today);
        Assert.Equal((TrainingNeed.Changed, "trained November 3, 2026, before the change of November 4, 2026"), (changed.Need, TrainingRules.Text(changed)));

        // Every year: up to and including the day a year later.
        var yearly = TrainingRules.StateOf(Policy(repeat: 12), [Today.AddYears(-1)], Today);
        Assert.Equal((TrainingNeed.None, Today, "trained December 23, 2025; again by December 23, 2026"), (yearly.Need, yearly.AgainBy!.Value, TrainingRules.Text(yearly)));
        var late = TrainingRules.StateOf(Policy(repeat: 12), [Today.AddYears(-1).AddDays(-1)], Today);
        Assert.Equal((TrainingNeed.Again, "trained December 22, 2025; it was due again by December 22, 2026"), (late.Need, TrainingRules.Text(late)));
    }

    [Fact]
    public void ATraining_NeedsItsDay_ItsPeople_AndItsPolicies()
    {
        IReadOnlyList<Guid> grace = [Guid.NewGuid()];
        Assert.Equal(["Enter the day of the training.", "Tick who was trained.", "Tick the policies it was about."],
            TrainingRules.Check(new TrainingInput(null, null, [], []), Today));
        Assert.Equal(["The day of the training can't be in the future."], TrainingRules.Check(new TrainingInput(Today.AddDays(1), null, grace, ["sleep"]), Today));
        Assert.Equal(["Check the year: that day is too long ago."], TrainingRules.Check(new TrainingInput(new(26, 12, 22), null, grace, ["sleep"]), Today));
        Assert.Equal([$"How it was done can be at most {StaffTraining.MaxHowLength} characters."],
            TrainingRules.Check(new TrainingInput(Today, new string('a', StaffTraining.MaxHowLength + 1), grace, ["sleep"]), Today));
        Assert.Empty(TrainingRules.Check(new TrainingInput(Today, " Staff meeting ", grace, ["sleep", "fire"]), Today));
    }

    [Fact]
    public void APolicy_NeedsANameOfItsOwn_AndAReasonWhenTheCentreHasNone()
    {
        var policies = TrainingRules.PoliciesOf(Provinces.Ontario, [Said("own-1", At(1), title: "Snow days")]);
        IReadOnlyList<string> Check(PolicyInput input) => TrainingRules.Check(input, policies, Today);
        PolicyInput New(string? title) => new(null, title, true, null, false, null, null);

        Assert.Equal(["Give the policy a name."], Check(New("  ")));
        Assert.Equal([$"The name can be at most {CentrePolicy.MaxTitleLength} characters."], Check(New(new string('a', CentrePolicy.MaxTitleLength + 1))));
        Assert.Equal(["Snow days is already on the list."], Check(New(" snow DAYS ")));
        Assert.Equal(["Sleep supervision is already on the list."], Check(New("Sleep supervision")));
        Assert.Empty(Check(New("Winter outings")));

        Assert.Equal(["Say why the centre has no such policy."], Check(new("waiting-list", null, false, null, false, null, " ")));
        Assert.Empty(Check(new("waiting-list", null, false, null, false, null, "We keep no waiting list")));
        // One of the centre's own just goes.
        Assert.Empty(Check(new("own-1", null, false, null, false, null, null)));
        Assert.Equal(["That policy is no longer on the list. Open the page again."], Check(new("own-9", null, true, null, false, null, null)));

        Assert.Equal(["The day it last changed can't be in the future."], Check(new("sleep", null, true, Today.AddDays(1), true, null, null)));
        Assert.Equal(["Check the year: that day is too long ago."], Check(new("sleep", null, true, new(26, 1, 2), true, null, null)));
        Assert.Equal([$"The note can be at most {CentrePolicy.MaxNoteLength} characters.", "Choose how often training is repeated from the list."],
            Check(new("sleep", null, true, Today, true, 7, new string('n', CentrePolicy.MaxNoteLength + 1))));
        Assert.Empty(Check(new("sleep", null, true, Today, true, 12, "Checks every 10 minutes")));

        var full = TrainingRules.PoliciesOf(Provinces.Ontario, Enumerable.Range(1, TrainingRules.MaxOwnPolicies).Select(n => Said($"own-{n}", At(1), title: $"Policy {n}")));
        Assert.Equal([$"A centre can add at most {TrainingRules.MaxOwnPolicies} policies of its own."], TrainingRules.Check(New("One more"), full, Today));
    }

    [Fact]
    public void WhereAPersonAndACentreStand_ReadAsSentences()
    {
        var done = TrainingRules.StateOf(Policy(), [Today], Today);
        var missing = TrainingRules.StateOf(Policy(), [], Today);
        Assert.Equal("trained on every policy", TrainingRules.Text(Person(StaffKind.Employee, null, done, done)));
        Assert.Equal("1 of 2 policies to do", TrainingRules.Text(Person(StaffKind.Employee, null, done, missing)));
        Assert.Equal("2 of 2 policies to do", TrainingRules.Text(Person(StaffKind.Employee, null, missing, missing)));
        Assert.Equal("starts January 4, 2027; trained on 1 of 2 policies", TrainingRules.Text(Person(StaffKind.Employee, new(2027, 1, 4), done, missing)));
        Assert.Equal("not needed for their kind of staff", TrainingRules.Text(Person(StaffKind.DutyParent, null, missing)));
        Assert.Equal("trained on 1 of 2 policies; not needed for their kind of staff", TrainingRules.Text(Person(StaffKind.StudentOrVolunteer, null, done, missing)));
        Assert.Equal("no policies on the list yet", TrainingRules.Text(Person(StaffKind.Employee, null)));

        Assert.Equal("Nobody on staff has to be trained yet.", TrainingRules.Text([Person(StaffKind.StudentOrVolunteer, null, missing), Person(StaffKind.Employee, Today.AddDays(9), missing)]));
        Assert.Equal("Everyone is trained on every policy.", TrainingRules.Text([Person(StaffKind.Employee, null, done), Person(StaffKind.StudentOrVolunteer, null, missing)]));
        Assert.Equal("1 of 2 staff members has training to do.", TrainingRules.Text([Person(StaffKind.Employee, null, done), Person(StaffKind.Other, null, missing)]));
        Assert.Equal("2 of 2 staff members have training to do.", TrainingRules.Text([Person(StaffKind.Supervisor, null, missing), Person(StaffKind.Other, null, missing)]));
        Assert.Equal("There are no policies on the list yet.", TrainingRules.Text([Person(StaffKind.Employee, null)]));

        Assert.Equal(["Only when the policy changes", "Every 6 months", "Every year", "Every 2 years", "Every 3 years"], TrainingRules.Repeats.Select(TrainingRules.RepeatText));
        Assert.Equal(
            ["2 politiques sur 2 à faire", "formation du 23 décembre 2026", "Supervision du sommeil"],
            Languages.In(Languages.French, () => new[] { TrainingRules.Text(Person(StaffKind.Employee, null, missing, missing)), TrainingRules.Text(done), TrainingRules.NameOf("sleep") }));
    }

    [Fact]
    public void TheRecordForAnInspector_NamesEveryoneAsked_EachPolicyAndEachTraining()
    {
        var policies = TrainingRules.PoliciesOf(Provinces.Alberta,
            [Said("emergencies", At(2), changedOn: new(2026, 11, 1), trainedSince: new(2026, 11, 1)), Said("staff-under-18", At(3), isUsed: false, note: "Nobody under 18 works here")]);
        var used = policies.Where(p => p.IsUsed).ToList();
        PersonTraining Of(string name, StaffKind kind, params DateOnly[] days) =>
            new(Guid.NewGuid(), name, kind, null, TrainingRules.IsAsked(kind), used.Select(p => TrainingRules.StateOf(p, days, Today)).ToList());
        var parts = TrainingRules.Parts(new CentreTraining(
            Guid.NewGuid(), "Bow River Early Learning", Provinces.Alberta, "America/Edmonton", Today, policies,
            [
                Of("Priya Nair", StaffKind.Supervisor, new DateOnly(2026, 11, 3)), Of("Sophie Lam", StaffKind.Employee), Of("Val Olunteer", StaffKind.StudentOrVolunteer),
                Of("Elena Popov", StaffKind.Employee, new DateOnly(2026, 10, 1)),
                new PersonTraining(Guid.NewGuid(), "Ivy Placement", StaffKind.StudentOrVolunteer, null, false,
                    [TrainingRules.StateOf(used[0], [new DateOnly(2026, 11, 3)], Today), TrainingRules.StateOf(used[1], [], Today)]),
            ],
            [
                new TrainingRow(Guid.NewGuid(), new(2026, 11, 3), "Staff meeting", ["Priya Nair"], ["Child guidance", "Emergencies"], At(3), "Dana Director", null, null),
                new TrainingRow(Guid.NewGuid(), new(2026, 11, 2), null, ["Sophie Lam"], ["Emergencies"], At(2), "Dana Director", At(4), "Dana Director"),
            ]));

        Assert.Equal((IncidentPdfMaker.Style.Title, "Staff training on policies and procedures"), parts[0]);
        Assert.Equal((IncidentPdfMaker.Style.Subtitle, "Bow River Early Learning, December 23, 2026"), parts[1]);
        var text = string.Join("\n", parts.Select(p => p.Text));
        Assert.Contains("2 of 3 staff members have training to do.", text);
        // A line for each day of training, and what is to do before what is done.
        Assert.Contains("Priya Nair, program supervisor: trained on every policy\nTrained November 3, 2026: Child guidance, Emergencies, Screening staff and volunteers\n", text);
        Assert.Contains("Sophie Lam, employee: 3 of 3 policies to do\nNot trained yet: Child guidance, Emergencies, Screening staff and volunteers\n", text);
        Assert.Contains(
            "Elena Popov, employee: 1 of 3 policies to do\nTrained October 1, 2026, before the change of November 1, 2026: Emergencies\n"
                + "Trained October 1, 2026: Child guidance, Screening staff and volunteers\n",
            text);
        // What nobody asks of a student isn't listed as missing.
        Assert.Contains("Ivy Placement, student or volunteer (not an employee): trained on 1 of 2 policies; not needed for their kind of staff\nTrained November 3, 2026: Child guidance\nThe policies\n", text);
        // A volunteer nobody trained isn't in it, nor is a training that was removed.
        Assert.DoesNotContain("Val Olunteer", text);
        Assert.DoesNotContain("November 2, 2026", text);
        Assert.Contains("Emergencies (Child Care Licensing Handbook, September 2025, page 19), last changed November 1, 2026", text);
        Assert.Contains("Not kept at this centre\nStaff who are 16 or 17: Nobody under 18 works here", text);
        Assert.Contains("November 3, 2026: Staff meeting\nWho: Priya Nair\nAbout: Child guidance, Emergencies\nRecorded by Dana Director.", text);
    }

    [Fact]
    public void TheDemoCentres_ShowEachThingATrainingCanBe()
    {
        IReadOnlyList<PersonTraining> Ontario()
        {
            var changed = Today.AddDays(2 - DemoData.Occurrences[0].DaysAgo);
            var policies = TrainingRules.PoliciesOf(Provinces.Ontario, [Said("playground", At(1), changedOn: changed, trainedSince: changed, note: DemoData.PlaygroundPolicyNote)]);
            Assert.All(DemoData.Trainings.SelectMany(t => t.PolicyKeys), k => Assert.Contains(policies, p => p.Key == k));
            return DemoData.Staff.Select(s => new PersonTraining(s.Id, s.FullName, s.Kind, null, TrainingRules.IsAsked(s.Kind), policies.Select(p => TrainingRules.StateOf(
                p, DemoData.Trainings.Where(t => t.People.Contains(s) && t.PolicyKeys.Contains(p.Key)).Select(t => Today.AddDays(-t.DaysAgo)).ToList(), Today)).ToList())).ToList();
        }
        var ontario = Ontario();
        Assert.Equal("5 of 5 staff members have training to do.", TrainingRules.Text(ontario));
        Assert.Equal(
            ["Grace Mensah: 2 of 17 policies to do", "Liam Fraser: 2 of 17 policies to do", "Amara Osei: 2 of 17 policies to do", "Jordan Lee: 4 of 17 policies to do",
                "Sam Rivera: not needed for their kind of staff", "Rosa Bianchi: 3 of 17 policies to do"],
            ontario.Select(p => $"{p.FullName}: {TrainingRules.Text(p)}"));
        Assert.Equal([TrainingNeed.Missing, TrainingNeed.Missing, TrainingNeed.Changed], ontario.Single(p => p.FullName == "Rosa Bianchi").ToDo.Select(s => s.Need));

        var alberta = TrainingRules.PoliciesOf(Provinces.Alberta, []);
        Assert.All(CalgaryDemoData.Trainings.SelectMany(t => t.PolicyKeys), k => Assert.Contains(alberta, p => p.Key == k));
        var calgary = CalgaryDemoData.Staff.Select(s => new PersonTraining(s.Id, s.FullName, s.Kind, null, TrainingRules.IsAsked(s.Kind), alberta.Select(p => TrainingRules.StateOf(
            p, CalgaryDemoData.Trainings.Where(t => t.People.Contains(s) && t.PolicyKeys.Contains(p.Key)).Select(t => Today.AddDays(-t.DaysAgo)).ToList(), Today)).ToList())).ToList();
        Assert.Equal("1 of 9 staff members has training to do.", TrainingRules.Text(calgary));
        Assert.Equal("2 of 4 policies to do", TrainingRules.Text(calgary.Single(p => p.FullName == "Sophie Lam")));

        // Nobody is trained before their first day, and every id is used once.
        Assert.All(CalgaryDemoData.Trainings, t => Assert.All(t.People, p => Assert.InRange(t.DaysAgo, 0, p.StartedDaysAgo)));
        var ids = DemoData.Trainings.SelectMany(t => t.People.Select(t.PersonId).Append(t.Id)).Append(DemoData.PlaygroundPolicyId)
            .Concat(CalgaryDemoData.Trainings.SelectMany(t => t.People.Select(t.PersonId).Append(t.Id))).ToList();
        Assert.Equal(ids.Count, ids.Distinct().Count());
    }
}
