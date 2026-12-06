using Alaga.Data.Entities;
using Alaga.Ratios;

namespace Alaga.Web.Tablets;

/// <summary>
/// The rules for staff PINs on classroom tablets (Milestone 1.2, task 4), as the website uses them:
/// <see cref="PinRules"/>, shared with the app's offline unlock (Milestone 1.7, task 5).
/// </summary>
public static class TabletRules
{
    public const int MinPinLength = PinRules.MinPinLength;

    public const int MaxPinLength = PinRules.MaxPinLength;

    public const int MaxWrongPins = PinRules.MaxWrongPins;

    public static readonly TimeSpan LockoutLength = PinRules.LockoutLength;

    public static string LockedOutMessage =>
        Alaga.Ratios.Localization.Words.Of("Too many wrong PINs. You can't unlock this tablet for {0:0} minutes, unless a director clears it from Tablets.", LockoutLength.TotalMinutes);

    /// <summary>What is wrong with a new PIN, or null when it can be used.</summary>
    public static string? CheckPin(string? pin) => PinRules.CheckPin(pin);

    /// <summary>The lockout as the server works it out (<see cref="PinRules.LockedUntil"/>): unlocks a tablet made offline don't end a run.</summary>
    public static DateTimeOffset? LockedUntil(IEnumerable<(TabletUnlockOutcome Outcome, DateTimeOffset AtUtc)> tries, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(tries);
        return PinRules.LockedUntil(tries.Select(t => new PinTry(t.Outcome, t.AtUtc)), now);
    }

    public static DateTimeOffset? LockedUntil(IEnumerable<PinTry> tries, DateTimeOffset now) => PinRules.LockedUntil(tries, now);
}
