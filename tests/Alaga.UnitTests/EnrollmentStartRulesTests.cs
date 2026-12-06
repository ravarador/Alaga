using Alaga.Data.Auditing;
using Alaga.Data.Entities;
using Alaga.Web.Auditing;
using Alaga.Web.Enrollment;

namespace Alaga.UnitTests;

/// <summary>Milestone 2.5, task 5: what the start date makes from signed enrollment forms, and how the audit log says it.</summary>
public sealed class EnrollmentStartRulesTests
{
    private static readonly EnrollmentPerson Mother = new("Claire Tremblay", "Mother", "416 555 0100", "claire@example.ca", true, false, true);

    private static readonly EnrollmentPerson Father = new("Marc Tremblay", "Father", "416 555 0102", "marc@example.ca", true, true, true);

    private static readonly EnrollmentPerson Grandmother = new("Grace Tremblay", "Grandmother", "416 555 0101", "claire@example.ca", false, true, true);

    private static readonly EnrollmentPerson Neighbour = new("Nina Lee", "Neighbour", "416 555 0103", null, false, true, false);

    private static EnrollmentForm Form() => new()
    {
        ChildFirstName = "Noah",
        ChildLastName = "Tremblay",
        Allergies = " Peanuts ",
        AllergyIsSevere = true,
        MedicalNeeds = "Asthma",
        DietaryNeeds = "No pork",
        HealthNotes = " EpiPen in his bag. ",
    };

    [Fact]
    public void TheAccount_IsTheGuardianWithItsEmail()
    {
        Assert.Equal(1, EnrollmentStartRules.AccountPerson([Mother, Father], "MARC@example.ca "));
        Assert.Equal(0, EnrollmentStartRules.AccountPerson([Mother, Father], "claire@example.ca"));
    }

    [Fact]
    public void TheAccount_IsNeverSomeoneWhoIsntAGuardian_ButTheFirstGuardianWhenNoGuardianHasItsEmail()
    {
        // Grace has Claire's email but isn't a guardian; Father is the first guardian.
        Assert.Equal(1, EnrollmentStartRules.AccountPerson([Grandmother, Father], "claire@example.ca"));
        Assert.Equal(0, EnrollmentStartRules.AccountPerson([Mother, Father], "someone@example.ca"));
        Assert.Equal(0, EnrollmentStartRules.AccountPerson([Mother], null));
        Assert.Null(EnrollmentStartRules.AccountPerson([Grandmother, Neighbour], "claire@example.ca"));
    }

    [Fact]
    public void OnlyPeopleTheParentNamed_MayPickUp_AndTheRestAreNotOnTheList()
    {
        Assert.Equal(PickupPermission.MayPickUp, EnrollmentStartRules.PickupOf(Grandmother));
        Assert.Equal(PickupPermission.NotOnPickupList, EnrollmentStartRules.PickupOf(Neighbour));
    }

    [Fact]
    public void EachHealthNeed_IsAnAlert_WithWhatStaffDo()
    {
        Assert.Equal(
        [
            new StartAlert(HealthAlertKind.Allergy, "Peanuts", true, "EpiPen in his bag."),
            new StartAlert(HealthAlertKind.MedicalCondition, "Asthma", false, "EpiPen in his bag."),
            new StartAlert(HealthAlertKind.DietaryNeed, "No pork", false, "EpiPen in his bag."),
        ], EnrollmentStartRules.Alerts(Form()));
    }

    [Fact]
    public void FormsWithNoHealthNeeds_MakeNoAlerts()
    {
        var form = Form();
        form.Allergies = " ";
        form.AllergyIsSevere = false;
        form.MedicalNeeds = null;
        form.DietaryNeeds = "";
        Assert.Empty(EnrollmentStartRules.Alerts(form));

        form.DietaryNeeds = "Halal";
        form.HealthNotes = null;
        Assert.Equal([new StartAlert(HealthAlertKind.DietaryNeed, "Halal", false, null)], EnrollmentStartRules.Alerts(form));
    }

    [Fact]
    public void ThePhotoAnswer_SaysWhoGaveIt_AndFitsItsColumn()
    {
        Assert.Equal("Claire Tremblay, on the enrollment forms", EnrollmentStartRules.ConsentGivenBy(" Claire Tremblay "));
        Assert.Equal("The family, on the enrollment forms", EnrollmentStartRules.ConsentGivenBy(null));
        Assert.Equal(PhotoConsent.MaxGivenByLength, EnrollmentStartRules.ConsentGivenBy(new string('a', 200)).Length);
    }

    [Fact]
    public void TheSameChild_IsTheSameNames_AndDateOfBirth()
    {
        var born = new DateOnly(2025, 6, 1);
        Assert.True(EnrollmentStartRules.SameChild(" noah", "TREMBLAY ", born, "Noah", "Tremblay", born));
        Assert.False(EnrollmentStartRules.SameChild("Noah", "Tremblay", born.AddDays(1), "Noah", "Tremblay", born));
        Assert.False(EnrollmentStartRules.SameChild("Noé", "Tremblay", born, "Noah", "Tremblay", born));
    }

    [Fact]
    public void TheAuditLog_SaysTheChildStarted()
    {
        Assert.Equal("Child started at the centre: Noah Tremblay", AuditWords.Describe("PlaceOffer", AuditAction.Modified,
            """{"ChildId":{"old":null,"new":"3f0c7a52-9d8e-4b8a-9a43-2b6f0e3c1d11"}}""", "Noah Tremblay|Toddler room").Summary);
    }
}
