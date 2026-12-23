using Alaga.Data.Entities;
using Alaga.Ratios;
using Alaga.Web.Auditing;
using Alaga.Web.Concerns;
using Alaga.Web.Email;
using Alaga.Web.Localization;
using Alaga.Web.Setup;

namespace Alaga.UnitTests;

/// <summary>
/// Gaps in the plan, task 11: what parents raise with a centre. By when they have a first answer, where a
/// concern stands, what each side reads of it, what the emails leave out, and the audit log's words.
/// </summary>
public class ParentConcernTests
{
    // A Monday.
    private static readonly DateOnly Monday = new(2027, 1, 4);

    private static readonly DateTimeOffset Now = new(2027, 1, 7, 10, 5, 0, TimeSpan.FromHours(-5));

    private static CalendarEntry Closed(DateOnly first, DateOnly last, params Guid[] rooms) =>
        new(Guid.NewGuid(), CalendarKind.Closed, first, last, "Winter break", RoomIds: rooms.Length == 0 ? null : rooms);

    private static ConcernEntryRecord Entry(ConcernEntryKind kind, DateOnly? on = null, ConcernWay? way = null, string? text = "Words") =>
        new(kind, text, way ?? (kind == ConcernEntryKind.Answer ? ConcernWay.InAlaga : null), on ?? Monday.AddDays(1), Now, "Dana Director");

    [Theory]
    [InlineData(0, 2, 2)] // Monday to Wednesday
    [InlineData(3, 2, 7)] // Thursday to Monday
    [InlineData(4, 1, 7)] // Friday to Monday
    [InlineData(5, 2, 8)] // Saturday to Tuesday
    [InlineData(6, 1, 7)] // Sunday to Monday
    [InlineData(0, 10, 14)]
    public void AFirstAnswer_IsDueSoManyBusinessDaysLater(int raised, int days, int due) =>
        Assert.Equal(Monday.AddDays(due), ParentConcernRules.AnswerDue(Monday.AddDays(raised), days, CentreCalendar.Empty));

    [Fact]
    public void ADayTheWholeCentreIsClosed_DoesntCount()
    {
        // Thursday the 7th, and the centre is closed on the Monday and Tuesday after: Friday, then Wednesday.
        var closing = Closed(Monday.AddDays(7), Monday.AddDays(8));
        Assert.Equal(new DateOnly(2027, 1, 13), ParentConcernRules.AnswerDue(new(2027, 1, 7), 2, new CentreCalendar([closing])));
        // One room's closing leaves everyone else at work.
        Assert.Equal(new DateOnly(2027, 1, 11), ParentConcernRules.AnswerDue(new(2027, 1, 7), 2, new CentreCalendar([Closed(Monday.AddDays(7), Monday.AddDays(8), Guid.NewGuid())])));
        // A centre closed for good still gets a day.
        Assert.Equal(Monday.AddDays(ParentConcernRules.DaysLookedAt), ParentConcernRules.AnswerDue(Monday, 2, new CentreCalendar([Closed(Monday, Monday.AddYears(2))])));
    }

    [Fact]
    public void WhereAConcernStands_FollowsWhatWasAddedToIt()
    {
        static ConcernStanding After(params ConcernEntryKind[] kinds) => ParentConcernRules.Standing(kinds);

        Assert.Equal(ConcernStanding.NoAnswer, After());
        Assert.Equal(ConcernStanding.NoAnswer, After(ConcernEntryKind.Step));
        // What the parent adds before anyone answered leaves the first answer still to come.
        Assert.Equal(ConcernStanding.NoAnswer, After(ConcernEntryKind.Reply));
        Assert.Equal(ConcernStanding.Answered, After(ConcernEntryKind.Step, ConcernEntryKind.Answer, ConcernEntryKind.Step));
        Assert.Equal(ConcernStanding.WroteBack, After(ConcernEntryKind.Answer, ConcernEntryKind.Reply));
        Assert.Equal(ConcernStanding.Answered, After(ConcernEntryKind.Answer, ConcernEntryKind.Reply, ConcernEntryKind.Answer));
        Assert.Equal(ConcernStanding.Closed, After(ConcernEntryKind.Answer, ConcernEntryKind.Closed));
        Assert.Equal(ConcernStanding.WroteBack, After(ConcernEntryKind.Answer, ConcernEntryKind.Closed, ConcernEntryKind.Reply));
        Assert.Equal(ConcernStanding.Answered, After(ConcernEntryKind.Answer, ConcernEntryKind.Closed, ConcernEntryKind.Reopened));
        Assert.Equal(ConcernStanding.TakenBack, After(ConcernEntryKind.TakenBack));
        Assert.Equal(ConcernStanding.TakenBack, After(ConcernEntryKind.Answer, ConcernEntryKind.TakenBack, ConcernEntryKind.Step));

        Assert.Equal([ConcernStanding.NoAnswer, ConcernStanding.WroteBack, ConcernStanding.Answered], Enum.GetValues<ConcernStanding>().Where(ParentConcernRules.IsOpen));
        Assert.Equal([ConcernStanding.NoAnswer, ConcernStanding.WroteBack], Enum.GetValues<ConcernStanding>().Where(ParentConcernRules.AwaitsAnswer));
        // Late is about the first answer alone, from the day after it was due.
        Assert.False(ParentConcernRules.IsLate(ConcernStanding.NoAnswer, Monday, Monday));
        Assert.Equal([ConcernStanding.NoAnswer], Enum.GetValues<ConcernStanding>().Where(s => ParentConcernRules.IsLate(s, Monday, Monday.AddDays(1))));
    }

