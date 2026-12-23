using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Alaga.Ratios;
using Alaga.Shared.Classroom;
using Alaga.Web.Auditing;
using Alaga.Web.IndividualPlans;
using Alaga.Web.Localization;
using Alaga.Web.Printing;
using Alaga.Web.Setup;
using UglyToad.PdfPig;

namespace Alaga.UnitTests;

/// <summary>
/// Gaps in the plan, task 6: individualized plans for severe allergies and medical needs. What a plan has to
/// say in each province, how long a parent's agreement and the medication are good for, which children the
/// health alerts say need one, and the words on the screens, in the emails, on paper and in the audit log.
/// </summary>
public class IndividualPlanTests
{
    private static readonly DateOnly Today = new(2027, 1, 4);
    private static readonly TimeZoneInfo Toronto = CentreTime.Zone("America/Toronto");

    private static readonly IndividualPlanContent Peanuts = new(
        SevereAllergy: true, MedicalNeed: false, "Anaphylactic allergy to peanuts", "Hives, swelling lips, trouble breathing",
        "1. Give the EpiPen Jr in the thigh.\n2. Call 911.\n3. Call her parents.", "EpiPen Jr, in the red bag by the door", "Staff, in the red bag",
        "No nuts in the room", Away: "The red bag comes along");

    private static readonly IndividualPlanContent Asthma = new(
        SevereAllergy: false, MedicalNeed: true, "Asthma", "Coughing, short of breath", "Two puffs of the blue inhaler. Better in 10 minutes? If not, call 911.",
        "Blue inhaler, on the top shelf", "Staff only", "Indoors when it is colder than -15", "Spacer with a mask: over the nose and mouth",
        "An educator helps with the inhaler before outdoor play");

    private static IndividualPlanAgreed Signed(DateOnly on, string by = "Ana Santos", string? relationship = "Mother", string? typedInBy = null, int minute = 0) =>
        new(on, new DateTimeOffset(on.Year, on.Month, on.Day, 20, minute, 0, TimeSpan.Zero), by, typedInBy is null ? relationship : null, typedInBy);

    private static string? Check(IndividualPlanContent content, string province = Provinces.Alberta) => IndividualPlanRules.Check(IndividualPlanRules.Tidy(content), province);

    [Fact]
    public void APlan_SaysWhatTheChildHas_TheSigns_AndWhatStaffDo()
    {
        foreach (var province in new[] { Provinces.Ontario, Provinces.Alberta, "BC" })
        {
            Assert.Null(Check(Peanuts, province));
            Assert.Null(Check(Asthma, province));
            Assert.Null(Check(Asthma with { SevereAllergy = true }, province));
            Assert.Equal("Choose what the plan is for.", Check(Peanuts with { SevereAllergy = false }, province));
            Assert.Equal("Say what the child has, for example an anaphylactic allergy to peanuts.", Check(Peanuts with { Condition = "  " }, province));
            Assert.Equal("Say which signs staff watch for.", Check(Peanuts with { Signs = "\n" }, province));
            Assert.Equal("Say what staff do when it happens.", Check(Peanuts with { Steps = "" }, province));
        }
    }

    [Fact]
    public void Ontario_AsksWhoCarriesTheMedication_AndForAMedicalNeed_WhatPreventsItAndWhatHelps()
    {
        // O. Reg. 137/15, s. 39(2)(a.1) and s. 39.1(3)(a), (b.1) and (d).
        Assert.Equal("Say who may carry the medication, or that nobody does. Ontario asks for it in the plan.", Check(Peanuts with { CarriedBy = " " }, Provinces.Ontario));
        Assert.Null(Check(Peanuts with { Medication = null, CarriedBy = null }, Provinces.Ontario));
        Assert.Equal("Say what staff do to prevent it. Ontario asks for it in a plan for a medical need.", Check(Asthma with { Prevention = null }, Provinces.Ontario));
        Assert.Equal("Say what help the child gets at the centre. Ontario asks for it in a plan for a medical need.", Check(Asthma with { Supports = null }, Provinces.Ontario));
        // A plan for a severe allergy alone doesn't need these two.
        Assert.Null(Check(Peanuts with { Prevention = null, Supports = null }, Provinces.Ontario));

        // Alberta's regulation names none of them.
        Assert.Null(Check(Peanuts with { CarriedBy = null }));
        Assert.Null(Check(Asthma with { Prevention = null, Supports = null }));
    }

