using Alaga.Data.Entities;
using Alaga.Data.Rules;
using Alaga.Web.Localization;
using Alaga.Web.Setup;

namespace Alaga.UnitTests;

/// <summary>
/// Alberta plan, task 2: the provinces and territories by name, in English and French, and the
/// setting that says which ones a site offers.
/// </summary>
public class ProvincesTests
{
    [Fact]
    public void EveryProvinceAndTerritory_HasAName_InEnglishAndFrench()
    {
        Assert.Equal(
            ["Alberta", "British Columbia", "Manitoba", "New Brunswick", "Newfoundland and Labrador", "Northwest Territories", "Nova Scotia",
             "Nunavut", "Ontario", "Prince Edward Island", "Quebec", "Saskatchewan", "Yukon"],
            Provinces.All.Select(Provinces.Name));
        Assert.Equal(
            ["Alberta", "Colombie-Britannique", "Manitoba", "Nouveau-Brunswick", "Terre-Neuve-et-Labrador", "Territoires du Nord-Ouest", "Nouvelle-Écosse",
             "Nunavut", "Ontario", "Île-du-Prince-Édouard", "Québec", "Saskatchewan", "Yukon"],
            Languages.In(Languages.French, () => Provinces.All.Select(Provinces.Name).ToList()));
    }

    [Fact]
    public void ACodeThatIsntAProvince_ShowsAsItIs() => Assert.Equal("ZZ", Provinces.Name("ZZ"));

    [Fact]
    public void EveryProvince_HasATimeZone_SoACentreCanStartOnIt() =>
        Assert.All(Provinces.All, p => Assert.NotEmpty(OpeningHours.TimeZonesIn(p)));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" , ")]
    public void ASiteWithoutTheSetting_OffersEachProvinceWhoseRulesAreFinished(string? setting) =>
        Assert.Equal([Provinces.Alberta, Provinces.Ontario], OfferedProvinces.From(setting).Codes);

    [Theory]
    [InlineData("ON", new[] { "ON" })] // Fewer than without the setting.
    [InlineData("AB", new[] { "AB" })]
    [InlineData("ON,AB", new[] { "AB", "ON" })]
    [InlineData(" on , ab, ON ", new[] { "AB", "ON" })]
    public void TheSetting_IsReadByCode_InTheOrderOfTheNames(string setting, string[] codes) =>
        Assert.Equal(codes, OfferedProvinces.From(setting).Codes);

    [Fact]
    public void ACodeTheSettingGotWrong_IsNamed()
    {
        var error = Assert.Throws<InvalidOperationException>(() => OfferedProvinces.From("ON, Alberta"));

        Assert.Equal(
            "The setting Provinces:Offered has \"ALBERTA\", which isn't a province or territory. Use two-letter codes separated by commas, such as \"ON, AB\".",
            error.Message);
    }
}