    [Fact]
    public void TheOfficeAndTheParent_ReadWhereItStands_InBothLanguages()
    {
        var (due, today) = (new DateOnly(2027, 1, 6), new DateOnly(2027, 1, 7));
        ConcernEntryRecord[] all = [Entry(ConcernEntryKind.Answer, new(2027, 1, 5)), Entry(ConcernEntryKind.Closed, new(2027, 1, 6)), Entry(ConcernEntryKind.Reply, new(2027, 1, 7)), Entry(ConcernEntryKind.TakenBack, new(2027, 1, 7))];
        string[] Office(DateOnly on) => [.. Enum.GetValues<ConcernStanding>().Select(s => ParentConcernWords.Standing(s, all, due, on))];
        string[] Parent(DateOnly on) => [.. Enum.GetValues<ConcernStanding>().Where(s => s != ConcernStanding.TakenBack).Select(s => ParentConcernWords.ForParent(s, all, due, on))];

        Assert.Equal(
            [
                "No answer yet. The first one was due by Wednesday, January 6.", "The parent wrote back on Thursday, January 7.",
                "Answered on Tuesday, January 5, and still open.", "Closed on Wednesday, January 6.", "Taken back on Thursday, January 7: it was written down by mistake.",
            ],
            Office(today));
        Assert.Equal("No answer yet. The first one is due by Wednesday, January 6.", Office(due)[0]);
        Assert.Equal(
            [
                "You were to have a first answer by Wednesday, January 6. If you haven't heard from the centre, call it.", "The centre has what you wrote back.",
                "The centre answered you.", "The centre closed this on Wednesday, January 6. If it isn't settled for you, write back and it opens again.",
            ],
            Parent(today));
        Assert.Equal("The centre gives you a first answer by Wednesday, January 6.", Parent(due)[0]);

        Languages.In("fr", () =>
        {
            Assert.Equal("Pas encore de réponse. La première était attendue au plus tard le mercredi 6 janvier.", Office(today)[0]);
            Assert.Equal("Le centre l'a fermée le mercredi 6 janvier. Si ce n'est pas réglé pour vous, répondez et elle sera rouverte.", Parent(today)[3]);
            Assert.Equal("Réponse, par téléphone", ParentConcernWords.Entry(ConcernEntryKind.Answer, ConcernWay.ByPhone));
            return true;
        });
        Assert.Equal(["On their page", "In person", "By phone", "By email or letter"], Enum.GetValues<ConcernWay>().Select(ParentConcernWords.Way));
        Assert.Equal(
            ["Answer, on their page", "Answer, in person", "Answer, by phone", "Answer, by email or letter"],
            Enum.GetValues<ConcernWay>().Select(w => ParentConcernWords.Entry(ConcernEntryKind.Answer, w)));
    }

    [Fact]
    public void WhatIsTyped_IsChecked()
    {
        Assert.Equal("Say it.", ParentConcernRules.CheckText("  \n ", "Say it."));
        Assert.Null(ParentConcernRules.CheckText(new string('a', ParentConcernRules.MaxTextLength) + "  ", ""));
        Assert.Equal("Keep it to 4000 characters.", ParentConcernRules.CheckText(new string('a', ParentConcernRules.MaxTextLength + 1), ""));

        Assert.Equal("Choose the day.", ParentConcernRules.CheckDay(null, Monday, Monday));
        Assert.Equal("The day can't be after today.", ParentConcernRules.CheckDay(Monday.AddDays(1), Monday, Monday));
        Assert.Equal("The day can't be before January 4, 2027.", ParentConcernRules.CheckDay(Monday.AddDays(-1), Monday, Monday.AddDays(3)));
        Assert.Null(ParentConcernRules.CheckDay(Monday, Monday, Monday));

        Assert.Equal("Choose from 1 to 10 business days.", ParentConcernRules.CheckAnswerDays(0));
        Assert.Equal("Choose from 1 to 10 business days.", ParentConcernRules.CheckAnswerDays(11));
        Assert.Null(ParentConcernRules.CheckAnswerDays(1));
        Assert.Null(ParentConcernRules.CheckAnswerDays(10));
    }