    [Fact]
    public void APartThatIsTooLong_IsNamed()
    {
        var most = new string('x', IndividualPlanRules.MaxTextLength);
        Assert.Null(Check(Peanuts with { Steps = most }));
        Assert.Equal("\"What staff do\" is longer than 2000 characters.", Check(Peanuts with { Steps = most + "x" }));
        Assert.Equal("\"Allergy or medical need\" is longer than 300 characters.", Check(Peanuts with { Condition = new string('x', 301) }));
        Assert.Equal("\"Who may carry it\" is longer than 300 characters.", Check(Peanuts with { CarriedBy = new string('x', 301) }));
        Assert.Equal("\"Good to know\" is longer than 2000 characters.", Check(Peanuts with { Note = most + "x" }));
    }

    [Fact]
    public void WhatIsTyped_IsKeptWithoutTheSpacesAroundIt_AndItsLinesStayLines()
    {
        var typed = Peanuts with { Condition = "  Anaphylactic allergy to peanuts ", Steps = "\r\n1. Give the EpiPen Jr in the thigh.  \r\n2. Call 911.\r\n3. Call her parents.\r\n\r\n", Devices = "  ", Note = "\n" };
        Assert.Equal(Peanuts, IndividualPlanRules.Tidy(typed));
        Assert.Equal(Asthma, IndividualPlanRules.Tidy(Asthma));
    }

    [Fact]
    public void AnAgreement_IsGoodForAYear_AndIsAskedForAgainInItsLastMonth()
    {
        var signed = Signed(new(2026, 1, 5));
        Assert.Equal(Today, IndividualPlanRules.AgreedUntil(signed.SignedOn));
        Assert.True(IndividualPlanRules.IsAgreed(signed, Today));
        Assert.False(IndividualPlanRules.IsAgreed(signed, Today.AddDays(1)));
        Assert.False(IndividualPlanRules.IsAgreed(null, Today));

        Assert.True(IndividualPlanRules.IsAwaited(null, Today));
        Assert.True(IndividualPlanRules.IsAwaited(signed, Today.AddDays(1)));
        Assert.True(IndividualPlanRules.IsAwaited(signed, Today));
        Assert.True(IndividualPlanRules.IsAwaited(signed, Today.AddDays(-30)));
        Assert.False(IndividualPlanRules.IsAwaited(signed, Today.AddDays(-31)));
        // Signed on a leap day.
        Assert.Equal(new DateOnly(2029, 2, 27), IndividualPlanRules.AgreedUntil(new(2028, 2, 29)));
    }

    [Fact]
    public void TheLastOneSigned_Counts()
    {
        Assert.Null(IndividualPlanRules.Latest([]));
        var first = Signed(new(2026, 1, 5));
        var again = Signed(Today, "Marco Santos", "Father");
        Assert.Equal(again, IndividualPlanRules.Latest([first, again]));
        var later = Signed(Today, minute: 5);
        Assert.Equal(later, IndividualPlanRules.Latest([later, again, first]));
        // A form signed before and typed in after doesn't stand over it.
        var form = Signed(new(2026, 6, 1), typedInBy: "Olive") with { RecordedAtUtc = new(2027, 1, 9, 20, 0, 0, TimeSpan.Zero) };
        Assert.Equal(again, IndividualPlanRules.Latest([form, again]));
    }

    [Fact]
    public void NewMedication_IsAskedFor_AMonthBeforeItExpires()
    {
        Assert.False(IndividualPlanRules.IsExpiring(null, Today));
        Assert.False(IndividualPlanRules.IsExpired(null, Today));
        Assert.False(IndividualPlanRules.IsExpiring(Today.AddDays(31), Today));
        Assert.True(IndividualPlanRules.IsExpiring(Today.AddDays(30), Today));
        // It is good on the day that is printed on it.
        Assert.False(IndividualPlanRules.IsExpired(Today, Today));
        Assert.True(IndividualPlanRules.IsExpired(Today.AddDays(-1), Today));

        Assert.Equal("The medication expires on January 4, 2027: ask the parent for a new one.", IndividualPlanWords.ExpiryText(Today, Today));
        Assert.Equal("The medication expired on January 3, 2027: ask the parent for a new one.", IndividualPlanWords.ExpiryText(Today.AddDays(-1), Today));
    }

