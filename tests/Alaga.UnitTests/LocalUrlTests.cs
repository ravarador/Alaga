using Alaga.Web.Identity;

namespace Alaga.UnitTests;

/// <summary>Milestone 0.2, task 3: after sign-in, only addresses on this site are followed.</summary>
public class LocalUrlTests
{
    [Theory]
    [InlineData("/app")]
    [InlineData("/app/rooms?view=week")]
    [InlineData("/")]
    public void LocalAddress_IsFollowed(string returnUrl)
    {
        Assert.Equal(returnUrl, LocalUrl.OrDefault(returnUrl));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("https://elsewhere.example/app")]
    [InlineData("//elsewhere.example")]
    [InlineData("/\\elsewhere.example")]
    [InlineData("app")]
    [InlineData("javascript:alert(1)")]
    [InlineData("/app\r\nSet-Cookie: x=1")]
    public void AnythingElse_GoesToTheAppHome(string? returnUrl)
    {
        Assert.Equal("/app", LocalUrl.OrDefault(returnUrl));
    }
}
