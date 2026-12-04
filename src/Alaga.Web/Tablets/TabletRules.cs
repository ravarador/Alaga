using Alaga.Data.Entities;
using Alaga.Web.Identity;

namespace Alaga.Web.Tablets;

/// <summary>
/// The rules for staff PINs on classroom tablets (Milestone 1.2, task 4; docs/design/phase-1-spike.md,
/// section 5): 4 to 6 digits; five wrong PINs lock that person out on that tablet until a director
/// clears it or 15 minutes pass, matching the password lockout (<see cref="SignInRules"/>).
/// </summary>
public static class TabletRules
{
    public const int MinPinLength = 4;

    public const int MaxPinLength = 6;

    public const int MaxWrongPins = SignInRules.MaxFailedAttempts;

    public static readonly TimeSpan LockoutLength = SignInRules.LockoutDuration;

    public static string LockedOutMessage =>
        $"Too many wrong PINs. You can't unlock this tablet for {LockoutLength.TotalMinutes:0} minutes, unless a director clears it from Tablets.";

    /// <summary>What is wrong with a new PIN, or null when it can be used.</summary>
    public static string? CheckPin(string? pin) =>
        pin is null || pin.Length < MinPinLength || pin.Length > MaxPinLength || !pin.All(char.IsAsciiDigit)
            ? $"A PIN is {MinPinLength} to {MaxPinLength} digits."
            : null;

    /// <summary>
    /// Until when one person is locked out on one tablet, or null when they aren't, from their
    /// tries in any order. Every <see cref="MaxWrongPins"/>th wrong PIN in a row starts a lockout
    /// and the count starts again; an unlock or a director's clear ends the run and any lockout.
    /// Tries while locked out don't count.
    /// </summary>
    public static DateTimeOffset? LockedUntil(IEnumerable<(TabletUnlockOutcome Outcome, DateTimeOffset AtUtc)> tries, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(tries);
        DateTimeOffset? lockedUntil = null;
        var wrong = 0;
        foreach (var (outcome, at) in tries.OrderBy(t => t.AtUtc))
        {
            switch (outcome)
            {
                case TabletUnlockOutcome.Unlocked or TabletUnlockOutcome.Cleared:
                    wrong = 0;
                    lockedUntil = null;
                    break;
                case TabletUnlockOutcome.WrongPin when lockedUntil is null || at >= lockedUntil:
                    wrong++;
                    if (wrong == MaxWrongPins)
                    {
                        lockedUntil = at + LockoutLength;
                        wrong = 0;
                    }
                    break;
            }
        }
        return lockedUntil > now ? lockedUntil : null;
    }
}