    [Fact]
    public void APlan_ReadsTheSameEverywhere_FirstWhatStaffNeedWhenItHappens()
    {
        Assert.Equal(
            [
                ("Allergy or medical need", "Anaphylactic allergy to peanuts"), ("Signs to watch for", "Hives, swelling lips, trouble breathing"),
                ("What staff do", "1. Give the EpiPen Jr in the thigh.\n2. Call 911.\n3. Call her parents."),
                ("Medication", "EpiPen Jr, in the red bag by the door\nIt expires on March 31, 2027."), ("Who may carry it", "Staff, in the red bag"),
                ("Prevention", "No nuts in the room"), ("In an evacuation or on an outing", "The red bag comes along"),
            ],
            IndividualPlanWords.Parts(Peanuts, new DateOnly(2027, 3, 31)));
        Assert.Equal(
            ["Medical devices", "Prevention", "Help at the centre", "Health professional consulted", "Good to know"],
            IndividualPlanWords.Besides(Asthma with { Consulted = "Dr. Lee", Note = "He is shy about it" }).Select(p => p.Heading));
        // Without medication, a date says nothing.
        Assert.DoesNotContain(IndividualPlanWords.Parts(Peanuts with { Medication = null }, Today), p => p.Text.Contains("expires", StringComparison.Ordinal));

        Assert.Equal("A severe allergy (anaphylaxis)", IndividualPlanWords.For(Peanuts));
        Assert.Equal("A medical need", IndividualPlanWords.For(Asthma));
        Assert.Equal("A severe allergy (anaphylaxis), and a medical need", IndividualPlanWords.For(Asthma with { SevereAllergy = true }));

        Assert.Equal("I went through this plan for Maya and agree to it. Staff may give the medication in it, as the plan says.", IndividualPlanWords.Statement("Maya", hasMedication: true));
        Assert.Equal("I went through this plan for Maya and agree to it.", IndividualPlanWords.Statement("Maya", hasMedication: false));

        var signed = Signed(new(2026, 1, 5));
        Assert.Equal("No parent has agreed to it yet.", IndividualPlanWords.Standing(null, Today));
        Assert.Equal("Agreed: Ana Santos (Mother), in the app on January 5, 2026.", IndividualPlanWords.Standing(signed, Today));
        Assert.Equal("It is over a year since a parent agreed to it: Ana Santos (Mother), in the app on January 5, 2026.", IndividualPlanWords.Standing(signed, Today.AddDays(1)));
        Assert.Equal("Agreed: Marco Santos, on paper on January 4, 2027 (typed in by Olive).", IndividualPlanWords.Standing(Signed(Today, "Marco Santos", typedInBy: "Olive"), Today));
    }

    private static HealthAlert Alert(HealthAlertKind kind, string name, bool severe = false, string? instructions = null) =>
        new() { Kind = kind, Name = name, IsSevere = severe, Instructions = instructions };