    [Theory]
    [InlineData("en")]
    [InlineData("fr")]
    public void TheEmails_SayThatThereIsSomething_AndNotWhoOrWhat(string language)
    {
        const string link = "https://alaga.example/app/concerns/1";
        var emails = Languages.In(language, () => new EmailMessage[]
        {
            ParentConcernEmails.ToOffice("dana@centre.test", "Maple Grove", new(2027, 1, 6), ownerOnly: false, wroteBack: false, link),
            ParentConcernEmails.ToOffice("olivia@centre.test", "Maple Grove", new(2027, 1, 6), ownerOnly: true, wroteBack: false, link),
            ParentConcernEmails.ToOffice("dana@centre.test", "Maple Grove", new(2027, 1, 6), ownerOnly: false, wroteBack: true, null),
            ParentConcernEmails.ToParent("ana@family.test", "Maple Grove", link),
        });

        Assert.All(emails, e => Assert.Contains("Maple Grove", e.Subject + e.Body, StringComparison.Ordinal));
        Assert.Equal([link, link, null, link], emails.Select(e => e.Link));
        Assert.Equal(
            language == "en"
                ? ["A parent raised a concern: Maple Grove", "A parent raised a concern: Maple Grove", "A parent wrote back about a concern: Maple Grove", "There is an answer to the concern you raised"]
                : ["Un parent a soulevé une préoccupation : Maple Grove", "Un parent a soulevé une préoccupation : Maple Grove", "Un parent a répondu au sujet d'une préoccupation : Maple Grove", "Une réponse à la préoccupation que vous avez soulevée"],
            emails.Select(e => e.Subject));
        Assert.Contains(language == "en" ? "a first answer by Wednesday, January 6." : "une première réponse au plus tard le mercredi 6 janvier.", emails[0].Body, StringComparison.Ordinal);
        // Only the one for the owner says that the directors don't see it.
        Assert.Equal([false, true, false, false], emails.Select(e => e.Body.Contains(language == "en" ? "only the owner" : "seul le propriétaire", StringComparison.Ordinal)));
    }

    [Fact]
    public void EachProvince_HasItsOwnRuleAndNumberToCall()
    {
        Assert.Equal([Provinces.Ontario], Provinces.All.Where(p => ProvinceTexts.ParentConcerns(p) is not null));
        foreach (var province in Provinces.All)
        {
            string[] texts = [ProvinceTexts.ChildAtRisk(province), ProvinceTexts.ConcernOfHarm(province), ProvinceTexts.LateConcerns(province)];
            Assert.Equal(province == Provinces.Alberta, texts.Any(t => t.Contains("1-800-638-0715", StringComparison.Ordinal)));
            Assert.Equal(province == Provinces.Ontario, texts.Any(t => t.Contains("children's aid society", StringComparison.Ordinal)));
            Assert.Equal(province == Provinces.Ontario, texts.Any(t => t.Contains("O. Reg.", StringComparison.Ordinal) || t.Contains("Ontario", StringComparison.Ordinal)));
            Assert.Contains("911", ProvinceTexts.ChildAtRisk(province), StringComparison.Ordinal);
        }
    }

    [Fact]
    public void TheAuditLog_SaysWhoRaisedIt_AndWhatCameOfIt()
    {
        var raised = AuditWords.Describe("ParentConcern", AuditAction.Added,
            """{"RaisedByName":{"new":"Ana Santos"},"Way":{"new":"ByPhone"},"Text":{"new":"Maya came home without her coat."},"OwnerOnly":{"new":"true"},"AnswerDueOn":{"new":"2027-01-06"}}""", "Ana Santos|Maya Santos");
        Assert.Equal("Parent's concern: Ana Santos", raised.Summary);
        Assert.Equal(["About: Maya Santos", "How they raised it: By phone", "What they said: Maya came home without her coat.", "Only the owner sees it."], raised.Details);
        // About the centre in general, there is no child.
        Assert.Equal(["How they raised it: On their page", "What they said: The gate"],
            AuditWords.Describe("ParentConcern", AuditAction.Added, """{"Way":{"new":"InAlaga"},"Text":{"new":"The gate"},"OwnerOnly":{"new":"false"}}""", "Ana Santos").Details);

        var answered = AuditWords.Describe("ParentConcernEntry", AuditAction.Added,
            """{"Kind":{"new":"Answer"},"Way":{"new":"InPerson"},"Text":{"new":"It was in the cubby."}}""", "Ana Santos|Maya Santos");
        Assert.Equal("Added to a parent's concern: Ana Santos", answered.Summary);
        Assert.Equal(["Answer, in person", "It was in the cubby."], answered.Details);
        Assert.Equal(["Closed"], AuditWords.Describe("ParentConcernEntry", AuditAction.Added, """{"Kind":{"new":"Closed"},"Text":{"new":null}}""", "Ana Santos").Details);

        // The centre's own days show when somebody changes them, not on every new centre.
        Assert.Equal(["First answer to a parent's concern within (business days): 2 → 3"],
            AuditWords.Describe("Centre", AuditAction.Modified, """{"ConcernAnswerDays":{"old":"2","new":"3"}}""", "Maple Grove").Details);
        Assert.DoesNotContain(AuditWords.Describe("Centre", AuditAction.Added, """{"Name":{"new":"Maple Grove"},"ConcernAnswerDays":{"new":"2"}}""", null).Details, d => d.Contains("concern", StringComparison.Ordinal));
    }
}
