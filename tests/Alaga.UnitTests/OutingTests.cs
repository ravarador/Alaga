using Alaga.Data.Entities;
using Alaga.Ratios;
using Alaga.Shared.Classroom;
using Alaga.Web.Auditing;
using Alaga.Web.Localization;
using Alaga.Web.Outings;
using Alaga.Web.Printing;
using Alaga.Web.Setup;
using UglyToad.PdfPig;

namespace Alaga.UnitTests;

/// <summary>
/// Gaps in the plan, task 5: outings and the parents' consent. What a plan has to say, how long a consent
/// is good for, what families, the office and the tablet read, the papers, and the audit log's words.
/// </summary>
public class OutingTests
{
    // A Monday, 10:00 in Calgary, which is UTC-6 all year.
    private static readonly DateOnly Today = new(2027, 1, 4);
    private static readonly DateTime Now = new(2027, 1, 4, 10, 0, 0);
    private static readonly TimeZoneInfo Calgary = CentreTime.Zone("America/Edmonton");
    private static readonly Guid Maya = Guid.NewGuid();

    private static readonly OutingPlan Library = new(
        OutingKind.OneDay, "Public library", "Story time, then each child chooses a book", new(2027, 1, 12), new(9, 30), new(11, 0), null,
        "On foot, 10 minutes each way", "3 staff for 14 children", "403-555-0142, the phone Caleb takes along");

    private static readonly OutingPlan Playground = new(
        OutingKind.Regular, "Playground on 5th Street", "Free play", null, null, null, "Most mornings, for about an hour",
        "On foot, 5 minutes", "The room's usual staff", "403-555-0142");

    private static OutingAnswer Signed(DateOnly on, bool mayGo = true, string by = "Ana Santos", int minute = 0, string? relationship = "Mother", string? typedInBy = null) =>
        new(mayGo, on, new DateTimeOffset(on.Year, on.Month, on.Day, 20, minute, 0, TimeSpan.Zero), by, typedInBy is null ? relationship : null, typedInBy);

    private static string? Check(OutingPlan plan) => OutingRules.Check(OutingRules.Tidy(plan), Now);

    [Fact]
    public void AnOuting_SaysEverythingAParentHasToKnow()
    {
        Assert.Null(Check(Library));
        Assert.Null(Check(Playground));

        Assert.Equal("Say where the children go.", Check(Library with { Place = "  " }));
        Assert.Equal("Say what they do there.", Check(Library with { Activity = "" }));
        Assert.Equal("Choose the day.", Check(Library with { Day = null }));
        Assert.Equal("Say when they leave and when they are back.", Check(Library with { LeavesAt = null }));
        Assert.Equal("Say when they leave and when they are back.", Check(Library with { BackAt = null }));
        Assert.Equal("They have to be back after they leave, on the same day.", Check(Library with { BackAt = new(9, 30) }));
        // What Alberta's section 4(1) names: the transportation, the supervision and the contact information.
        Assert.Equal("Say how they get there.", Check(Library with { Transportation = " " }));
        Assert.Equal("Say who watches the children.", Check(Library with { Supervision = " " }));
        Assert.Equal("Say how parents reach you while you are out.", Check(Library with { Contact = " " }));
        Assert.Equal("Say how often they go, and for how long.", Check(Playground with { HowOften = " " }));
        Assert.Equal("Something you wrote is too long. Shorten it.", Check(Library with { Note = new string('x', OutingRules.MaxNoteLength + 1) }));
        Assert.Null(Check(Library with { Note = new string('x', OutingRules.MaxNoteLength) }));
    }