    [Fact]
    public void TheHealthAlerts_SayWhoNeedsAPlan_AndWhatItStartsWith()
    {
        var peanuts = Alert(HealthAlertKind.Allergy, "Peanuts", severe: true, "EpiPen in the red bag");
        var asthma = Alert(HealthAlertKind.MedicalCondition, "Asthma", instructions: "Blue inhaler before outdoor play");
        var eggs = Alert(HealthAlertKind.Allergy, "Eggs", instructions: "No eggs");
        var noPork = Alert(HealthAlertKind.DietaryNeed, "No pork");

        Assert.Equal(PlanNeed.None, PlanNeeds.Of([]));
        // A mild allergy or a dietary need is for the menu, not for a plan.
        Assert.Equal(PlanNeed.None, PlanNeeds.Of([eggs, noPork]));
        Assert.Equal(PlanNeed.Perhaps, PlanNeeds.Of([eggs, asthma]));
        Assert.Equal(PlanNeed.Yes, PlanNeeds.Of([asthma, peanuts]));
        Assert.Equal(PlanNeed.Yes, PlanNeeds.Of([Alert(HealthAlertKind.DietaryNeed, "Phenylketonuria", severe: true)]));

        Assert.Equal(
            new IndividualPlanContent(SevereAllergy: true, MedicalNeed: true, "Allergy: Peanuts; Asthma", "", "EpiPen in the red bag\nBlue inhaler before outdoor play"),
            PlanNeeds.StartWith([eggs, asthma, noPork, peanuts]));
        Assert.Equal(new IndividualPlanContent(false, false, "", "", ""), PlanNeeds.StartWith([eggs]));

        Assert.Equal(["No plan, with a severe alert: Peanuts."], PlanNeeds.NoPlan([asthma, peanuts]));
        Assert.Empty(PlanNeeds.NoPlan([asthma, eggs]));
    }

    [Fact]
    public void WhatIsMissing_IsThatNobodyAgreed_WhoHasntReadIt_AndMedicationPastItsDate()
    {
        ClassroomPlan Plan(IndividualPlanAgreed? agreed, DateOnly? expiresOn = null) => new(Guid.NewGuid(), Guid.NewGuid(), Peanuts, expiresOn, agreed, []);

        Assert.Empty(PlanNeeds.Problems(Plan(Signed(Today), Today), [], Today));
        Assert.Equal(
            ["No parent has agreed to it yet.", "Not read yet by Jordan Lee, Sam Okafor.", "The medication expired on January 3, 2027: ask the parent for a new one."],
            PlanNeeds.Problems(Plan(null, Today.AddDays(-1)), ["Jordan Lee", "Sam Okafor"], Today));
        Assert.Equal(
            ["It is over a year since a parent agreed to it: Ana Santos (Mother), in the app on January 3, 2026."],
            PlanNeeds.Problems(Plan(Signed(new(2026, 1, 3))), [], Today));
        // Six names would fill the page.
        Assert.Equal(["Not read yet by A, B, C, D, E."], PlanNeeds.Problems(Plan(Signed(Today)), ["A", "B", "C", "D", "E"], Today));
        Assert.Equal(["Not read yet by 6 people who work here."], PlanNeeds.Problems(Plan(Signed(Today)), ["A", "B", "C", "D", "E", "F"], Today));
    }

    [Fact]
    public void AFamilyIsAsked_WithoutSayingInTheEmailWhatTheChildHas()
    {
        const string link = "https://alaga.example/app/family/1/plan";
        var email = IndividualPlanEmails.Email("ana@example.com", "Maya", "Sunrise", PlanNews.Written, link);
        Assert.Equal(("ana@example.com", "Please read Maya's individualized plan", link), (email.To, email.Subject, email.Link));
        Assert.Equal(
            "Sunrise has written an individualized plan for Maya: what staff watch for, and what they do. Please read it and agree to it.\n"
            + "If something in it isn't right, tell the centre before you agree.\n\nRead it in Alaga:",
            email.Body);
        Assert.EndsWith("You can read it in Alaga, under My children.", IndividualPlanEmails.Email("ana@example.com", "Maya", "Sunrise", PlanNews.Written, null).Body, StringComparison.Ordinal);

        string First(PlanNews news) => IndividualPlanEmails.Email("ana@example.com", "Maya", "Sunrise", news, link).Body.Split('\n')[0];
        Assert.Equal("Sunrise has changed Maya's individualized plan. Please read it as it is now, and agree to it again.", First(PlanNews.Changed));
        Assert.Equal("Sunrise still needs a parent to read Maya's individualized plan and agree to it.", First(PlanNews.Reminder));
        Assert.Equal(
            "It is about a year since a parent agreed to Maya's individualized plan. Sunrise asks you to go through it again, and to agree if it is still right.",
            First(PlanNews.Yearly));

        var ended = IndividualPlanEmails.Email("ana@example.com", "Maya", "Sunrise", PlanNews.Ended, link);
        // There is nothing left to read, so no link.
        Assert.Equal(("Maya's individualized plan has ended", (string?)null), (ended.Subject, ended.Link));
        Assert.Equal(
            "Sunrise has ended Maya's individualized plan, so staff don't follow one for Maya any more.\nIf Maya still needs one, please tell the centre before the next visit.",
            ended.Body);
    }

