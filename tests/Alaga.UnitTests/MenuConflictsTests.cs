using Alaga.Shared.Children;

namespace Alaga.UnitTests;

/// <summary>Milestone 2.6, task 1: which foods on a menu may go against a child's allergy or dietary need.</summary>
public sealed class MenuConflictsTests
{
    [Theory]
    [InlineData("Peanut butter toast", "Peanuts", "peanut")]
    [InlineData("Chicken satay with rice", "Peanut allergy", "satay")]
    [InlineData("Apple slices and almonds", "Tree nuts", "almond")]
    [InlineData("Trail mix with cashews", "Nuts", "cashew")]
    [InlineData("Peanut butter on crackers", "Nuts", "peanut")]
    [InlineData("Grilled cheese", "Milk", "cheese")]
    [InlineData("Yogurt and berries", "Dairy", "yogurt")]
    [InlineData("Ice cream", "Cow's milk", "cream")]
    [InlineData("Scrambled eggs", "Egg", "egg")]
    [InlineData("Egg salad sandwich", "Eggs", "egg")]
    [InlineData("Spaghetti and meatballs", "Wheat", "spaghetti")]
    [InlineData("Barley soup", "Gluten", "barley")]
    [InlineData("Tofu stir fry", "Soy", "tofu")]
    [InlineData("Salmon cakes", "Fish", "salmon")]
    [InlineData("Shrimp fried rice", "Shellfish", "shrimp")]
    [InlineData("Hummus and pita", "Sesame", "hummus")]
    [InlineData("Ham and cheese sandwich", "No pork", "ham")]
    [InlineData("Chicken nuggets", "Vegetarian", "chicken")]
    [InlineData("Pepperoni pizza", "Halal", "pepperoni")]
    [InlineData("Strawberries", "Strawberry", "strawberry")]
    [InlineData("Oatmeal cookies", "Cookie", "cookie")]
    [InlineData("Banana muffins", "Bananas (hives)", "banana")]
    [InlineData("Kiwi and grapes", "Severe kiwi allergy", "kiwi")]
    [InlineData("CRÈME BRÛLÉE", "Crème", "creme")]
    public void AFoodWithTheAllergenOrAFoodThatHoldsIt_Conflicts(string food, string alert, string word) =>
        Assert.Equal(word, MenuConflicts.Word(food, alert));

    [Theory]
    [InlineData("Peanut butter toast", "Milk")]
    [InlineData("Coconut milk curry", "Dairy")]
    [InlineData("Eggplant parmesan", "Eggs")]
    [InlineData("Coconut rice", "Tree nuts")]
    [InlineData("Butternut squash soup", "Nuts")]
    [InlineData("Buckwheat pancakes", "Rye")]
    [InlineData("Hamburger", "Ham")]
    [InlineData("Apple slices", "Peanuts")]
    [InlineData("Rice and beans", "Fish")]
    [InlineData("", "Peanuts")]
    [InlineData("Peanut butter toast", "")]
    public void AFoodWithoutIt_DoesNot(string food, string alert) =>
        Assert.Null(MenuConflicts.Word(food, alert));

    [Fact]
    public void AnAlert_NamesItsAllergensPlainly()
    {
        Assert.Equal(["peanut", "tree nut"], MenuConflicts.Terms("Peanuts and tree nuts"));
        Assert.Equal(["pork"], MenuConflicts.Terms("No pork"));
        Assert.Equal(["egg"], MenuConflicts.Terms("Egg allergy"));
        Assert.Equal(["milk", "soy"], MenuConflicts.Terms("Milk/soy"));
        Assert.Equal(["dairy"], MenuConflicts.Terms("Dairy-free"));
        Assert.Equal(["peanut"], MenuConflicts.Terms("Peanuts (anaphylaxis, EpiPen)"));
    }

    [Fact]
    public void AChildsBadges_GiveTheirAllergiesAndDietaryNeedsThatConflict_ButNotMedicalConditions()
    {
        HealthBadge[] badges =
        [
            new("Peanuts", true, "Allergy"),
            new("Milk", false, "Allergy"),
            new("No pork", false, "Dietary need"),
            new("Asthma", false, "Medical condition"),
            new("Ham", false, "Medical condition"),
        ];

        Assert.Equal(
            [new MenuConflict("Peanuts", true, "Allergy", "peanut"), new MenuConflict("No pork", false, "Dietary need", "ham")],
            MenuConflicts.Find("Ham and peanut butter sandwich", badges));
        Assert.Empty(MenuConflicts.Find("Apple slices", badges));
        Assert.Empty(MenuConflicts.Find(null, badges));
    }

    [Fact]
    public void TheAuditLog_SaysWhichMonthWasPublished() =>
        Assert.Equal("Menu published to families: March 2027", Alaga.Web.Auditing.AuditWords.Describe("MenuPublication", Alaga.Data.Entities.AuditAction.Added,
            """{"CentreId":{"new":"3f0c7a52-9d8e-4b8a-9a43-2b6f0e3c1d11"},"Month":{"new":"2027-03-01"},"PublishedByName":{"new":"Dana Director"}}""", currentName: null).Summary);
}
