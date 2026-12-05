using Alaga.Data.Entities;
using Alaga.Web.Auditing;
using Alaga.Web.Enrollment;

namespace Alaga.UnitTests;

/// <summary>Milestone 2.5, task 3: where an offer stands, what an offer needs, and how the audit log says it.</summary>
public sealed class OfferRulesTests
{
    private static readonly DateOnly Today = new(2027, 3, 15);

    private static PlaceOffer Offer(DateOnly answerBy, OfferAnswer? answer = null, bool withdrawn = false) => new()
    {
        Id = Guid.NewGuid(), StartDate = answerBy.AddDays(10), AnswerBy = answerBy, Days = CareDays.Weekdays,
        OfferedByName = "Dana Director", AnswerLinkHash = new byte[32], Answer = answer,
        AnsweredAtUtc = answer is null ? null : DateTimeOffset.UtcNow,
        WithdrawnAtUtc = withdrawn ? DateTimeOffset.UtcNow : null, WithdrawnByName = withdrawn ? "Dana Director" : null,
    };

    [Fact]
    public void AnOffer_IsOpen_ThroughItsAnswerByDay_AndLapsesTheDayAfter()
    {
        Assert.Equal(OfferState.Open, OfferRules.StateOf(Offer(Today), childOffWaitlist: false, Today));
        Assert.Equal(OfferState.Lapsed, OfferRules.StateOf(Offer(Today), childOffWaitlist: false, Today.AddDays(1)));
    }

    [Theory]
    [InlineData(OfferAnswer.Accepted, OfferState.Accepted)]
    [InlineData(OfferAnswer.Declined, OfferState.Declined)]
    [InlineData(OfferAnswer.DeclinedAndLeft, OfferState.DeclinedAndLeft)]
    public void AnAnswer_Stands_EvenAfterTheAnswerByDay_OrOnceTheChildIsOffTheList(OfferAnswer answer, OfferState expected) =>
        Assert.Equal(expected, OfferRules.StateOf(Offer(Today, answer), childOffWaitlist: true, Today.AddDays(30)));

    [Fact]
    public void AnUnansweredOffer_IsWithdrawn_WhenTheDirectorWithdrawsIt_OrTheChildComesOffTheList()
    {
        Assert.Equal(OfferState.Withdrawn, OfferRules.StateOf(Offer(Today, withdrawn: true), childOffWaitlist: false, Today));
        Assert.Equal(OfferState.Withdrawn, OfferRules.StateOf(Offer(Today), childOffWaitlist: true, Today));
        Assert.Equal(OfferState.Withdrawn, OfferRules.StateOf(Offer(Today, withdrawn: true), childOffWaitlist: false, Today.AddDays(9)));
    }

    [Theory]
    [InlineData("2027-03-15", "2027-03-15")] // Starting today: answer today.
    [InlineData("2027-03-18", "2027-03-18")] // Starting in three days: by then.
    [InlineData("2027-09-01", "2027-03-22")] // Later: a week.
    public void TheAnswerByDate_StartsAtAWeek_OrTheFirstDayIfSooner(string start, string expected) =>
        Assert.Equal(DateOnly.Parse(expected), OfferRules.DefaultAnswerBy(Today, DateOnly.Parse(start)));

    [Fact]
    public void AComplete_Offer_HasNoProblems() =>
        Assert.Empty(OfferRules.Check(new OfferInput(Guid.NewGuid(), Guid.NewGuid(), Today.AddMonths(2), CareDays.Monday, Today.AddDays(7)), Today));

    [Fact]
    public void AnEmpty_Offer_SaysWhatIsMissing() =>
        Assert.Equal(
        [
            "Choose the room.",
            "Enter the first day of care.",
            "Choose at least one day of the week.",
            "Enter the last day the family can answer.",
        ], OfferRules.Check(new OfferInput(Guid.NewGuid(), null, null, CareDays.None, null), Today));

    [Theory]
    [InlineData("2027-03-14", "2027-03-14", false)] // A first day in the past.
    [InlineData("2030-03-16", "2027-03-20", false)] // More than three years ahead.
    [InlineData("2030-03-15", "2027-03-20", true)] // Three years ahead.
    [InlineData("2027-04-01", "2027-03-14", false)] // Answer by yesterday.
    [InlineData("2027-04-01", "2027-04-02", false)] // Answer after the first day.
    [InlineData("2027-04-01", "2027-04-01", true)] // Answer by the first day.
    public void TheDates_MustBeSensible(string start, string answerBy, bool ok) =>
        Assert.Equal(ok, OfferRules.Check(new OfferInput(Guid.NewGuid(), Guid.NewGuid(), DateOnly.Parse(start), CareDays.Friday, DateOnly.Parse(answerBy)), Today).Count == 0);

    [Fact]
    public void OnlyWeekdays_CanBeOffered() =>
        Assert.Equal(["Choose at least one day of the week."],
            OfferRules.Check(new OfferInput(Guid.NewGuid(), Guid.NewGuid(), Today, (CareDays)64 | CareDays.Monday, Today), Today));

    [Fact]
    public void EveryState_HasWords() =>
        Assert.All(Enum.GetValues<OfferState>(), s => Assert.False(string.IsNullOrWhiteSpace(OfferRules.Describe(s))));

    [Fact]
    public void TheAuditLog_SaysWhatHappenedToTheOffer()
    {
        var (offered, details) = AuditWords.Describe("PlaceOffer", AuditAction.Added, """
            {"AnswerBy":{"new":"2027-03-22"},"AnswerLinkHash":{"new":"SHA-256 ab, 32 bytes"},"Days":{"new":"Weekdays"},
             "OfferedByName":{"new":"Dana Director"},"StartDate":{"new":"2027-09-01"}}
            """, currentName: "Noah Tremblay|Toddler room");
        Assert.Equal("Place offered: Noah Tremblay", offered);
        Assert.Equal(["Room: Toddler room", "First day: September 1, 2027", "Answer by: March 22, 2027"], details);

        Assert.Equal("Place accepted: Noah Tremblay", AuditWords.Describe("PlaceOffer", AuditAction.Modified,
            """{"Answer":{"old":null,"new":"Accepted"}}""", "Noah Tremblay|Toddler room").Summary);
        var (declined, stays) = AuditWords.Describe("PlaceOffer", AuditAction.Modified,
            """{"Answer":{"old":null,"new":"Declined"}}""", "Noah Tremblay|Toddler room");
        Assert.Equal("Place declined: Noah Tremblay", declined);
        Assert.Equal(["Still on the waitlist"], stays);
        Assert.Equal(["Asked to come off the waitlist"], AuditWords.Describe("PlaceOffer", AuditAction.Modified,
            """{"Answer":{"old":null,"new":"DeclinedAndLeft"}}""", "Noah Tremblay|Toddler room").Details);
        Assert.Equal("Offer withdrawn: a child", AuditWords.Describe("PlaceOffer", AuditAction.Modified,
            """{"WithdrawnAtUtc":{"old":null,"new":"2027-03-16T15:00:00+00:00"}}""", currentName: null).Summary);
    }
}