    private static readonly DateTimeOffset Written = new(2027, 1, 4, 9, 5, 0, TimeSpan.FromHours(-5));

    private static PlanReader Read(string name, DateOnly? on = null, string? writtenDownBy = null) =>
        new(Guid.NewGuid(), name, on is { } day ? new DateTimeOffset(day.Year, day.Month, day.Day, 8, 0, 0, TimeSpan.FromHours(-5)) : null, writtenDownBy);

    private static PlanView View(IndividualPlanContent content, IReadOnlyList<IndividualPlanAgreed> agreements, params PlanReader[] readers) =>
        new(Guid.NewGuid(), content, null, "Olive Owner", Written, agreements, readers, null, null, null, IsReplaced: false);

    private static ChildPlans Page(PlanView? current) => new(
        Guid.NewGuid(), "Maya Santos", "Maya", new(2025, 4, 1), null, Guid.NewGuid(), "Sunrise Main Street", Provinces.Ontario, Today, Toronto,
        CanManage: true, HasEmail: true, PlanNeed.Yes, Peanuts, current, []);

    [Fact]
    public void TheOffice_SaysWhereAPlanStands_AndWhatTellingTheFamilyGave()
    {
        var plan = View(Peanuts, [], Read("Grace Mensah", Today), Read("Jordan Lee"), Read("Sam Okafor"));
        Assert.Equal("No parent has agreed to it yet. 2 people who work here haven't read it yet.", PlanText.InShort(plan, Today));
        Assert.Equal(
            "Agreed: Ana Santos (Mother), in the app on January 4, 2027. 1 person who works here hasn't read it yet. The medication expires on January 14, 2027: ask the parent for a new one.",
            PlanText.InShort(View(Peanuts, [Signed(Today)], Read("Jordan Lee")) with { MedicationExpiresOn = Today.AddDays(10) }, Today));
        Assert.EndsWith(" Everyone who works here has read it.", PlanText.InShort(View(Peanuts, [Signed(Today)], Read("Grace Mensah", Today)), Today), StringComparison.Ordinal);

        Assert.Equal("Since January 4, 2027", PlanText.Period(plan));
        var ended = plan with { EndedAt = Written.AddDays(57), EndedBy = "Dana Director" };
        Assert.Equal("From January 4, 2027 to March 2, 2027, then ended by Dana Director", PlanText.Period(ended));
        Assert.Equal("From January 4, 2027 to March 2, 2027, then changed by Dana Director", PlanText.Period(ended with { IsReplaced = true }));

        Assert.Equal("Saved. No email went out, so ask the parent to read it and agree.", PlanText.Asked(new(0, [])));
        Assert.Equal("Saved. The family is asked to read it, with 1 email.", PlanText.Asked(new(1, [])));
        Assert.Equal("Saved. The family is asked to read it, with 2 emails.", PlanText.Asked(new(2, [])));
        Assert.Equal("The family is reminded, with 1 email.", PlanText.Reminded(new(1, [])));
        Assert.Equal("The family is reminded, with 2 emails.", PlanText.Reminded(new(2, [])));
        Assert.Equal("The plan has ended. No email went out, so tell the family.", PlanText.Ended(new(0, [])));
        Assert.Equal("The plan has ended. The family is told, with 1 email.", PlanText.Ended(new(1, [])));
        Assert.Equal("The plan has ended. The family is told, with 2 emails.", PlanText.Ended(new(2, [])));
        Assert.Null(PlanText.Problems(null));
        Assert.Null(PlanText.Problems(new(1, [])));
        Assert.Equal("The email to a@b.ca didn't go out.", PlanText.Problems(new(1, ["The email to a@b.ca didn't go out."])));
    }

