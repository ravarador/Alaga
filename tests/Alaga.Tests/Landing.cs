using Alaga.Web.Identity;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// The page someone is on once they have signed in: a parent's own children, or Today. Who lands on
/// which is tested in <see cref="SignInTests"/> and <see cref="MainMenuScreenTests"/>.
/// </summary>
internal static class Landing
{
    /// <summary>Waits until whoever just signed in is there.</summary>
    public static Task WaitForLandingAsync(this IPage page) =>
        page.WaitForURLAsync(url => new Uri(url).AbsolutePath is LocalUrl.AppHome or AppAreas.FamilyPath);
}