    [Fact]
    public void AnOutingOnOneDay_IsStillToCome_AndWithinAYear()
    {
        Assert.Equal("That time has passed. A parent has to agree before the children leave.", Check(Library with { Day = Today.AddDays(-1) }));
        Assert.Equal("That time has passed. A parent has to agree before the children leave.", Check(Library with { Day = Today, LeavesAt = new(10, 0) }));
        Assert.Null(Check(Library with { Day = Today, LeavesAt = new(10, 1) }));
        Assert.Null(Check(Library with { Day = new(2028, 1, 4) }));
        Assert.Equal("That's more than a year away. Choose a day within the next year.", Check(Library with { Day = new(2028, 1, 5) }));
    }

    [Fact]
    public void WhatBelongsToTheOtherKind_IsLeftOut_AndSoAreBlanks()
    {
        Assert.Equal(Library, OutingRules.Tidy(Library with { Place = " Public library ", HowOften = "Every week", Note = "  " }));
        Assert.Equal(Playground, OutingRules.Tidy(Playground with { Day = Today, LeavesAt = new(9, 0), BackAt = new(10, 0), HowOften = " Most mornings, for about an hour " }));
        Assert.Equal("Bring a hat", OutingRules.Tidy(Library with { Note = " Bring a hat " }).Note);
    }

    [Fact]
    public void WithoutAnAnswer_AChildStays_AndTheLatestAnswerStands()
    {
        Assert.Null(OutingRules.Latest([]));
        Assert.Equal(OutingStanding.NoAnswer, OutingRules.StandingOn(OutingKind.OneDay, null, Today));

        var yes = Signed(Today);
        var no = Signed(Today.AddDays(1), mayGo: false, by: "Marco Santos", relationship: "Father");
        Assert.Equal(OutingStanding.MayGo, OutingRules.StandingOn(OutingKind.OneDay, OutingRules.Latest([yes]), Today));
        // Either parent can take it back, whoever signed first.
        Assert.Equal(OutingStanding.Stays, OutingRules.StandingOn(OutingKind.OneDay, OutingRules.Latest([no, yes]), Today));
        // Two on one day: the one that came later.
        Assert.Equal(Signed(Today, mayGo: false, minute: 5), OutingRules.Latest([Signed(Today, mayGo: false, minute: 5), yes]));
        // A form that was signed earlier and typed in later doesn't stand over what was signed after it.
        var form = Signed(Today, typedInBy: "Olive") with { RecordedAtUtc = new(2027, 1, 9, 20, 0, 0, TimeSpan.Zero) };
        Assert.Equal(no, OutingRules.Latest([no, form]));
    }

    [Fact]
    public void AConsentToARegularOuting_IsGoodForAYear_AndToOneDay_ForThatDay()
    {
        var signed = Signed(new(2026, 1, 5));
        Assert.Equal(Today, OutingRules.LastDay(signed.SignedOn));
        Assert.Equal(OutingStanding.MayGo, OutingRules.StandingOn(OutingKind.Regular, signed, Today));
        Assert.Equal(OutingStanding.Ended, OutingRules.StandingOn(OutingKind.Regular, signed, Today.AddDays(1)));
        Assert.Equal(OutingStanding.MayGo, OutingRules.StandingOn(OutingKind.OneDay, signed, Today.AddDays(1)));
        // A no doesn't end: the child stays until a parent says yes.
        Assert.Equal(OutingStanding.Stays, OutingRules.StandingOn(OutingKind.Regular, signed with { MayGo = false }, Today.AddYears(2)));
        // Signed on a leap day.
        Assert.Equal(new DateOnly(2029, 2, 27), OutingRules.LastDay(new(2028, 2, 29)));

        // It can be signed again in its last 30 days.
        Assert.Equal(Today, OutingRules.EndsSoon(OutingKind.Regular, signed, Today));
        Assert.Equal(Today, OutingRules.EndsSoon(OutingKind.Regular, signed, Today.AddDays(-30)));
        Assert.Null(OutingRules.EndsSoon(OutingKind.Regular, signed, Today.AddDays(-31)));
        Assert.Null(OutingRules.EndsSoon(OutingKind.Regular, signed, Today.AddDays(1)));
        Assert.Null(OutingRules.EndsSoon(OutingKind.Regular, signed with { MayGo = false }, Today));
        Assert.Null(OutingRules.EndsSoon(OutingKind.OneDay, signed, Today));
        Assert.Null(OutingRules.EndsSoon(OutingKind.Regular, null, Today));
    }

