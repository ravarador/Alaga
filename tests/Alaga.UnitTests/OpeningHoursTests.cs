using Alaga.Data.Entities;
using Alaga.Data.Rules;
using Alaga.Web.Setup;

namespace Alaga.UnitTests;

/// <summary>Milestone 1.2, task 1: opening hours and rest periods, as the ratio guard will need them (ratio-spec R5).</summary>
public class OpeningHoursTests
{
    private static readonly TimeOnly Seven = new(7, 0);
    private static readonly TimeOnly Six = new(18, 0);

    [Fact]
    public void OrdinaryHours_AndA24HourCentre_AreFine()
    {
        Assert.Null(OpeningHours.CheckHours(Seven, Six, isOpen24Hours: false, "America/Toronto", Provinces.Ontario));
        Assert.Null(OpeningHours.CheckHours(null, null, isOpen24Hours: true, "America/Winnipeg", Provinces.Ontario));
        Assert.Null(OpeningHours.CheckHours(Seven, Six, isOpen24Hours: false, "America/Edmonton", Provinces.Alberta));
    }

    [Theory]
    [InlineData(7, 18, false, "Europe/London", "Choose the centre's time zone.")]
    [InlineData(7, 18, false, "America/Edmonton", "Choose the centre's time zone.")]
    [InlineData(7, 18, false, null, "Choose the centre's time zone.")]
    [InlineData(18, 7, false, "America/Toronto", "The closing time must be later the same day than the opening time.")]
    [InlineData(7, 7, false, "America/Toronto", "The closing time must be later the same day than the opening time.")]
    [InlineData(7, 18, true, "America/Toronto", "A 24-hour centre has no opening or closing time.")]
    public void HoursThatCantWork_SayWhy(int opens, int closes, bool isOpen24Hours, string? timeZone, string expected)
    {
        Assert.Equal(expected, OpeningHours.CheckHours(new TimeOnly(opens, 0), new TimeOnly(closes, 0), isOpen24Hours, timeZone, Provinces.Ontario));
    }

    [Fact]
    public void BothTimesAreNeeded()
    {
        Assert.Equal("Enter both the opening and the closing time.", OpeningHours.CheckHours(Seven, null, false, "America/Toronto", Provinces.Ontario));
    }

    [Theory]
    [InlineData(7, 0, 13, 0, true)] // 6 hours exactly: "six hours or more"
    [InlineData(7, 0, 12, 59, false)]
    [InlineData(12, 0, 17, 0, false)] // the spec's 5-hour example (R5, example 17)
    [InlineData(7, 0, 18, 0, true)]
    public void SixHoursOrMore_PicksTheLongerWindows(int openHour, int openMinute, int closeHour, int closeMinute, bool expected)
    {
        Assert.Equal(expected, OpeningHours.RunsSixHoursOrMore(new TimeOnly(openHour, openMinute), new TimeOnly(closeHour, closeMinute)));
    }

    [Theory]
    [InlineData(AgeGroup.Toddler)]
    [InlineData(AgeGroup.Preschool)]
    public void ToddlerAndPreschoolRooms_MayRestForUpToTwoHours(AgeGroup ageGroup)
    {
        Assert.Null(OpeningHours.CheckRestPeriod(ageGroup, new TimeOnly(13, 0), 120, Seven, Six, false));
        Assert.Null(OpeningHours.CheckRestPeriod(ageGroup, null, null, Seven, Six, false));
    }

    [Theory]
    [InlineData(AgeGroup.Infant)]
    [InlineData(AgeGroup.Kindergarten)]
    [InlineData(AgeGroup.PrimaryJuniorSchoolAge)]
    [InlineData(AgeGroup.JuniorSchoolAge)]
    public void OtherRooms_HaveNoRestPeriod(AgeGroup ageGroup)
    {
        var problem = OpeningHours.CheckRestPeriod(ageGroup, new TimeOnly(13, 0), 60, Seven, Six, false);

        Assert.StartsWith("Only toddler and preschool rooms can have a rest period", problem);
        Assert.EndsWith("(O. Reg. 137/15, s. 8(4)).", problem);
    }

    [Theory]
    [InlineData(13, 0, 121, false, "A rest period lasts at most 2 hours (O. Reg. 137/15, s. 8(4)).")]
    [InlineData(13, 0, 0, false, "A rest period lasts at most 2 hours (O. Reg. 137/15, s. 8(4)).")]
    [InlineData(6, 30, 60, false, "The rest period must fall within the centre's hours, 7:00 AM to 6:00 PM.")]
    [InlineData(17, 30, 60, false, "The rest period must fall within the centre's hours, 7:00 AM to 6:00 PM.")]
    [InlineData(23, 30, 60, true, "The rest period must end the same day it starts.")]
    public void RestPeriodsThatCantWork_SayWhy(int hour, int minute, int minutes, bool isOpen24Hours, string expected)
    {
        var problem = OpeningHours.CheckRestPeriod(
            AgeGroup.Toddler, new TimeOnly(hour, minute), minutes,
            isOpen24Hours ? null : Seven, isOpen24Hours ? null : Six, isOpen24Hours);

        Assert.Equal(expected, problem);
    }

