using Alaga.Data.Entities;
using Alaga.Web.Auditing;
using Alaga.Web.Enrollment;

namespace Alaga.UnitTests;

/// <summary>Milestone 2.5, task 4: what the enrollment forms need to be saved and to be signed, and how the audit log says it.</summary>
public sealed class EnrollmentFormRulesTests
{
    private static readonly DateOnly Today = new(2027, 3, 15);

    private static readonly EnrollmentPerson Mother = new("Claire Tremblay", "Mother", "416 555 0100", "claire@example.ca", true, false, true);

    private static readonly EnrollmentPerson Grandmother = new("Grace Tremblay", "Grandmother", "416 555 0101", null, false, true, true);

    private static EnrollmentFormInput Complete() => new(
        "Noah", "Tremblay", null, new DateOnly(2025, 6, 1), "Peanuts", true, null, null, "EpiPen in his bag.",
        [Mother, Grandmother], PhotosAllowed: true, SkinProductsAllowed: false);

    [Fact]
    public void CompleteForms_CanBeSigned() =>
        Assert.Empty(EnrollmentFormRules.Check(Complete(), Today, signing: true));

    [Fact]
    public void EmptyForms_CanBeSaved_ButNotSigned()
    {
        var empty = new EnrollmentFormInput(null, null, null, null, null, false, null, null, null, [], null, null);

        Assert.Empty(EnrollmentFormRules.Check(empty, Today, signing: false));
        Assert.Equal(
        [
            "Enter your child's first and last name.",
            "Enter your child's date of birth.",
            "Name at least one parent or guardian.",
            "Name at least one emergency contact.",
            "Name at least one person who may pick your child up.",
            "Answer whether the centre may take photos of your child.",
            "Answer whether staff may put sunscreen and other skin products on your child.",
        ], EnrollmentFormRules.Check(empty, Today, signing: true));
    }

    [Fact]
    public void APerson_NeedsANameRelationshipPhone_AndARole()
    {
        var forms = Complete() with
        {
            People = [Mother, Grandmother, new EnrollmentPerson("Sam", null, null, "not-an-email", false, false, false)],
        };

        Assert.Equal(
        [
            "Person 3: enter their name, how they're related to your child, and their phone number.",
            "Person 3: check the email address.",
            "Person 3: tick whether they're a guardian, an emergency contact, or may pick your child up.",
        ], EnrollmentFormRules.Check(forms, Today, signing: false));
    }

    [Fact]
    public void BlankPeople_AreLeftOut()
    {
        var forms = Complete() with { People = [Mother, new EnrollmentPerson(" ", null, "", null, false, false, false), Grandmother] };

        Assert.Empty(EnrollmentFormRules.Check(forms, Today, signing: true));
        Assert.Equal([Mother, Grandmother], EnrollmentFormRules.Deserialize(EnrollmentFormRules.Serialize(forms.People)));
    }

    [Fact]
    public void People_AreKeptTrimmed()
    {
        var kept = EnrollmentFormRules.Deserialize(EnrollmentFormRules.Serialize([Mother with { FullName = "  Claire Tremblay ", Email = " " }]));

        Assert.Equal(Mother with { Email = null }, Assert.Single(kept));
    }

    [Fact]
    public void ASevereAllergy_MustBeNamed() =>
        Assert.Equal(["Name the allergy that can cause a severe reaction."],
            EnrollmentFormRules.Check(Complete() with { Allergies = " " }, Today, signing: false));

    [Fact]
    public void TooLong_IsRefused_EvenInADraft()
    {
        var forms = Complete() with
        {
            ChildPreferredName = new string('x', EnrollmentForm.MaxNameLength + 1),
            DietaryNeeds = new string('x', EnrollmentForm.MaxHealthLength + 1),
            HealthNotes = new string('x', EnrollmentForm.MaxHealthNotesLength + 1),
        };

        Assert.Equal(3, EnrollmentFormRules.Check(forms, Today, signing: false).Count);
    }

    [Theory]
    [InlineData("2028-03-15", true)] // Expected within a year.
    [InlineData("2028-03-16", false)]
    [InlineData("2014-03-16", true)] // 12.
    [InlineData("2014-03-15", false)] // 13.
    public void TheDateOfBirth_IsAChilds(string born, bool ok) =>
        Assert.Equal(ok, EnrollmentFormRules.Check(Complete() with { ChildDateOfBirth = DateOnly.Parse(born) }, Today, signing: true).Count == 0);

    [Fact]
    public void MoreThanTheFormHasRoomFor_IsRefused() =>
        Assert.Contains($"The form has room for {EnrollmentFormRules.PeopleSlots} people.",
            EnrollmentFormRules.Check(Complete() with { People = [Mother, Grandmother, Mother, Grandmother, Mother] }, Today, signing: false));

    [Fact]
    public void TheAuditLog_SaysWhatHappenedToTheForms()
    {
        Assert.Equal("Enrollment forms started: Noah Tremblay", AuditWords.Describe("EnrollmentForm", AuditAction.Added,
            """{"ChildFirstName":{"new":"Noah"},"ChildLastName":{"new":"Tremblay"},"PeopleJson":{"new":"[]"}}""", currentName: null).Summary);
        Assert.Equal("Enrollment forms saved: Noah Tremblay", AuditWords.Describe("EnrollmentForm", AuditAction.Modified,
            """{"Allergies":{"old":null,"new":"Peanuts"}}""", "Noah Tremblay").Summary);
        var (signed, details) = AuditWords.Describe("EnrollmentForm", AuditAction.Modified,
            """{"SignedAtUtc":{"old":null,"new":"2027-03-15T15:00:00+00:00"},"SignedByName":{"old":null,"new":"Claire Tremblay"}}""", "Noah Tremblay");
        Assert.Equal("Enrollment forms signed: Noah Tremblay", signed);
        Assert.Equal(["Signed by: Claire Tremblay"], details);
    }
}
