using Alaga.Data.Entities;

namespace Alaga.UnitTests;

/// <summary>Milestone 1.1, task 1: how a child's name is shown.</summary>
public class ChildModelTests
{
    private static Child ChildNamed(string first, string last, string? preferred) => new()
    {
        FirstName = first, LastName = last, PreferredName = preferred, DateOfBirth = new DateOnly(2024, 1, 1),
    };

    [Theory]
    [InlineData("Margaret", "Lee", null, "Margaret Lee")]
    [InlineData("Margaret", "Lee", "", "Margaret Lee")]
    [InlineData("Margaret", "Lee", "  ", "Margaret Lee")]
    [InlineData("Margaret", "Lee", "Maggie", "Maggie Lee")]
    public void DisplayName_UsesThePreferredNameWhenThereIsOne(string first, string last, string? preferred, string expected) =>
        Assert.Equal(expected, ChildNamed(first, last, preferred).DisplayName);
}
