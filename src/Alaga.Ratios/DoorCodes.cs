using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace Alaga.Ratios;

/// <summary>
/// The code a centre's tablet shows at the door, which a parent opens on their own phone to check their
/// child in or out (gaps in the plan, task 3). It proves that somebody was in front of the tablet a
/// moment ago, and nothing else: who they are is their own sign-in. It changes every
/// <see cref="ChangesEvery"/> and is worked out from the tablet's own secret, so none is ever stored, and
/// a tablet that is removed shows none that work.
/// </summary>
public static class DoorCodes
{
    public static readonly TimeSpan ChangesEvery = TimeSpan.FromSeconds(30);

    /// <summary>How long a code can be opened after the tablet showed it: long enough to sign in first.</summary>
    public static readonly TimeSpan OpensFor = TimeSpan.FromMinutes(5);

    /// <summary>How long after that a page it opened can still check a child in or out.</summary>
    public static readonly TimeSpan WorksFor = TimeSpan.FromMinutes(15);

    /// <summary>40 bits. A guess is right about once in a million million, and only a parent of the centre can try.</summary>
    public const int Length = 8;

    /// <summary>Crockford's base 32: no I, L, O or U, so a code read aloud or typed can't be mistaken for another.</summary>
    private const string Digits = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

    /// <summary>The code a tablet shows at a moment.</summary>
    /// <param name="tablet">What the server keeps of the tablet's secret.</param>
    public static string At(ReadOnlySpan<byte> tablet, DateTimeOffset now) => Of(tablet, SlotOf(now));

    /// <summary>Whether the tablet showed this code no longer than <paramref name="within"/> ago.</summary>
    /// <param name="code">As <see cref="Read"/> gives it.</param>
    public static bool Showed(ReadOnlySpan<byte> tablet, string code, DateTimeOffset now, TimeSpan within)
    {
        ArgumentNullException.ThrowIfNull(code);
        var typed = Encoding.ASCII.GetBytes(code);
        var latest = SlotOf(now);
        var shown = false;
        // Every one is compared, so the time it takes says nothing about which came close.
        for (var slot = SlotOf(now - within); slot <= latest; slot++)
        {
            shown |= CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Of(tablet, slot)), typed);
        }
        return shown;
    }

    /// <summary>A code as somebody typed it, or null when it can't be one: small letters, spaces and dashes are fine, and so are O for 0 and I or L for 1.</summary>
    public static string? Read(string? typed)
    {
        if (typed is null || typed.Length > 40)
        {
            return null;
        }
        var code = new StringBuilder(Length);
        foreach (var typedLetter in typed)
        {
            if (char.IsWhiteSpace(typedLetter) || typedLetter == '-')
            {
                continue;
            }
            var letter = char.ToUpperInvariant(typedLetter) switch { 'O' => '0', 'I' or 'L' => '1', var other => other };
            if (!Digits.Contains(letter, StringComparison.Ordinal))
            {
                return null;
            }
            code.Append(letter);
        }
        return code.Length == Length ? code.ToString() : null;
    }

    /// <summary>A code as people read it: "K7QM-4TZD".</summary>
    public static string Show(string code)
    {
        ArgumentNullException.ThrowIfNull(code);
        return $"{code[..(Length / 2)]}-{code[(Length / 2)..]}";
    }

    private static long SlotOf(DateTimeOffset at) => at.ToUnixTimeSeconds() / (long)ChangesEvery.TotalSeconds;

    private static string Of(ReadOnlySpan<byte> tablet, long slot)
    {
        Span<byte> hash = stackalloc byte[HMACSHA256.HashSizeInBytes];
        HMACSHA256.HashData(tablet, Encoding.ASCII.GetBytes($"door {slot}"), hash);
        var bits = BinaryPrimitives.ReadUInt64BigEndian(hash);
        Span<char> code = stackalloc char[Length];
        for (var i = 0; i < Length; i++)
        {
            code[i] = Digits[(int)(bits >> (59 - 5 * i)) & 31];
        }
        return new string(code);
    }
}
