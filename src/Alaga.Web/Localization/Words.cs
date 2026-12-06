using Alaga.Ratios.Localization;
using Microsoft.AspNetCore.Identity;

namespace Alaga.Web.Localization;

/// <summary>
/// The messages of form checks (DataAnnotations), which take a resource type and a property name:
/// <c>[Required(ErrorMessageResourceType = typeof(CheckWords), ErrorMessageResourceName = nameof(CheckWords.EnterEmail))]</c>.
/// </summary>
public static class CheckWords
{
    public static string EnterEmail => Words.Of("Enter your email.");

    public static string EnterEmailAddress => Words.Of("Enter an email address, like name@example.com.");

    public static string EnterPassword => Words.Of("Enter your password.");

    public static string EnterNewPassword => Words.Of("Enter a new password.");

    public static string ChoosePassword => Words.Of("Choose a password.");

    public static string PasswordsDontMatch => Words.Of("The two passwords don't match.");

    public static string EnterRoomName => Words.Of("Enter a name for the room.");

    public static string EnterCapacity => Words.Of("Enter the licensed capacity.");

    public static string EnterFirstName => Words.Of("Enter the child's first name.");

    public static string EnterLastName => Words.Of("Enter the child's last name.");

    public static string EnterDateOfBirth => Words.Of("Enter the child's date of birth.");

    public static string CapacityRange => Words.Of("Enter the licensed capacity, from 1 to 500.");

    public static string EnterTheCentreName => Words.Of("Enter the centre's name.");

    public static string KeepTheNameUnder200Characters => Words.Of("Keep the name under 200 characters.");

    public static string EnterTheStaffMemberName => Words.Of("Enter the staff member's name.");

    public static string EnterAName => Words.Of("Enter a name.");

    public static string EnterWhatTheAlertIsAbout => Words.Of("Enter what the alert is about.");

    public static string EnterWhoInTheFamilyAnsweredAnd => Words.Of("Enter who in the family answered, and how.");

    public static string EnterTheContactName => Words.Of("Enter the contact's name.");

    public static string EnterTheRelationshipToTheChild => Words.Of("Enter the relationship to the child.");

    public static string EnterTheirName => Words.Of("Enter their name.");

    public static string EnterTheirEmail => Words.Of("Enter their email.");
}

/// <summary>
/// ASP.NET Core Identity's messages for the password rules, in the language shown now. Its own
/// English text is the key, so English stays exactly as Identity writes it.
/// </summary>
public sealed class LocalizedIdentityErrors : IdentityErrorDescriber
{
    public override IdentityError PasswordTooShort(int length) => Translated(base.PasswordTooShort(length));

    public override IdentityError PasswordRequiresUniqueChars(int uniqueChars) => Translated(base.PasswordRequiresUniqueChars(uniqueChars));

    public override IdentityError PasswordRequiresNonAlphanumeric() => Translated(base.PasswordRequiresNonAlphanumeric());

    public override IdentityError PasswordRequiresDigit() => Translated(base.PasswordRequiresDigit());

    public override IdentityError PasswordRequiresLower() => Translated(base.PasswordRequiresLower());

    public override IdentityError PasswordRequiresUpper() => Translated(base.PasswordRequiresUpper());

    public override IdentityError PasswordMismatch() => Translated(base.PasswordMismatch());

    private static IdentityError Translated(IdentityError error)
    {
        // Identity's English text is the key; a number in it (a length) is kept as written.
        var english = error.Description;
        return new IdentityError { Code = error.Code, Description = Words.Of(english) };
    }
}
