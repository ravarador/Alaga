using System.Text;
using Microsoft.AspNetCore.WebUtilities;

namespace Alaga.Web.Identity;

/// <summary>
/// The link in a password reset email. It carries Identity's reset token, which stops working
/// after <see cref="Lifespan"/> or once the password has been changed.
/// </summary>
public static class PasswordResetLinks
{
    /// <summary>How long a reset link works. Identity's default is one day; a shorter window limits a leaked email.</summary>
    public static readonly TimeSpan Lifespan = TimeSpan.FromHours(3);

    public const string LifespanText = "3 hours";

    public const string ExpiredMessage = "This link has expired or has already been used. Ask for a new one from the sign-in page.";

    public static string Build(string baseUri, string email, string token)
    {
        var code = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(token));
        return $"{baseUri.TrimEnd('/')}/reset-password?email={Uri.EscapeDataString(email)}&code={code}";
    }

    /// <summary>The token from a link's code, or null if the code is missing or garbled.</summary>
    public static string? DecodeToken(string? code)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return null;
        }
        try
        {
            return Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(code));
        }
        catch (FormatException)
        {
            return null;
        }
    }
}