    [Fact]
    public void AParentAnswers_UntilTheChildrenLeave()
    {
        Assert.True(OutingRules.TakesAnswers(Library, new(2027, 1, 12, 9, 29, 59)));
        Assert.False(OutingRules.TakesAnswers(Library, new(2027, 1, 12, 9, 30, 0)));
        Assert.True(OutingRules.TakesAnswers(Playground, Now));
        // It is over the day after, not once they are back: staff look at the list until they close.
        Assert.False(Library.IsOver(new(2027, 1, 12)));
        Assert.True(Library.IsOver(new(2027, 1, 13)));
        Assert.False(Playground.IsOver(new(2030, 1, 1)));
    }

    [Fact]
    public void AnOuting_ReadsTheSameEverywhere()
    {
        Assert.Equal("Public library, Tuesday, January 12", OutingWords.Title(Library));
        Assert.Equal("Playground on 5th Street", OutingWords.Title(Playground));
        Assert.Equal("Public library, 9:30 AM to 11:00 AM", OutingWords.PlaceAndTimes(Library));
        Assert.Equal("Playground on 5th Street", OutingWords.PlaceAndTimes(Playground));
        Assert.Equal(
            [
                ("Where", "Public library"), ("When", "Tuesday, January 12, 2027, 9:30 AM to 11:00 AM"),
                ("What they do", "Story time, then each child chooses a book"), ("How they get there", "On foot, 10 minutes each way"),
                ("Who watches them", "3 staff for 14 children"), ("How to reach staff", "403-555-0142, the phone Caleb takes along"),
                ("Good to know", "Bring a hat"),
            ],
            OutingWords.Parts(Library with { Note = "Bring a hat" }));
        Assert.Equal(("How often", "Most mornings, for about an hour"), OutingWords.Parts(Playground)[1]);
        Assert.Equal(6, OutingWords.Parts(Playground).Count);

        var signed = Signed(new(2026, 1, 5));
        Assert.Equal("May go", OutingWords.Standing(OutingKind.Regular, signed, Today));
        Assert.Equal("Consent ended on January 4, 2027", OutingWords.Standing(OutingKind.Regular, signed, Today.AddDays(1)));
        Assert.Equal("Stays at the centre", OutingWords.Standing(OutingKind.Regular, signed with { MayGo = false }, Today));
        Assert.Equal("No answer yet", OutingWords.Standing(OutingKind.OneDay, null, Today));
        Assert.Equal("Ana Santos (Mother), in the app on January 5, 2026", OutingWords.Signed(signed));
        Assert.Equal("Ana Santos, in the app on January 5, 2026", OutingWords.Signed(signed with { Relationship = null }));
        Assert.Equal("Marco Santos, on paper on January 4, 2027 (typed in by Olive)", OutingWords.Signed(Signed(Today, by: "Marco Santos", typedInBy: "Olive")));
    }

    [Fact]
    public void TheTablet_KnowsWhoMayGo_ByItsOwnDay()
    {
        var other = Guid.NewGuid();
        var outing = new ClassroomOuting(Guid.NewGuid(), Playground, [Guid.NewGuid()], new Dictionary<Guid, OutingAnswer> { [Maya] = Signed(new(2026, 1, 5)) });
        Assert.True(outing.MayGo(Maya, Today));
        // The year ends overnight, also on a tablet without a connection.
        Assert.False(outing.MayGo(Maya, Today.AddDays(1)));
        Assert.False(outing.MayGo(other, Today));
        Assert.Null(outing.AnswerOf(other));
    }

