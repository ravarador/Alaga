using Alaga.Shared.Children;

namespace Alaga.UnitTests;

/// <summary>Milestone 1.1, task 5: a person's photo, or their initials when there is none.</summary>
public class AvatarTests : BunitContext
{
    [Fact]
    public void APhoto_ShowsWithItsLinkAndSaysWhoItIs()
    {
        var avatar = Render<Avatar>(p => p
            .Add(a => a.Name, "Maya Santos")
            .Add(a => a.PhotoUrl, "app/photos/token")
            .Add(a => a.Size, "large"));

        var image = avatar.Find("img[data-testid=avatar-photo]");
        Assert.Equal("app/photos/token", image.GetAttribute("src"));
        Assert.Equal("Photo of Maya Santos", image.GetAttribute("alt"));
        Assert.Contains("large", image.ClassName);
    }

    [Fact]
    public void NoPhoto_ShowsInitials_HiddenFromScreenReaders()
    {
        var avatar = Render<Avatar>(p => p.Add(a => a.Name, "Maya Santos"));

        var initials = avatar.Find("[data-testid=avatar-initials]");
        Assert.Equal("MS", initials.TextContent);
        // The name is next to it on every screen, so reading "MS" too would only repeat it.
        Assert.Equal("true", initials.GetAttribute("aria-hidden"));
        Assert.Empty(avatar.FindAll("img"));
    }

    [Theory]
    [InlineData("Maya Santos", "MS")]
    [InlineData("Ana María de la Cruz", "AC")]
    [InlineData("  leo  ", "L")]
    [InlineData("Émile Zola", "ÉZ")]
    [InlineData("", "?")]
    public void Initials_AreTheFirstAndLastWords(string name, string expected)
    {
        Assert.Equal(expected, Avatar.InitialsOf(name));
    }
}
