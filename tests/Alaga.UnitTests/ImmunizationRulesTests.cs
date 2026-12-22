using Alaga.Data.Entities;
using Alaga.Ratios;
using Alaga.Web.Auditing;
using Alaga.Web.Children;

namespace Alaga.UnitTests;

/// <summary>Milestone 2.6, task 3: when a child's immunization record needs the centre's attention (O. Reg. 137/15, s. 35).</summary>
public sealed class ImmunizationRulesTests
{
    private static readonly DateOnly Today = new(2027, 3, 10);

    private static ImmunizationRow Row(ImmunizationStatus status, DateOnly received, DateOnly? due = null) =>
        new(status, received, due, null, DateTimeOffset.UnixEpoch, "Dana Director");

    [Fact]
    public void AChildWhoHasStartedWithNothingOnFile_IsMissingARecord()
    {
        foreach (var start in new DateOnly?[] { null, Today, Today.AddDays(-30) })
        {
            var state = ImmunizationRules.StateOf(null, start, Today, Provinces.Ontario);
            Assert.Equal(ImmunizationAlert.Missing, state.Alert);
            Assert.Equal("No immunization record or exemption on file. O. Reg. 137/15, s. 35 asks for one before a child starts.", state.Text);
            Assert.Equal("No immunization record", state.Flag);
        }
    }

    [Fact]
    public void AChildStartingSoon_NeedsOneBeforeTheFirstDay()
    {
        var soon = ImmunizationRules.StateOf(null, Today.AddDays(30), Today, Provinces.Ontario);
        Assert.Equal((ImmunizationAlert.DueSoon, "No immunization record or exemption yet: needed before the first day, April 9, 2027."), (soon.Alert, soon.Text));
        Assert.Equal("Immunization record due soon", soon.Flag);
        var later = ImmunizationRules.StateOf(null, Today.AddDays(31), Today, Provinces.Ontario);
        Assert.Equal(ImmunizationAlert.None, later.Alert);
        Assert.Null(later.Flag);
    }

    [Fact]
    public void ARecordPastItsDueDay_IsOverdue()
    {
        var state = ImmunizationRules.StateOf(Row(ImmunizationStatus.Record, new(2026, 9, 1), Today), null, Today, Provinces.Ontario);
        Assert.Equal(ImmunizationAlert.Overdue, state.Alert);
        Assert.Equal("Updated immunization record overdue since March 10, 2027: ask the family for it. Last record received September 1, 2026.", state.Text);
        Assert.Equal("Immunization record overdue", state.Flag);
    }

    [Fact]
    public void ARecordDueWithinThirtyDays_IsDueSoon_AndLaterIsFine()
    {
        Assert.Equal((ImmunizationAlert.DueSoon, "Updated immunization record due April 9, 2027. Last record received September 1, 2026."),
            ImmunizationRules.StateOf(Row(ImmunizationStatus.Record, new(2026, 9, 1), Today.AddDays(30)), null, Today, Provinces.Ontario) is var soon ? (soon.Alert, soon.Text) : default);
        Assert.Equal((ImmunizationAlert.None, "Immunization record received September 1, 2026. Updated record due April 10, 2027."),
            ImmunizationRules.StateOf(Row(ImmunizationStatus.Record, new(2026, 9, 1), Today.AddDays(31)), null, Today, Provinces.Ontario) is var later ? (later.Alert, later.Text) : default);
        Assert.Equal((ImmunizationAlert.None, "Immunization record received September 1, 2026. No update due before school."),
            ImmunizationRules.StateOf(Row(ImmunizationStatus.Record, new(2026, 9, 1)), null, Today, Provinces.Ontario) is var done ? (done.Alert, done.Text) : default);
    }

    [Theory]
    [InlineData(ImmunizationStatus.MedicalExemption, "Medical exemption: the Statement of Medical Exemption was received September 1, 2026.")]
    [InlineData(ImmunizationStatus.ConscienceExemption, "Exemption for conscience or religious belief: the statement was received September 1, 2026.")]
    [InlineData(ImmunizationStatus.AttendsSchool, "Attends school, so s. 35(1) doesn't apply.")]
    public void AnExemptionOrSchool_NeedsNothing(ImmunizationStatus status, string text)
    {
        var state = ImmunizationRules.StateOf(Row(status, new(2026, 9, 1)), null, Today, Provinces.Ontario);
        Assert.Equal((ImmunizationAlert.None, text), (state.Alert, state.Text));
    }

    [Fact]
    public void ARecordToSave_IsChecked_InTheFormsOrder()
    {
        Assert.Empty(ImmunizationRules.Check(ImmunizationStatus.Record, Today, Today.AddDays(60), "From the yellow card", Today, Provinces.Ontario));
        Assert.Empty(ImmunizationRules.Check(ImmunizationStatus.Record, Today, null, null, Today, Provinces.Ontario));
        Assert.Equal(["Enter the day the centre received it."], ImmunizationRules.Check(ImmunizationStatus.Record, null, null, null, Today, Provinces.Ontario));
        Assert.Equal(["The day received can't be in the future."], ImmunizationRules.Check(ImmunizationStatus.MedicalExemption, Today.AddDays(1), null, null, Today, Provinces.Ontario));
        Assert.Equal(["The updated record must be due after the day received."], ImmunizationRules.Check(ImmunizationStatus.Record, Today, Today, null, Today, Provinces.Ontario));
        Assert.Equal(["Only an immunization record has an update due."], ImmunizationRules.Check(ImmunizationStatus.ConscienceExemption, Today, Today.AddDays(5), null, Today, Provinces.Ontario));
        Assert.Equal(["Choose what the centre received.", "Enter the day the centre received it.", $"The note can be at most {ImmunizationRecord.MaxNoteLength} characters."],
            ImmunizationRules.Check((ImmunizationStatus)99, null, null, new string('a', ImmunizationRecord.MaxNoteLength + 1), Today, Provinces.Ontario));
    }

    [Theory]
    // Born September 10, 2026: visits at 2, 4, 6, 12 and 18 months and 4 years.
    [InlineData("2026-09-10", "2026-09-10", "2026-11-10")]
    [InlineData("2026-09-10", "2026-11-10", "2027-01-10")]
    [InlineData("2026-09-10", "2027-03-11", "2027-09-10")]
    [InlineData("2026-09-10", "2027-09-10", "2028-03-10")]
    [InlineData("2026-09-10", "2028-03-10", "2030-09-10")]
    [InlineData("2026-09-10", "2030-09-10", null)]
    public void TheSuggestedDueDay_IsTheNextRoutineVisit(string born, string received, string? expected) =>
        Assert.Equal(expected is null ? null : DateOnly.Parse(expected), ImmunizationRules.SuggestedNextDue(DateOnly.Parse(born), DateOnly.Parse(received)));

    [Fact]
    public void TheLog_SaysWhatWasRecorded()
    {
        var (summary, details) = AuditWords.Describe("ImmunizationRecord", AuditAction.Added,
            """{"ChildId":{"new":"3f0c7a52-9d8e-4b8a-9a43-2b6f0e3c1d11"},"Status":{"new":"Record"},"ReceivedOn":{"new":"2027-03-10"},"NextDueOn":{"new":"2027-09-10"}}""", "Maya Santos");
        Assert.Equal("Immunization recorded: Maya Santos", summary);
        Assert.Equal(["Immunization record", "Received: 2027-03-10", "Updated record due: 2027-09-10"], details);
    }
}
