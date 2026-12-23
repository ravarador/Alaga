using Alaga.Data.Entities;
using Alaga.Web.Auditing;
using Alaga.Web.Localization;

namespace Alaga.UnitTests;

/// <summary>
/// Milestone 4.4, task 5c: the audit log reads in the language of the person looking at it. The
/// entries are stored once, in English field names and values, and put into words as shown.
/// </summary>
public class AuditWordsFrenchTests
{
    [Fact]
    public void ARoomsChanges_ReadInFrench()
    {
        var (added, addedDetails) = Languages.In(Languages.French, () => AuditWords.Describe("Room", AuditAction.Added, """
            {"Name":{"new":"Toddler 2"},"AgeGroup":{"new":"Toddler"},"LicensedCapacity":{"new":12}}
            """, currentName: null));
        Assert.Equal("Ajout : salle Toddler 2", added);
        Assert.Contains("Capacité autorisée : 12", addedDetails);

        var (changed, changedDetails) = Languages.In(Languages.French, () => AuditWords.Describe(
            "Room", AuditAction.Modified, """{"LicensedCapacity":{"old":12,"new":20}}""", currentName: "Toddler 2"));
        Assert.Equal("Modification : salle Toddler 2", changed);
        Assert.Equal(["Capacité autorisée : 12 → 20"], changedDetails);

        // The same entry, read by someone in English, is unchanged.
        Assert.Equal("Changed room Toddler 2", Languages.In(Languages.English, () => AuditWords.Describe(
            "Room", AuditAction.Modified, """{"LicensedCapacity":{"old":12,"new":20}}""", currentName: "Toddler 2").Summary));
    }

    [Fact]
    public void ACentresHours_ReadInFrench()
    {
        var (_, details) = Languages.In(Languages.French, () => AuditWords.Describe("Centre", AuditAction.Modified, """
            {"OpensAt":{"old":null,"new":"07:00:00"},"IsOpen24Hours":{"old":true,"new":false},"TimeZoneId":{"old":"America/Winnipeg","new":"America/Toronto"}}
            """, currentName: "Main Street"));
        Assert.Equal(
            ["Ouverture : aucun → 7 h 00", "Ouvert 24 heures sur 24 : oui → non",
             "Fuseau horaire : Heure avancée du Centre (nord-ouest de l'Ontario, à l'ouest du 90e degré de longitude, toute l'année) → Heure de l'Est (la majeure partie de l'Ontario)"],
            details);
    }

    [Fact]
    public void TheWaitlistAndAttendance_ReadInFrench()
    {
        var (closed, why) = Languages.In(Languages.French, () => AuditWords.Describe("Inquiry", AuditAction.Modified, """
            {"ClosedAtUtc":{"old":null,"new":"2027-01-10T15:00:00+00:00"},"ClosedReason":{"old":null,"new":"Took a place elsewhere"}}
            """, currentName: "Noah Tremblay"));
        Assert.Equal("Retiré de la liste d'attente : Noah Tremblay", closed);
        // The reason is shown as it was written.
        Assert.Equal(["Raison : Took a place elsewhere"], why);

        var (priority, given) = Languages.In(Languages.French, () => AuditWords.Describe(
            "Inquiry", AuditAction.Modified, """{"Priority":{"old":"None","new":"Sibling"}}""", currentName: "Noah Tremblay"));
        Assert.Equal("Priorité sur la liste d'attente fixée : Noah Tremblay", priority);
        Assert.Equal(["Priorité : Frère ou sœur au centre"], given);

        var checkedIn = Languages.In(Languages.French, () => AuditWords.Describe(
            "AttendanceEvent", AuditAction.Added, """{"Kind":{"new":"ChildCheckedIn"}}""", currentName: "Maya Santos").Summary);
        Assert.Equal("Présence : Maya Santos, arrivée", checkedIn);
    }

    [Fact]
    public void TimeOffAndPhotoReactions_ReadInFrench()
    {
        Assert.Equal("Congé approuvé : Grace Mensah", Languages.In(Languages.French, () => AuditWords.Describe(
            "TimeOffRequest", AuditAction.Modified, """{"State":{"old":"Requested","new":"Approved"}}""", currentName: "Grace Mensah").Summary));
        Assert.Equal("Time off approved: Grace Mensah", Languages.In(Languages.English, () => AuditWords.Describe(
            "TimeOffRequest", AuditAction.Modified, """{"State":{"old":"Requested","new":"Approved"}}""", currentName: "Grace Mensah").Summary));
        Assert.Equal("Photo aimée : Maya Santos", Languages.In(Languages.French, () => AuditWords.Describe(
            "PhotoLike", AuditAction.Added, """{"Name":{"new":"Ana Santos"}}""", currentName: "Maya Santos").Summary));
        Assert.Equal("Photo like removed: Maya Santos", Languages.In(Languages.English, () => AuditWords.Describe(
            "PhotoLike", AuditAction.Deleted, """{"Name":{"old":"Ana Santos"}}""", currentName: "Maya Santos").Summary));
    }

    [Fact]
    public void TheAppsOwnNames_AreTranslated_ButAPersonsNameIsNot()
    {
        Assert.Equal("Lien de l'offre", Languages.In(Languages.French, () => AuditWords.Who(Alaga.Web.Enrollment.OfferService.ActorName)));
        Assert.Equal("Offer link", Languages.In(Languages.English, () => AuditWords.Who(Alaga.Web.Enrollment.OfferService.ActorName)));
        Assert.Equal("Dana Director", Languages.In(Languages.French, () => AuditWords.Who("Dana Director")));
    }
}