    [Fact]
    public void EachProvince_ReadsItsOwnRule()
    {
        Assert.Contains("O. Reg. 137/15, s. 39 and 39.1", ProvinceTexts.IndividualPlans(Provinces.Ontario), StringComparison.Ordinal);
        Assert.Contains("O. Reg. 137/15, s. 39 and 39.1", ProvinceTexts.IndividualPlanChecks(Provinces.Ontario), StringComparison.Ordinal);
        Assert.Contains("Alta. Reg. 143/2008, Schedule 1, s. 10", ProvinceTexts.IndividualPlans(Provinces.Alberta), StringComparison.Ordinal);
        Assert.Contains("Alta. Reg. 143/2008, Schedule 1, s. 10", ProvinceTexts.IndividualPlanChecks(Provinces.Alberta), StringComparison.Ordinal);
        // Elsewhere nothing was checked, so the pages claim no rule.
        Assert.DoesNotContain("Reg.", ProvinceTexts.IndividualPlans("BC") + ProvinceTexts.IndividualPlanChecks("BC"), StringComparison.Ordinal);
    }

    private static readonly DateTimeOffset Made = new(2027, 1, 4, 15, 30, 0, TimeSpan.Zero);

    private static string PageText(PaperPage page) => string.Join("\n", page.Pieces.OrderBy(p => p.Y).ThenBy(p => p.X).Select(p => p.Text));

    [Fact]
    public void ThePlanOnPaper_HasAPlaceToSign_UntilAParentAgreed_AndWhoReadIt()
    {
        var plan = View(Peanuts, [], Read("Grace Mensah", Today), Read("Rosa Ortiz", new(2027, 1, 3), "Olive Owner"), Read("Sam Okafor")) with { MedicationExpiresOn = new(2027, 3, 31) };
        var page = Assert.Single(IndividualPlanPdfMaker.Pages(Page(plan), plan, Made));
        var text = PageText(page);
        foreach (var expected in new[]
        {
            "Individualized plan: Maya Santos", "Sunrise Main Street. Born April 1, 2025.", "A severe allergy (anaphylaxis)",
            "Anaphylactic allergy to peanuts", "2. Call 911.", "It expires on March 31, 2027.", "No nuts in the room", "Written by Olive Owner on January 4, 2027 at 9:05 AM.",
            "For the parent to sign", "Name of the parent or guardian", "Signature", "Date",
            "Grace Mensah", "January 4, 2027", "Rosa Ortiz", "January 3, 2027, written down by Olive Owner", "Sam Okafor", "Not yet",
            "Sunrise Main Street, page 1 of 1. Made January 4, 2027 at 10:30 AM",
        })
        {
            Assert.Contains(expected, text, StringComparison.Ordinal);
        }
        Assert.Contains("I went through this plan for Maya and agree to it. Staff may give the medication in it, as the plan says.", text.Replace("\n", " ", StringComparison.Ordinal), StringComparison.Ordinal);
        // Three lines to write on, and one with each reader.
        Assert.Equal(6, page.Lines.Count);

        var agreed = plan with { Agreements = [Signed(Today)] };
        page = Assert.Single(IndividualPlanPdfMaker.Pages(Page(agreed), agreed, Made));
        Assert.Contains("Agreed: Ana Santos (Mother), in the app on January 4, 2027.", PageText(page), StringComparison.Ordinal);
        Assert.DoesNotContain("Signature", PageText(page), StringComparison.Ordinal);
        Assert.Equal(3, page.Lines.Count);

        // A year later it is to be signed again.
        var over = plan with { Agreements = [Signed(new(2026, 1, 3))] };
        Assert.Contains("For the parent to sign", PageText(IndividualPlanPdfMaker.Pages(Page(over), over, Made)[0]), StringComparison.Ordinal);
    }

