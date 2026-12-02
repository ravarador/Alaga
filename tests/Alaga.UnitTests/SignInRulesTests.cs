using Alaga.Web.Identity;
using Microsoft.AspNetCore.Identity;

namespace Alaga.UnitTests;

/// <summary>Milestone 0.2, task 6: five wrong passwords lock an account for 15 minutes.</summary>
public class SignInRulesTests
{
    [Fact]
    public void Apply_SetsFiveAttemptsAndFifteenMinutes()
    {
        var lockout = new LockoutOptions { MaxFailedAccessAttempts = 99, DefaultLockoutTimeSpan = TimeSpan.Zero, AllowedForNewUsers = false };

        SignInRules.Apply(lockout);

        Assert.Equal(5, lockout.MaxFailedAccessAttempts);
        Assert.Equal(TimeSpan.FromMinutes(15), lockout.DefaultLockoutTimeSpan);
        Assert.True(lockout.AllowedForNewUsers);
    }

    [Fact]
    public void LockedOutMessage_SaysHowLongToWait()
    {
        Assert.Contains("15 minutes", SignInRules.LockedOutMessage);
    }
}