    [Fact]
    public void AFamilyIsAsked_WithEverythingItSigns()
    {
        var email = OutingEmails.Email("ana@example.com", "Maya", "Bow River Early Learning", Library, OutingNews.Ask, "https://alaga.example/app/family/1/outings");
        Assert.Equal(
            ("ana@example.com", "Outing for Maya: Public library, Tuesday, January 12. Please answer.", "https://alaga.example/app/family/1/outings"),
            (email.To, email.Subject, email.Link));
        Assert.Equal(
            """
            Bow River Early Learning plans an outing for Maya. Please say whether Maya may go, before the children leave.

            Where: Public library
            When: Tuesday, January 12, 2027, 9:30 AM to 11:00 AM
            What they do: Story time, then each child chooses a book
            How they get there: On foot, 10 minutes each way
            Who watches them: 3 staff for 14 children
            How to reach staff: 403-555-0142, the phone Caleb takes along

            A child whose family hasn't said yes stays at the centre.

            Answer in Alaga:
            """.ReplaceLineEndings("\n"),
            email.Body);
        Assert.EndsWith("You can answer in Alaga, under My children.", OutingEmails.Email("ana@example.com", "Maya", "Bow River", Library, OutingNews.Ask, null).Body, StringComparison.Ordinal);

        Assert.StartsWith(
            "Bow River would like to take Maya here regularly. Please say whether Maya may go. Your consent is good for a year, and you can take it back at any time.\n\nWhere: Playground on 5th Street\nHow often: Most mornings, for about an hour\n",
            OutingEmails.Email("ana@example.com", "Maya", "Bow River", Playground, OutingNews.Ask, null).Body, StringComparison.Ordinal);
    }

    [Fact]
    public void AFamilyIsAskedAgain_Reminded_AndToldWhenItsChildIsntGoing()
    {
        var changed = OutingEmails.Email("ana@example.com", "Maya", "Bow River", Library with { Day = new(2027, 1, 13) }, OutingNews.Changed, null, before: Library);
        Assert.Equal("Outing for Maya: Public library, Wednesday, January 13. Please answer.", changed.Subject);
        Assert.StartsWith(
            "Bow River plans an outing for Maya. Please say whether Maya may go, before the children leave.\n"
            + "It takes the place of one you were asked about before (Public library, Tuesday, January 12), so please answer again, whatever you said then.\n\nWhere: ",
            changed.Body, StringComparison.Ordinal);

        string Reminder(OutingChildRow row) => OutingEmails.Email("ana@example.com", "Maya", "Bow River", Playground, OutingNews.Reminder, null, awaited: row).Body.Split('\n')[0];
        Assert.Equal("Bow River still needs your answer about this outing for Maya.", Reminder(Row(null, OutingStanding.NoAnswer)));
        Assert.Equal("Your consent to this outing for Maya was good for a year, and the year is over. Please sign it again.", Reminder(Row(Signed(new(2025, 1, 5)), OutingStanding.Ended)));
        Assert.Equal(
            "Your consent to this outing for Maya is good until January 20, 2027. Please sign it again before then.",
            Reminder(Row(Signed(new(2026, 1, 21)), OutingStanding.MayGo, new(2027, 1, 20))));

        var off = OutingEmails.Email("ana@example.com", "Maya", "Bow River", Library, OutingNews.CalledOff, "https://alaga.example/app/family/1/outings");
        Assert.Equal(("Outing called off for Maya: Public library, Tuesday, January 12", (string?)null), (off.Subject, off.Link));
        Assert.Equal(
            "Maya isn't going on this outing with Bow River after all. There's nothing you need to do.\n\nWhere: Public library\nWhen: Tuesday, January 12, 2027, 9:30 AM to 11:00 AM",
            off.Body);
    }

    private static OutingChildRow Row(OutingAnswer? answer, OutingStanding standing, DateOnly? endsSoon = null, string name = "Maya Santos", params OutingAnswer[] earlier) =>
        new(Guid.NewGuid(), name, "Foxes", answer, standing, endsSoon, HasEmail: true, answer is null ? [] : [answer, .. earlier]);

