using Alaga.Ratios;
using Alaga.Web.Medications;

namespace Alaga.UnitTests;

/// <summary>Milestone 1.6, task 4: the shape of a guardian's medication authorization, and how it reads.</summary>
public class MedicationRulesTests
{
    private static readonly DateOnly Today = new(2026, 12, 7);

    private static MedicationAuthorizationInput Valid() => new(
        "Amoxicillin 250 mg/5 mL", "5 mL", [new TimeOnly(13, 30), new TimeOnly(9, 0)], "With food", Today, Today.AddDays(6));

    [Fact]
    public void Tidy_TrimsTheText_PutsTheTimesInOrderToTheMinute_AndDropsEmptyInstructions()
    {
        var tidy = MedicationRules.Tidy(Valid() with
        {
            Medication = "  Amoxicillin ",
            Amount = " 5 mL ",
            Times = [new TimeOnly(13, 30, 59), new TimeOnly(9, 0), new TimeOnly(13, 30)],
            Instructions = "   ",
        });

        Assert.Equal(("Amoxicillin", "5 mL", (string?)null), (tidy.Medication, tidy.Amount, tidy.Instructions));
        Assert.Equal([new TimeOnly(9, 0), new TimeOnly(13, 30)], tidy.Times);
        Assert.Null(MedicationRules.Check(tidy, Today));
    }

    [Fact]
    public void Check_AsksForEachPart_InTheOrderOfTheForm()
    {
        string? Problem(MedicationAuthorizationInput input) => MedicationRules.Check(MedicationRules.Tidy(input), Today);

        Assert.Equal("Say which medication, as on its label.", Problem(Valid() with { Medication = " " }));
        Assert.Equal("The medication's name is longer than 200 characters.", Problem(Valid() with { Medication = new string('a', 201) }));
        Assert.Equal("Say how much to give each time, for example 5 mL.", Problem(Valid() with { Amount = "" }));
        Assert.Equal("The amount is longer than 100 characters.", Problem(Valid() with { Amount = new string('a', 101) }));
        // O. Reg. 137/15, s. 40(1)(d): a schedule of times, so "as needed" isn't offered.
        Assert.Equal("Give at least one time of day to give it.", Problem(Valid() with { Times = [] }));
        Assert.Equal("Give at most 4 times a day.", Problem(Valid() with { Times = [.. Enumerable.Range(8, 5).Select(h => new TimeOnly(h, 0))] }));
        Assert.Equal("The instructions are longer than 1000 characters.", Problem(Valid() with { Instructions = new string('a', 1001) }));
        Assert.Equal("The first day can't be in the past.", Problem(Valid() with { StartsOn = Today.AddDays(-1) }));
        Assert.Equal("The last day can't be before the first day.", Problem(Valid() with { EndsOn = Today.AddDays(-1) }));
        Assert.Equal("An authorization covers at most 366 days. Give a new one after that.", Problem(Valid() with { EndsOn = Today.AddDays(366) }));
        Assert.Null(Problem(Valid() with { EndsOn = Today.AddDays(365) }));
        Assert.Null(Problem(Valid() with { StartsOn = Today, EndsOn = Today }));
    }

    [Fact]
    public void TimesAndDates_AreStoredCompactly_AndReadInWords()
    {
        var times = new[] { new TimeOnly(9, 0), new TimeOnly(13, 30), new TimeOnly(16, 5) };
        Assert.Equal("09:00,13:30,16:05", MedicationRules.FormatTimes(times));
        Assert.Equal(times, MedicationRules.ParseTimes("09:00,13:30,16:05"));
        Assert.Empty(MedicationRules.ParseTimes(null));

        Assert.Equal("9:00 AM", MedicationRules.TimesText([new TimeOnly(9, 0)]));
        Assert.Equal("9:00 AM and 1:30 PM", MedicationRules.TimesText(times[..2]));
        Assert.Equal("9:00 AM, 1:30 PM and 4:05 PM", MedicationRules.TimesText(times));

        Assert.Equal("December 7, 2026", MedicationRules.DatesText(Today, Today));
        Assert.Equal("December 7 to 13, 2026", MedicationRules.DatesText(Today, Today.AddDays(6)));
        Assert.Equal("December 7, 2026 to January 4, 2027", MedicationRules.DatesText(Today, new DateOnly(2027, 1, 4)));
        Assert.Equal("November 30 to December 7, 2026", MedicationRules.DatesText(new DateOnly(2026, 11, 30), Today));
    }

