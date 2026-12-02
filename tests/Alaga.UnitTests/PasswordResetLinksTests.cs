using Alaga.Web.Email;
using Alaga.Web.Identity;

namespace Alaga.UnitTests;

/// <summary>Milestone 0.2, task 7a: reset links and the development outbox.</summary>
public class PasswordResetLinksTests
{
    [Fact]
    public void Link_CarriesTheEmailAndToken_AndDecodesBack()
    {
        const string token = "CfDJ8+token/with=symbols";

        var link = new Uri(PasswordResetLinks.Build("https://app.example/", "maria+test@example.com", token));
        var query = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(link.Query);

        Assert.Equal("/reset-password", link.AbsolutePath);
        Assert.Equal("maria+test@example.com", query["email"].ToString());
        Assert.Equal(token, PasswordResetLinks.DecodeToken(query["code"]));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("***")]
    public void MissingOrGarbledCode_DecodesToNothing(string? code)
    {
        Assert.Null(PasswordResetLinks.DecodeToken(code));
    }

    [Fact]
    public void ResetLinks_WorkForThreeHours()
    {
        Assert.Equal(TimeSpan.FromHours(3), PasswordResetLinks.Lifespan);
        Assert.Equal("3 hours", PasswordResetLinks.LifespanText);
    }

    [Fact]
    public async Task Outbox_ShowsNewestFirst_AndKeepsAtMostItsCapacity()
    {
        var outbox = new DevelopmentOutbox();

        for (var i = 1; i <= DevelopmentOutbox.Capacity + 5; i++)
        {
            await outbox.SendAsync(new EmailMessage($"person{i}@example.com", "Subject", "Body"));
        }

        var newest = outbox.Newest();
        Assert.Equal(DevelopmentOutbox.Capacity, newest.Count);
        Assert.Equal($"person{DevelopmentOutbox.Capacity + 5}@example.com", newest[0].To);
        Assert.Equal("person6@example.com", newest[^1].To);
    }
}