    private static OutingView View(OutingPlan plan, params OutingChildRow[] children) => new(
        Guid.NewGuid(), Guid.NewGuid(), "Bow River Early Learning", Provinces.Alberta, plan, [new(Guid.NewGuid(), "Foxes", 14)], Today, Calgary,
        IsOpen: true, TakesAnswers: true, children, "Olive", new DateTimeOffset(2027, 1, 4, 9, 5, 0, TimeSpan.FromHours(-6)), null, null, null, null);

    [Fact]
    public void TheOffice_SeesHowManyMayGo_AndWhomItWaitsFor()
    {
        var view = View(Playground,
            Row(Signed(Today), OutingStanding.MayGo), Row(Signed(new(2026, 1, 21)), OutingStanding.MayGo, new(2027, 1, 20)), Row(Signed(Today, mayGo: false), OutingStanding.Stays),
            Row(null, OutingStanding.NoAnswer), Row(Signed(new(2025, 1, 5)), OutingStanding.Ended));
        Assert.Equal("2 may go, 1 stays at the centre, 2 still to answer, 1 consent ends soon", view.CountsText);
        Assert.Equal(3, view.Awaited);
        Assert.Equal("0 may go, 1 still to answer", View(Library, Row(null, OutingStanding.NoAnswer)).CountsText);
        // Once it is over, nobody is waited for.
        Assert.Equal("1 may go, 2 stay at the centre", (View(Library, Row(Signed(Today), OutingStanding.MayGo),
            Row(Signed(Today, mayGo: false), OutingStanding.Stays), Row(Signed(Today, mayGo: false), OutingStanding.Stays)) with { IsOpen = false }).CountsText);

        Assert.Equal("Asked 14 children's families, with 21 emails.", OutingText.Asked(new(14, 21, [])));
        Assert.Equal("Reminded 1 child's family, with 1 email.", OutingText.Reminded(new(1, 1, [])));
        Assert.Equal("Told 2 children's families, with 0 emails.", OutingText.Told(new(2, 0, [])));
        Assert.Null(OutingText.Problems(new(2, 3, [])));
        Assert.Null(OutingText.Problems(null));
        Assert.Equal("The email to a@b.ca didn't go out. The email to c@d.ca didn't go out.",
            OutingText.Problems(new(2, 0, ["The email to a@b.ca didn't go out.", "The email to c@d.ca didn't go out."])));

        var ended = view with { IsOpen = false, EndedAt = new DateTimeOffset(2027, 1, 6, 15, 30, 0, TimeSpan.FromHours(-6)), EndedBy = "Olive" };
        Assert.Null(OutingText.Ended(view));
        Assert.Equal("Ended by Olive on January 6, 2027 at 3:30 PM.", OutingText.Ended(ended));
        Assert.Equal("Called off by Olive on January 6, 2027 at 3:30 PM.", OutingText.Ended(ended with { Plan = Library }));
        Assert.Equal("Changed by Olive on January 6, 2027 at 3:30 PM, so these answers no longer count.", OutingText.Ended(ended with { ReplacedById = Guid.NewGuid() }));
    }

    [Fact]
    public void EachProvince_ReadsItsOwnRule()
    {
        Assert.Contains("Alta. Reg. 143/2008, Schedule 1, s. 4", ProvinceTexts.Outings(Provinces.Alberta), StringComparison.Ordinal);
        // Ontario's regulation has none for consent, and the page says so.
        Assert.StartsWith("Ontario's regulation asks for no consent to an outing", ProvinceTexts.Outings(Provinces.Ontario), StringComparison.Ordinal);
        Assert.DoesNotContain("Reg.", ProvinceTexts.Outings("BC"), StringComparison.Ordinal);
    }