    [Fact]
    public void ALongPlan_GoesOn_OnTheNextPage()
    {
        var steps = string.Join("\n", Enumerable.Range(1, 70).Select(i => $"Step {i:00}: watch the child."));
        var plan = View(Peanuts with { Steps = steps }, [], [.. Enumerable.Range(1, 40).Select(i => Read($"Educator {i:00}", Today))]);

        var pages = IndividualPlanPdfMaker.Pages(Page(plan), plan, Made);

        Assert.InRange(pages.Count, 3, 5);
        Assert.All(pages, p => Assert.All(p.Pieces, x => Assert.InRange(x.Y, 0, Paper.PageHeight)));
        Assert.Equal(70, pages.Sum(p => p.Pieces.Count(x => x.Text.StartsWith("Step ", StringComparison.Ordinal))));
        Assert.Equal(40, pages.Sum(p => p.Pieces.Count(x => x.Text.StartsWith("Educator ", StringComparison.Ordinal))));
        Assert.Contains($"page 2 of {pages.Count}", PageText(pages[1]), StringComparison.Ordinal);
    }

    [Fact]
    public void InFrench_TheWords_TheEmailAndThePaperAreFrench()
    {
        Languages.In(Languages.French, () =>
        {
            Assert.Equal("Une allergie grave (anaphylaxie) et un besoin médical", IndividualPlanWords.For(Asthma with { SevereAllergy = true }));
            Assert.Equal(["Allergie ou besoin médical", "Signes à surveiller", "Ce que fait le personnel", "Médicament", "Personnes qui peuvent l'avoir sur elles"],
                IndividualPlanWords.WhenItHappens(Peanuts).Select(p => p.Heading));
            Assert.Equal("Accord donné : Ana Santos (Mother), dans l'application le 5 janvier 2026.", IndividualPlanWords.Standing(Signed(new(2026, 1, 5)), Today));
            Assert.Equal("« Prévention » dépasse 2000 caractères.", Check(Peanuts with { Prevention = new string('x', 2001) }));
            Assert.Equal("Du 4 janvier 2027 au 2 mars 2027, puis Dana Director y a mis fin", PlanText.Period(View(Peanuts, []) with { EndedAt = Written.AddDays(57), EndedBy = "Dana Director" }));
            Assert.Equal("Enregistré. La famille est invitée à le lire (2 courriels).", PlanText.Asked(new(2, [])));

            var email = IndividualPlanEmails.Email("ana@example.com", "Maya", "Centre Soleil", PlanNews.Changed, "https://alaga.example/app/family/1/plan");
            Assert.Equal("Veuillez lire le plan individualisé pour Maya", email.Subject);
            Assert.StartsWith("Centre Soleil a modifié le plan individualisé pour Maya.", email.Body, StringComparison.Ordinal);
            Assert.EndsWith("Le lire dans Alaga :", email.Body, StringComparison.Ordinal);

            var plan = View(Peanuts, [], Read("Grace Mensah", Today), Read("Sam Okafor"));
            using var pdf = PdfDocument.Open(IndividualPlanPdfMaker.Make(Page(plan), plan, Made));
            Assert.Equal("Plan individualisé : Maya Santos", pdf.Information.Title);
            var words = string.Join(" ", pdf.GetPage(1).GetWords().Select(w => w.Text));
            Assert.Contains("À signer par le parent ou tuteur", words, StringComparison.Ordinal);
            Assert.Contains("Nom du parent ou tuteur", words, StringComparison.Ordinal);
            Assert.Contains("Pas encore", words, StringComparison.Ordinal);
            return 0;
        });
    }

