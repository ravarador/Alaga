using Alaga.Web.Announcements;
using Alaga.Web.Localization;
using Alaga.Web.Menus;

namespace Alaga.UnitTests;

/// <summary>
/// Milestone 4.4, task 5c: the menu upload's line-by-line problems and an announcement's send time
/// read in French. The menu template itself stays in English (a Day column, Monday to Sunday).
/// </summary>
public class ContentFrenchTests
{
    [Fact]
    public void AMenuFilesProblems_ReadInFrench()
    {
        var text = $"""
            Day,Lunch
            Monday,Pasta
            Funday,Soup
            2026-12-14,Stew
            Monday,Rice
            ,Bread
            Tuesday,{new string('x', 201)}
            """;

        var problems = Languages.In(Languages.French, () => MenuFile.Read(text, new DateOnly(2026, 12, 7)).Problems);

        Assert.Equal(
            [
                "Ligne 3 : « Funday » n'est pas un jour. Écrivez un jour de la semaine en anglais, comme Monday, ou une date, comme 2026-12-07.",
                "Ligne 4 : 2026-12-14 n'est pas dans la semaine du 7 décembre 2026.",
                "Ligne 5 : lundi est déjà à la ligne 2.",
                "Ligne 6 : le jour manque.",
                "Ligne 7 : le repas « dîner » compte plus de 200 caractères.",
            ],
            problems);
    }

    [Fact]
    public void AnAnnouncementsSendTime_ReadsInFrench()
    {
        var at = new DateTime(2026, 12, 4, 8, 0, 0);
        Assert.Equal("vendredi 4 décembre à 8 h 00", Languages.In(Languages.French, () => AnnouncementService.Describe(at)));
        Assert.Equal("Friday, December 4 at 8:00 AM", Languages.In(Languages.English, () => AnnouncementService.Describe(at)));
    }
}
