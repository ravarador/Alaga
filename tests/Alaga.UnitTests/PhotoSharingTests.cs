using Alaga.Web.Photos;

namespace Alaga.UnitTests;

/// <summary>
/// Milestone 1.4, task 3: the product plan's rule for room photos. A family sees a photo only when
/// their child is in it, and never when a child in it has no consent.
/// </summary>
public class PhotoSharingTests
{
    private static readonly Guid Maya = Guid.NewGuid();
    private static readonly Guid Leo = Guid.NewGuid();
    private static readonly Guid Aria = Guid.NewGuid();

    [Fact]
    public void APhotoOfTheirChild_WithConsent_IsShared() =>
        Assert.True(PhotoSharing.IsSharedWithFamilyOf(Maya, [Maya], new HashSet<Guid> { Maya }));

    [Fact]
    public void APhotoOfTheirChild_WithoutConsent_IsntShared() =>
        Assert.False(PhotoSharing.IsSharedWithFamilyOf(Maya, [Maya], new HashSet<Guid>()));

    [Fact]
    public void AGroupPhoto_IsShared_OnlyWhenEveryChildInItHasConsent()
    {
        Assert.True(PhotoSharing.IsSharedWithFamilyOf(Maya, [Maya, Leo], new HashSet<Guid> { Maya, Leo }));
        Assert.True(PhotoSharing.IsSharedWithFamilyOf(Leo, [Maya, Leo], new HashSet<Guid> { Maya, Leo }));
        Assert.False(PhotoSharing.IsSharedWithFamilyOf(Maya, [Maya, Leo, Aria], new HashSet<Guid> { Maya, Leo }));
    }

    [Fact]
    public void APhotoWithoutTheirChild_IsntShared_EvenWithConsent() =>
        Assert.False(PhotoSharing.IsSharedWithFamilyOf(Aria, [Maya, Leo], new HashSet<Guid> { Maya, Leo, Aria }));
}