    [Fact]
    public void AnAuthorization_CoversItsDatesUntilEnded_AndSaysWhereItStands()
    {
        Assert.True(MedicationRules.CoversDay(Today, Today.AddDays(2), ended: false, Today.AddDays(2)));
        Assert.False(MedicationRules.CoversDay(Today, Today.AddDays(2), ended: false, Today.AddDays(3)));
        Assert.False(MedicationRules.CoversDay(Today, Today.AddDays(2), ended: false, Today.AddDays(-1)));
        Assert.False(MedicationRules.CoversDay(Today, Today.AddDays(2), ended: true, Today));

        var view = new MedicationView(Guid.NewGuid(), "Amoxicillin", "5 mL", [new TimeOnly(9, 0), new TimeOnly(13, 30)], null,
            Today, Today.AddDays(6), "Ana Santos", "Mother", DateTimeOffset.UnixEpoch, null, null);
        Assert.Equal(MedicationState.Upcoming, view.StateOn(Today.AddDays(-1)));
        Assert.Equal(MedicationState.Current, view.StateOn(Today));
        Assert.Equal(MedicationState.Current, view.StateOn(Today.AddDays(6)));
        Assert.Equal(MedicationState.Finished, view.StateOn(Today.AddDays(7)));
        Assert.Equal(MedicationState.Ended, (view with { EndedAt = DateTimeOffset.UnixEpoch, EndedByName = "Dana" }).StateOn(Today));
        Assert.Equal(("5 mL at 9:00 AM and 1:30 PM", "December 7 to 13, 2026", "Ana Santos (Mother)"),
            (view.ScheduleText, view.DatesText, view.AuthorizedByText));
        Assert.Equal("Ana Santos", (view with { AuthorizedByRelationship = null }).AuthorizedByText);
        Assert.Equal(["Current", "Starts later", "Finished", "Ended"], Enum.GetValues<MedicationState>().Select(MedicationView.StateText));
    }

    [Fact]
    public void ADose_NamesItsAuthorization_TrimsItsNote_AndReadsInWords()
    {
        var dose = MedicationDoseRules.Tidy(new MedicationDoseRecord(
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), new DateTimeOffset(2026, 12, 7, 9, 5, 0, TimeSpan.FromHours(-5)), "  Took it all "));
        Assert.Equal(("Took it all", new DateTimeOffset(2026, 12, 7, 14, 5, 0, TimeSpan.Zero), TimeSpan.Zero), (dose.Note, dose.GivenAtUtc, dose.GivenAtUtc.Offset));
        Assert.Null(MedicationDoseRules.Check(dose));
        Assert.Null(MedicationDoseRules.Tidy(dose with { Note = "  " }).Note);
        Assert.Equal("The dose has no id.", MedicationDoseRules.Check(dose with { Id = Guid.Empty }));
        Assert.Equal("Choose which medication was given.", MedicationDoseRules.Check(dose with { AuthorizationId = Guid.Empty }));
        Assert.Equal("The note is longer than 500 characters.", MedicationDoseRules.Check(dose with { Note = new string('a', 501) }));

        var given = new DoseView(Guid.NewGuid(), new DateTimeOffset(2026, 12, 7, 9, 5, 0, TimeSpan.FromHours(-5)), "Liam Fraser", null);
        Assert.Equal("Monday, December 7 at 9:05 AM, by Liam Fraser", given.Text);
    }
}