    private static readonly DateTimeOffset Made = new(2027, 1, 4, 16, 30, 0, TimeSpan.Zero);

    private static string PageText(PaperPage page) => string.Join("\n", page.Pieces.OrderBy(p => p.Y).ThenBy(p => p.X).Select(p => p.Text));

    [Fact]
    public void TheListOnPaper_HasEveryAnswer_AlsoTheOnesThatWereChanged()
    {
        var view = View(Library,
            Row(Signed(new(2027, 1, 6), mayGo: false, by: "Marco Santos", relationship: "Father"), OutingStanding.Stays, earlier: Signed(Today)),
            Row(Signed(Today, by: "Lena Volkov", typedInBy: "Olive"), OutingStanding.MayGo, name: "Nina Volkov"),
            Row(null, OutingStanding.NoAnswer, name: "Poppy Lindgren"));

        var page = Assert.Single(OutingPdfMaker.ListPages(view, Made));
        var text = PageText(page);
        foreach (var expected in new[]
        {
            "Outing: Public library, Tuesday, January 12", "Bow River Early Learning: Foxes", "What the families were told", "On foot, 10 minutes each way",
            "Planned by Olive on January 4, 2027 at 9:05 AM.", "1 may go, 1 stays at the centre, 1 still to answer",
            "Maya Santos", "Before that: may go", "Nina Volkov", "Poppy Lindgren", "No answer yet",
        })
        {
            Assert.Contains(expected, text, StringComparison.Ordinal);
        }
        // Who signed is broken over lines in its column.
        Assert.Contains("Marco Santos (Father), in the app on January 6, 2027", text.Replace("\n", " ", StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.Contains("Bow River Early Learning, page 1 of 1. Made January 4, 2027 at 10:30 AM", text, StringComparison.Ordinal);
        Assert.Empty(page.Boxes);

        var over = OutingPdfMaker.ListPages(view with { IsOpen = false, EndedAt = new DateTimeOffset(2027, 1, 6, 15, 30, 0, TimeSpan.FromHours(-6)), EndedBy = "Olive" }, Made)[0];
        Assert.Contains("Called off by Olive on January 6, 2027 at 3:30 PM.", PageText(over), StringComparison.Ordinal);
        Assert.Contains("Only children whose family answered are listed. The others stayed at the centre.", PageText(over), StringComparison.Ordinal);
    }

    [Fact]
    public void ALongList_GoesOn_OnTheNextPage_WithoutCuttingAChildInTwo()
    {
        var children = Enumerable.Range(1, 60)
            .Select(i => Row(Signed(new(2027, 1, 5), by: $"Parent {i}"), OutingStanding.MayGo, name: $"Child {i:00}", earlier: Signed(Today, mayGo: false, by: $"Parent {i}")))
            .ToArray();

        var pages = OutingPdfMaker.ListPages(View(Library, children), Made);

        Assert.InRange(pages.Count, 2, 6);
        Assert.Equal(60, pages.Sum(p => p.Pieces.Count(x => x.Text.StartsWith("Child ", StringComparison.Ordinal))));
        foreach (var page in pages)
        {
            Assert.All(page.Pieces, p => Assert.InRange(p.Y, 0, Paper.PageHeight));
            // Each child's earlier answer stands on the page that has the child.
            Assert.Equal(
                page.Pieces.Count(p => p.Text.StartsWith("Child ", StringComparison.Ordinal)),
                page.Pieces.Count(p => p.Text.StartsWith("Before that: stays", StringComparison.Ordinal)));
        }
        Assert.Contains("page 2 of " + pages.Count, PageText(pages[1]), StringComparison.Ordinal);
    }

    [Fact]
    public void TheFormToSign_HasWhatAlbertasHandbookAsks_AndIsOnePerFamilyStillToAnswer()
    {
        var view = View(Playground,
            Row(Signed(Today), OutingStanding.MayGo), Row(null, OutingStanding.NoAnswer, name: "Poppy Lindgren"),
            Row(Signed(new(2025, 1, 5)), OutingStanding.Ended, name: "Theo Brandt"));

        var pages = OutingPdfMaker.FormPages(view, Made);

        Assert.Equal(2, pages.Count);
        var text = PageText(pages[0]);
        foreach (var expected in new[]
        {
            // The child's name, what they do and for how long, the transportation, the supervision, how to reach the
            // program, and the parent's name, signature and date.
            "Consent for an outing", "Child: Poppy Lindgren", "Free play", "Most mornings, for about an hour", "On foot, 5 minutes", "The room's usual staff", "403-555-0142",
            "Yes, Poppy Lindgren may go.", "No, Poppy Lindgren stays at the centre.", "A yes is good for a year from the day I sign. I can take it back at any time.",
            "Name of the parent or guardian", "Signature", "Date",
        })
        {
            Assert.Contains(expected, text, StringComparison.Ordinal);
        }
        Assert.Equal(2, pages[0].Boxes.Count);
        Assert.Equal(3, pages[0].Lines.Count);
        Assert.Contains("Child: Theo Brandt", PageText(pages[1]), StringComparison.Ordinal);
        Assert.DoesNotContain("good for a year", PageText(OutingPdfMaker.FormPages(View(Library, Row(null, OutingStanding.NoAnswer)), Made)[0]), StringComparison.Ordinal);
    }

    [Fact]
    public void InFrench_TheWords_TheEmailAndThePapersAreFrench()
    {
        Languages.In(Languages.French, () =>
        {
            Assert.Equal("Public library, mardi 12 janvier", OutingWords.Title(Library));
            Assert.Equal("mardi 12 janvier 2027, de 9 h 30 à 11 h 00", OutingWords.When(Library));
            Assert.Equal("Ana Santos (Mother), dans l'application le 5 janvier 2026", OutingWords.Signed(Signed(new(2026, 1, 5))));
            // Zero and one take the singular.
            Assert.Equal("0 peut y aller, 1 sans réponse", View(Library, Row(null, OutingStanding.NoAnswer)).CountsText);
            Assert.Equal("1 peut y aller", View(Library, Row(Signed(Today), OutingStanding.MayGo)).CountsText);
            Assert.Equal("2 peuvent y aller, 1 reste au centre", View(Library, Row(Signed(Today), OutingStanding.MayGo), Row(Signed(Today), OutingStanding.MayGo),
                Row(Signed(Today, mayGo: false), OutingStanding.Stays)).CountsText);
            Assert.Equal("Demande envoyée. Destinataires : les familles de 14 enfants (21 courriels).", OutingText.Asked(new(14, 21, [])));

            var email = OutingEmails.Email("ana@example.com", "Maya", "Centre Soleil", Playground, OutingNews.Ask, "https://alaga.example/app/family/1/outings");
            Assert.Equal("Sortie pour Maya : Playground on 5th Street. Veuillez répondre.", email.Subject);
            Assert.StartsWith("Centre Soleil aimerait emmener régulièrement Maya à cet endroit.", email.Body, StringComparison.Ordinal);
            Assert.EndsWith("Un enfant dont la famille n'a pas dit oui reste au centre.\n\nRépondre dans Alaga :", email.Body, StringComparison.Ordinal);

            var view = View(Library, Row(null, OutingStanding.NoAnswer, name: "Élodie Gagnon"));
            using var form = PdfDocument.Open(OutingPdfMaker.Forms(view, Made));
            Assert.Equal("Consentement à une sortie : Public library, mardi 12 janvier", form.Information.Title);
            var words = string.Join(" ", form.GetPage(1).GetWords().Select(w => w.Text));
            Assert.Contains("Oui, Élodie Gagnon peut y aller.", words, StringComparison.Ordinal);
            Assert.Contains("Nom du parent ou tuteur", words, StringComparison.Ordinal);
            using var list = PdfDocument.Open(OutingPdfMaker.List(view, Made));
            Assert.Equal("Sortie : Public library, mardi 12 janvier", list.Information.Title);
            Assert.Contains("Pas encore de réponse", string.Join(" ", list.GetPage(1).GetWords().Select(w => w.Text)), StringComparison.Ordinal);
            return 0;
        });
    }

    [Fact]
    public void TheAuditLog_SaysWhatWasPlanned_WhoSigned_AndHowItEnded()
    {
        const string title = "Public library, Tuesday, January 12";
        var planned = AuditWords.Describe("Outing", AuditAction.Added,
            """{"Kind":{"new":"OneDay"},"Place":{"new":"Public library"},"Activity":{"new":"Story time"},"Day":{"new":"2027-01-12"},"LeavesAt":{"new":"09:30:00"},"Transportation":{"new":"On foot"},"Supervision":{"new":"3 staff"},"Contact":{"new":"403-555-0142"},"CreatedByName":{"new":"Olive"}}""", title);
        Assert.Equal("Outing planned: Public library, Tuesday, January 12", planned.Summary);
        Assert.Equal(["What they do: Story time", "How they get there: On foot", "Who watches them: 3 staff", "How to reach staff: 403-555-0142"], planned.Details);

        var reminded = AuditWords.Describe("Outing", AuditAction.Modified, """{"RemindedAtUtc":{"old":null,"new":"2027-01-08T15:00:00.0000000+00:00"}}""", title);
        Assert.Equal(("Families reminded about an outing: " + title, 0), (reminded.Summary, reminded.Details.Count));
        var ended = AuditWords.Describe("Outing", AuditAction.Modified, """{"EndedAtUtc":{"old":null,"new":"2027-01-08T15:00:00.0000000+00:00"},"EndedByName":{"old":null,"new":"Olive"}}""", title);
        Assert.Equal("Outing ended: " + title, ended.Summary);
        Assert.Equal(["By: Olive"], ended.Details);

        var room = AuditWords.Describe("OutingRoom", AuditAction.Added, """{"OutingId":{"new":"1"},"RoomId":{"new":"2"}}""", "Foxes|" + title);
        Assert.Equal("Room goes on an outing: Foxes", room.Summary);
        Assert.Equal(["Outing: " + title], room.Details);
        Assert.Equal("Room no longer goes on an outing: Foxes", AuditWords.Describe("OutingRoom", AuditAction.Deleted, """{"RoomId":{"old":"2"}}""", "Foxes|" + title).Summary);

        var signed = AuditWords.Describe("OutingConsent", AuditAction.Added,
            """{"MayGo":{"new":"true"},"SignedByName":{"new":"Ana Santos"},"SignedByRelationship":{"new":"Mother"},"SignedOn":{"new":"2027-01-05"}}""", "Maya Santos|" + title);
        Assert.Equal("May go on an outing: Maya Santos", signed.Summary);
        Assert.Equal(["Outing: " + title, "Signed by: Ana Santos", "Signed on: 2027-01-05"], signed.Details);
        var paper = AuditWords.Describe("OutingConsent", AuditAction.Added,
            """{"MayGo":{"new":"false"},"SignedByName":{"new":"Marco Santos"},"SignedOn":{"new":"2027-01-05"},"RecordedByName":{"new":"Olive"}}""", "Maya Santos|" + title);
        Assert.Equal("Stays behind on an outing: Maya Santos", paper.Summary);
        Assert.Equal(["Outing: " + title, "Signed by: Marco Santos", "Signed on: 2027-01-05", "On paper, typed in by: Olive"], paper.Details);
        // Without the names, it still says what happened.
        Assert.Equal("Stays behind on an outing: a child", AuditWords.Describe("OutingConsent", AuditAction.Added, """{"MayGo":{"new":"false"}}""", null).Summary);
    }
}
