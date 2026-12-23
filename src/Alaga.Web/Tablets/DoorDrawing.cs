using Alaga.Ratios;
using Alaga.Shared.Classroom;
using Alaga.Web.Attendance;
using Microsoft.AspNetCore.Http.Extensions;
using Net.Codecrete.QrCodeGenerator;

namespace Alaga.Web.Tablets;

/// <summary>
/// Draws the code a tablet shows parents at the door (gaps in the plan, task 3). Scanned, it opens
/// <see cref="DoorService.Path"/> with the code in the address, on the site the tablet itself uses.
/// </summary>
public static class DoorDrawing
{
    /// <summary>The white edge around the code, in its own squares: what a reader needs to find it.</summary>
    private const int Edge = 4;

    /// <summary>The code to show now, or null when the tablet's centre leaves checking in and out to staff.</summary>
    /// <param name="site">The site's address, as <see cref="SiteOf"/> gives it.</param>
    public static DoorCode? For(TabletIdentity tablet, DateTimeOffset now, Uri site)
    {
        ArgumentNullException.ThrowIfNull(tablet);
        ArgumentNullException.ThrowIfNull(site);
        if (tablet.DoorKey is not { } key)
        {
            return null;
        }
        var code = DoorCodes.At(key, now);
        var page = new Uri(site, DoorService.Path.TrimStart('/'));
        // The middle of the four levels: a scratch or a smudge on the screen doesn't stop a phone from reading it.
        var drawn = QrCode.EncodeText($"{page}/{code}", QrCode.Ecc.Medium);
        return new DoorCode(DoorCodes.Show(code), page.Authority + page.AbsolutePath, drawn.ToGraphicsPath(Edge), drawn.Size + 2 * Edge);
    }

    /// <summary>The address people reach the site at, as this request came in.</summary>
    public static Uri SiteOf(HttpRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return new Uri(UriHelper.BuildAbsolute(request.Scheme, request.Host, request.PathBase, "/"));
    }
}