    [Fact]
    public void ARestPeriod_NeedsBothParts_AndTheCentresHoursFirst()
    {
        Assert.Equal("Enter both when the rest period starts and how long it lasts.",
            OpeningHours.CheckRestPeriod(AgeGroup.Toddler, new TimeOnly(13, 0), null, Seven, Six, false));
        Assert.Equal("Set the centre's opening hours first, on the Organisation page.",
            OpeningHours.CheckRestPeriod(AgeGroup.Toddler, new TimeOnly(13, 0), 60, null, null, false));
    }

    [Theory]
    [InlineData(AgeGroup.InfantUnder12Months)]
    [InlineData(AgeGroup.Infant12To18Months)]
    [InlineData(AgeGroup.DayCare19MonthsTo2Years)]
    [InlineData(AgeGroup.DayCare3Years)]
    [InlineData(AgeGroup.DayCare4YearsAndOlder)]
    public void AlbertasDaycareRooms_MayRestForUpToFourHours(AgeGroup ageGroup)
    {
        // Alberta plan, task 4: every daycare group has a rest ratio, and the regulation sets no longest rest.
        Assert.True(OpeningHours.MayHaveRestPeriod(ageGroup));
        Assert.Null(OpeningHours.CheckRestPeriod(ageGroup, new TimeOnly(12, 0), 240, Seven, Six, false));
        Assert.Equal("Enter how long the rest period lasts, from 1 to 240 minutes.",
            OpeningHours.CheckRestPeriod(ageGroup, new TimeOnly(12, 0), 241, Seven, Six, false));
    }

    [Theory]
    [InlineData(AgeGroup.OutOfSchoolCare)]
    [InlineData(AgeGroup.PreschoolCareUnder3Years)]
    [InlineData(AgeGroup.PreschoolCare3YearsAndOlder)]
    public void AlbertasOtherRooms_HaveNoRestPeriod(AgeGroup ageGroup)
    {
        Assert.False(OpeningHours.MayHaveRestPeriod(ageGroup));
        Assert.Equal("Only daycare rooms have a rest ratio, so this room can't have a rest period (Alta. Reg. 143/2008, Schedule 1, s. 27(2)).",
            OpeningHours.CheckRestPeriod(ageGroup, new TimeOnly(13, 0), 60, Seven, Six, false));
    }

    [Fact]
    public void HoursAndRestPeriods_ReadAsWords()
    {
        Assert.Equal("7:00 AM to 6:00 PM, Eastern time", SetupService.HoursText(Seven, Six, false, "America/Toronto"));
        Assert.Equal("Open 24 hours, Central daylight time", SetupService.HoursText(null, null, true, "America/Winnipeg"));
        // One zone can have a name in each province.
        Assert.Equal("Open 24 hours, Manitoba time", SetupService.HoursText(null, null, true, "America/Winnipeg", Provinces.Manitoba));
        Assert.Equal("7:00 AM to 6:00 PM, Alberta time", SetupService.HoursText(Seven, Six, false, "America/Edmonton", Provinces.Alberta));
        Assert.Equal("Not set", SetupService.HoursText(null, null, false, "America/Toronto"));
        var room = new RoomRow(Guid.NewGuid(), "Busy Bees", AgeGroup.Toddler, 15, null, [], new TimeOnly(13, 0), 120);
        Assert.Equal("1:00 PM to 3:00 PM", room.RestPeriodText);
    }

    [Fact]
    public void Hours_ReadInFrench_WithTheTimeZoneInFrench()
    {
        var (hours, allDay, none) = Alaga.Web.Localization.Languages.In(Alaga.Web.Localization.Languages.French, () => (
            SetupService.HoursText(Seven, Six, false, "America/Toronto"),
            SetupService.HoursText(null, null, true, "America/Winnipeg"),
            SetupService.HoursText(null, null, false, "America/Toronto")));
        Assert.Equal("7 h 00 à 18 h 00, heure de l'Est", hours);
        Assert.Equal("Ouvert 24 heures sur 24, heure avancée du Centre", allDay);
        Assert.Equal("Non précisé", none);
    }

    [Fact]
    public void Problems_ReadInFrench()
    {
        var (order, outside, tooLong) = Alaga.Web.Localization.Languages.In(Alaga.Web.Localization.Languages.French, () => (
            OpeningHours.CheckTimes(Six, Seven, false),
            OpeningHours.CheckRestPeriod(AgeGroup.Toddler, new TimeOnly(6, 30), 60, Seven, Six, false),
            OpeningHours.CheckRestPeriod(AgeGroup.Toddler, new TimeOnly(13, 0), 121, Seven, Six, false)));
        Assert.Equal("L'heure de fermeture doit être plus tard le même jour que l'heure d'ouverture.", order);
        Assert.Equal("La période de repos doit être comprise dans les heures du centre, de 7 h 00 à 18 h 00.", outside);
        Assert.Equal("Une période de repos dure au plus 2 heures (Règl. de l'Ont. 137/15, par. 8(4)).", tooLong);
    }

    [Fact]
    public void ACentre_IsOfferedItsOwnProvincesTimeZones_TheUsualFirst()
    {
        Assert.Equal(["America/Toronto", "America/Winnipeg", "America/Atikokan"], OpeningHours.TimeZonesIn(Provinces.Ontario).Select(z => z.Id));
        Assert.Equal(["America/Edmonton"], OpeningHours.TimeZonesIn(Provinces.Alberta).Select(z => z.Id));
        Assert.Equal("Alberta time", OpeningHours.ZoneName("America/Edmonton"));
        Assert.Equal("America/Nowhere", OpeningHours.ZoneName("America/Nowhere"));
    }
}
