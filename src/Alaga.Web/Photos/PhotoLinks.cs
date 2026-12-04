using System.Security.Claims;
using Alaga.Web.Identity;
using Alaga.Web.Tablets;
using Microsoft.AspNetCore.DataProtection;

namespace Alaga.Web.Photos;

/// <summary>
/// Short-lived links to photos (Milestone 1.1, task 5). A page that has checked the viewer may
/// see a child or contact asks for a link; the link carries the photo, its organisation and the
/// viewer and when it expires, signed and encrypted by ASP.NET Core Data Protection. The expiry is
/// in the protected text and checked against the app's <see cref="TimeProvider"/>, rather than by
/// ITimeLimitedDataProtector, whose own check reads the system clock and so can't be tested. The
/// photo endpoint serves it only to that same signed-in person,
/// in that organisation, before it expires, so a copied link is useless to anyone else and soon
/// useless to everyone.
/// </summary>
public sealed class PhotoLinks(IDataProtectionProvider dataProtection, TimeProvider time)
{
    public const string PathPrefix = "/app/photos/";

    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(15);

    private readonly IDataProtector protector = dataProtection.CreateProtector("Alaga.Photos.v1");

    /// <param name="ViewerId">The account the link was made for, or on a classroom tablet the tablet.</param>
    public sealed record PhotoKey(Guid ViewerId, Guid OrganisationId, Guid PhotoId);

    /// <summary>
    /// Who a link is for: the signed-in account, or an unlocked classroom tablet, which shows the
    /// pickup list's photos (Milestone 1.2, task 7). A tablet has no account, and its id never
    /// equals an account's.
    /// </summary>
    public static Guid? ViewerIdOf(ClaimsPrincipal viewer) => AlagaClaims.UserIdOf(viewer) ?? TabletClaims.TabletIdOf(viewer);

    /// <summary>A link for this viewer, or null when there is no photo or no signed-in viewer.</summary>
    public string? For(ClaimsPrincipal viewer, Guid organisationId, Guid? photoId)
    {
        if (photoId is not { } id || ViewerIdOf(viewer) is not { } userId)
        {
            return null;
        }
        var expires = time.GetUtcNow().Add(Lifetime).ToUnixTimeSeconds();
        var token = protector.Protect($"{userId:N}|{organisationId:N}|{id:N}|{expires.ToString(System.Globalization.CultureInfo.InvariantCulture)}");
        return PathPrefix.TrimStart('/') + token;
    }

    /// <summary>
    /// The photo a token names, when <paramref name="viewer"/> is the person it was made for and is
    /// still signed in to the same organisation; otherwise null.
    /// </summary>
    public PhotoKey? ReadFor(string token, ClaimsPrincipal viewer) =>
        Read(token) is { } key
            && ViewerIdOf(viewer) == key.ViewerId
            && AlagaClaims.OrganisationIdOf(viewer) == key.OrganisationId
                ? key
                : null;

    /// <summary>The photo a token names, or null when it is forged, damaged or expired.</summary>
    public PhotoKey? Read(string token)
    {
        try
        {
            var parts = protector.Unprotect(token).Split('|');
            if (parts.Length != 4
                || !long.TryParse(parts[3], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var expires)
                || time.GetUtcNow().ToUnixTimeSeconds() >= expires
                || !Guid.TryParseExact(parts[0], "N", out var userId)
                || !Guid.TryParseExact(parts[1], "N", out var organisationId)
                || !Guid.TryParseExact(parts[2], "N", out var photoId))
            {
                return null;
            }
            return new PhotoKey(userId, organisationId, photoId);
        }
        catch (System.Security.Cryptography.CryptographicException)
        {
            return null;
        }
    }
}
