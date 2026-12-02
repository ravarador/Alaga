using Microsoft.AspNetCore.Identity;

namespace Alaga.Web.Identity;

/// <summary>
/// The lockout rule from Milestone 0.2: five wrong passwords in a row lock the account for a
/// while, then it unlocks by itself. A timed lockout replaces the build plan's "the director can
/// unlock it" (decision 2026-12-02): with a manual unlock, anyone who knows an email address
/// could keep that person locked out, and no one could unlock an owner.
/// </summary>
public static class SignInRules
{
    public const int MaxFailedAttempts = 5;

    public static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(15);

    public static string LockedOutMessage =>
        $"Too many wrong passwords. For your security, this account can't sign in for {LockoutDuration.TotalMinutes:0} minutes. Try again after that.";

    public static void Apply(LockoutOptions lockout)
    {
        lockout.MaxFailedAccessAttempts = MaxFailedAttempts;
        lockout.DefaultLockoutTimeSpan = LockoutDuration;
        lockout.AllowedForNewUsers = true;
    }
}