    [Fact]
    public void TheAuditLog_SaysWhatAPlanSays_WhoAgreed_WhoReadIt_AndHowItEnded()
    {
        const string added = """{"SevereAllergy":{"new":"true"},"MedicalNeed":{"new":"false"},"Condition":{"new":"Anaphylactic allergy to peanuts"},"Signs":{"new":"Hives"},"Steps":{"new":"Call 911"},"Medication":{"new":"EpiPen Jr"},"MedicationExpiresOn":{"new":"2027-03-31"},"CreatedByName":{"new":"Olive"}""";
        var written = AuditWords.Describe("IndividualPlan", AuditAction.Added, added + "}", "Maya Santos");
        Assert.Equal("Individualized plan written: Maya Santos", written.Summary);
        Assert.Equal(
            [
                "What it is for: A severe allergy (anaphylaxis)", "Allergy or medical need: Anaphylactic allergy to peanuts", "Signs to watch for: Hives", "What staff do: Call 911",
                "Medication: EpiPen Jr\nIt expires on March 31, 2027.",
            ],
            written.Details);
        Assert.Equal("Individualized plan changed: Maya Santos",
            AuditWords.Describe("IndividualPlan", AuditAction.Added, added + ""","ReplacesId":{"new":"0a1a6a00-0000-4000-8000-00000000f301"}}""", "Maya Santos").Summary);

        var date = AuditWords.Describe("IndividualPlan", AuditAction.Modified, """{"MedicationExpiresOn":{"old":"2027-03-31","new":"2027-09-30"}}""", "Maya Santos");
        Assert.Equal("New date for the medication in an individualized plan: Maya Santos", date.Summary);
        Assert.Equal(["It expires on September 30, 2027."], date.Details);
        Assert.Equal(["No date is kept any more."], AuditWords.Describe("IndividualPlan", AuditAction.Modified, """{"MedicationExpiresOn":{"old":"2027-03-31","new":null}}""", "Maya Santos").Details);
        var reminded = AuditWords.Describe("IndividualPlan", AuditAction.Modified, """{"RemindedAtUtc":{"old":null,"new":"2027-01-08T15:00:00.0000000+00:00"}}""", "Maya Santos");
        Assert.Equal(("Family reminded about an individualized plan: Maya Santos", 0), (reminded.Summary, reminded.Details.Count));
        var ended = AuditWords.Describe("IndividualPlan", AuditAction.Modified, """{"EndedAtUtc":{"old":null,"new":"2027-01-08T15:00:00.0000000+00:00"},"EndedByName":{"old":null,"new":"Olive"}}""", "Maya Santos");
        Assert.Equal("Individualized plan ended: Maya Santos", ended.Summary);
        Assert.Equal(["By: Olive"], ended.Details);

        var agreed = AuditWords.Describe("IndividualPlanAgreement", AuditAction.Added, """{"SignedByName":{"new":"Marco Santos"},"SignedOn":{"new":"2027-01-05"},"RecordedByName":{"new":"Olive"}}""", "Maya Santos");
        Assert.Equal("A parent agreed to an individualized plan: Maya Santos", agreed.Summary);
        Assert.Equal(["Signed by: Marco Santos", "Signed on: 2027-01-05", "On paper, typed in by: Olive"], agreed.Details);
        var read = AuditWords.Describe("IndividualPlanReading", AuditAction.Added, """{"StaffMemberId":{"new":"1"},"RecordedByName":{"new":"Olive"}}""", "Maya Santos|Rosa Ortiz");
        Assert.Equal("Individualized plan read: Maya Santos", read.Summary);
        Assert.Equal(["By: Rosa Ortiz", "Written down by: Olive"], read.Details);
        // Without the names, it still says what happened.
        Assert.Equal("Individualized plan read: a child", AuditWords.Describe("IndividualPlanReading", AuditAction.Added, """{"StaffMemberId":{"new":"1"}}""", null).Summary);
    }

    [Fact]
    public void TheDemoCentres_HaveAPlanTheirProvinceAccepts()
    {
        foreach (var (plan, province) in new[] { (DemoData.MayaPlan, Provinces.Ontario), (CalgaryDemoData.AnikaPlan, Provinces.Alberta) })
        {
            Assert.Null(IndividualPlanRules.Check(plan, province));
            Assert.Equal(plan, IndividualPlanRules.Tidy(plan));
        }
        // Ontario's keeps some people to read it, and Calgary's EpiPens are due to be replaced.
        Assert.Equal(DemoData.Staff.Count - 2, DemoData.MayaPlanReaders.Count);
        Assert.False(IndividualPlanRules.IsExpiring(Today.AddDays(DemoData.MayaMedicationDays), Today));
        Assert.True(IndividualPlanRules.IsExpiring(Today.AddDays(CalgaryDemoData.AnikaMedicationDays), Today));
        Assert.False(IndividualPlanRules.IsExpired(Today.AddDays(CalgaryDemoData.AnikaMedicationDays), Today));
    }
}
