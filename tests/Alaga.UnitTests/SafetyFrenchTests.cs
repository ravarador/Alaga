using Alaga.Data.Entities;
using Alaga.Ratios;
using Alaga.Web.Inspection;
using Alaga.Web.Localization;
using Alaga.Web.Safety;

namespace Alaga.UnitTests;

/// <summary>
/// Milestone 4.4, task 5c: the safety and inspection rules' words in French while French is
/// chosen, and as before in English.
/// </summary>
public class SafetyFrenchTests
{
    private static readonly TimeZoneInfo Toronto = TimeZoneInfo.FindSystemTimeZoneById("America/Toronto");

    [Fact]
    public void DrillStatuses_ReadInFrench()
    {
        (SafetyDrillKind, DateOnly)[] held = [(SafetyDrillKind.FireDrill, new DateOnly(2026, 10, 10)), (SafetyDrillKind.FireDrill, new DateOnly(2026, 12, 2))];
        var (done, announced, missed, late) = Languages.In(Languages.French, () =>
        {
            var statuses = DrillRules.Statuses(held, new DateOnly(2026, 12, 6), Provinces.Ontario);
            return (statuses[0].Text, statuses[1].Text, statuses[0].Missed, DrillRules.Statuses(held.Take(1).ToList(), new DateOnly(2026, 12, 26), Provinces.Ontario)[0].Text);
        });
        Assert.Equal("Exercice d'incendie : fait ce mois-ci, le 2 décembre.", done);
        Assert.Equal("Exercice d'enfant disparu : obligatoire à partir du 1er janvier 2027, au moins une fois tous les 3 mois.", announced);
        Assert.Equal(["novembre 2026"], missed);
        Assert.Equal("Exercice d'incendie : aucun encore en décembre 2026; dû au plus tard le 31 décembre.", late);
        Assert.Equal("Fire drill: done this month, December 2.", Languages.In(Languages.English, () => DrillRules.Statuses(held, new DateOnly(2026, 12, 6), Provinces.Ontario)[0].Text));
    }

    [Fact]
    public void MissedDrills_ReadInFrench_OnTheInspectionDashboard()
    {
        // The missed months were once text parsed back as English, which failed in French.
        (SafetyDrillKind, DateOnly)[] held = [(SafetyDrillKind.FireDrill, new DateOnly(2026, 8, 10)), (SafetyDrillKind.FireDrill, new DateOnly(2026, 10, 10))];
        var today = new DateOnly(2026, 12, 6);
        var gaps = Languages.In(Languages.French, () =>
            InspectionRules.DrillGaps(DrillRules.Statuses(held, today, Provinces.Ontario), new DateOnly(2026, 9, 15), today).Select(g => g.Text).ToList());
        Assert.Equal(
            ["Aucun exercice d'incendie enregistré en septembre 2026 (Règl. de l'Ont. 137/15, par. 68(2)).", "Aucun exercice d'incendie enregistré en novembre 2026 (Règl. de l'Ont. 137/15, par. 68(2))."],
            gaps);
    }

    [Fact]
    public void TheHazardDraft_IsWrittenInTheDirectorsLanguage()
    {
        var draft = Languages.In(Languages.French, () => HazardRules.DraftNotice("Maple Street", "Aire de jeux", "Une planche de clôture lâche.", "Zone fermée; réparation vendredi."));
        Assert.Equal(
            "Nous avons trouvé un danger à Maple Street.\n\nOù : Aire de jeux\n\nCe que c'est : Une planche de clôture lâche.\n\n" +
            "Ce que nous avons fait ou ferons : Zone fermée; réparation vendredi.\n\nPour toute question, adressez-vous à la direction du centre.",
            draft);
        Assert.Equal("Danger à Maple Street : Aire de jeux", Languages.In(Languages.French, () => HazardRules.Title("Maple Street", "Aire de jeux")));
        Assert.Equal("Les familles ont été informées le 3 décembre 2026.",
            Languages.In(Languages.French, () => HazardRules.NoticeText(HazardNotice.Told, new DateOnly(2026, 12, 3))));
    }

    [Fact]
    public void RollCallsAndInspectionGaps_ReadInFrench()
    {
        Assert.Equal("12 sur 15 présents.", Languages.In(Languages.French, () => RollCallRules.Progress(12, 15)));
        var at = new DateTimeOffset(2026, 12, 2, 13, 0, 0, TimeSpan.Zero);
        Assert.Equal("2 décembre 2026 : jamais reparti (dernière arrivée ou déplacement dans Busy Bees à 8 h 00).",
            Languages.In(Languages.French, () => InspectionRules.CheckOutText(new CheckOutGap(Guid.NewGuid(), "Maya Santos", new DateOnly(2026, 12, 2), "Busy Bees", at), Toronto)));
        Assert.Equal("3 points à examiner.", Languages.In(Languages.French, () => InspectionRules.Summary(3)));
        var checklist = Languages.In(Languages.French, () => SeriousOccurrenceRules.Checklist(SeriousOccurrenceCategory.AbuseOrNeglect, []).Select(i => i.Label).ToList());
        Assert.Equal("Le signaler à la société d'aide à l'enfance. Chaque personne qui soupçonne de la maltraitance ou de la négligence le signale elle-même, sans compter sur quelqu'un d'autre", checklist[1]);
    }
}
