using Alaga.Ratios.Localization;

namespace Alaga.Data.Entities
{
    /// <summary>
    /// What happened at one try to unlock a classroom tablet. Stored by name. In this project, with
    /// <see cref="Alaga.Ratios.PinRules"/>, so the app can apply the lockout without a connection
    /// (Milestone 1.7, task 5), as <see cref="AgeGroup"/> is.
    /// </summary>
    public enum TabletUnlockOutcome
    {
        /// <summary>The PIN was right: the tablet unlocked for this person.</summary>
        Unlocked,

        /// <summary>The PIN was wrong.</summary>
        WrongPin,

        /// <summary>A try while the person was locked out on this tablet. It isn't checked and doesn't count.</summary>
        WhileLockedOut,

        /// <summary>A director cleared the person's lockout on this tablet.</summary>
        Cleared,
    }
}

namespace Alaga.Ratios
{
    using Alaga.Data.Entities;

    /// <summary>One try at a tablet's PIN, as the lockout counts it.</summary>
    /// <param name="Offline">Made in the app with no connection, checked on the tablet and sent later (Milestone 1.7, task 5).</param>
    public readonly record struct PinTry(TabletUnlockOutcome Outcome, DateTimeOffset AtUtc, bool Offline = false);

    /// <summary>
    /// The rules for staff PINs on classroom tablets (Milestone 1.2, task 4; docs/design/phase-1-spike.md,
    /// section 5): 4 to 6 digits; five wrong PINs lock that person out on that tablet until a director
    /// clears it or 15 minutes pass, matching the password lockout (<c>SignInRules</c> in the website,
    /// which a unit test holds equal). The website and the app's offline unlock both use them.
    /// </summary>
    public static class PinRules
    {
        public const int MinPinLength = 4;

        public const int MaxPinLength = 6;

        public const int MaxWrongPins = 5;

        public static readonly TimeSpan LockoutLength = TimeSpan.FromMinutes(15);

        /// <summary>What is wrong with a PIN, or null when it can be used.</summary>
        public static string? CheckPin(string? pin) =>
            pin is null || pin.Length < MinPinLength || pin.Length > MaxPinLength || !pin.All(char.IsAsciiDigit)
                ? Words.Of("A PIN is {0} to {1} digits.", MinPinLength, MaxPinLength)
                : null;

        /// <summary>
        /// Until when one person is locked out on one tablet, or null when they aren't, from their
        /// tries in any order. Every <see cref="MaxWrongPins"/>th wrong PIN in a row starts a lockout
        /// and the count starts again; an unlock or a director's clear ends the run and any lockout.
        /// Tries while locked out don't count. An unlock made offline ends the run only where
        /// <paramref name="offlineUnlocksCount"/>: on the tablet, which checked the PIN itself, and not
        /// on the server, which only has the tablet's word for it, so a tablet can't post unlocks to
        /// reset the count.
        /// </summary>
        public static DateTimeOffset? LockedUntil(IEnumerable<PinTry> tries, DateTimeOffset now, bool offlineUnlocksCount = false)
        {
            ArgumentNullException.ThrowIfNull(tries);
            DateTimeOffset? lockedUntil = null;
            var wrong = 0;
            foreach (var (outcome, at, offline) in tries.OrderBy(t => t.AtUtc))
            {
                switch (outcome)
                {
                    case TabletUnlockOutcome.Unlocked when offline && !offlineUnlocksCount:
                        break;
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
}
