using Alaga.Data.Entities;
using Alaga.Ratios.Localization;

namespace Alaga.Web.Children;

/// <summary>A change to a child's record that is refused, with a message for the person making it.</summary>
public sealed class ChildrenRefusedException(string message) : Exception(message);

/// <summary>The checks and wording for children's records that need no database.</summary>
public static class ChildRules
{
    /// <summary>
    /// A "child" is a person younger than 13 years old (Child Care and Early Years Act, 2014,
    /// s. 2(1), definition of "child"; checked on e-Laws, Dec 4, 2026).
    /// </summary>
    public const int ChildUnderYears = 13;

    /// <summary>
    /// In Alberta, "a child under the age of 13 years, or a child under the age of 14 years who,
    /// because of a special need, requires childcare" (Child Care Licensing Handbook, September
    /// 2025, "Child"; read December 22, 2026). Whether a child of 13 has such a need is the
    /// centre's to say, so Alaga takes one there.
    /// </summary>
    public const int AlbertaSpecialNeedUnderYears = 14;

    public static string CleanName(string? name, string what, int maxLength, bool required = true)
    {
        var cleaned = name?.Trim() ?? "";
        if (cleaned.Length == 0)
        {
            return required ? throw new ChildrenRefusedException(Words.Of("Enter {0}.", what)) : "";
        }
        if (cleaned.Length > maxLength)
        {
            throw new ChildrenRefusedException(Words.Of("{0} is too long. Keep it under {1} characters.", char.ToUpperInvariant(what[0]) + what[1..], maxLength));
        }
        return cleaned;
    }

    /// <summary>Refuses a birth date in the future, or one that makes the child too old for child care in the centre's province.</summary>
    public static void CheckDateOfBirth(DateOnly dateOfBirth, DateOnly today, string province)
    {
        if (dateOfBirth > today)
        {
            throw new ChildrenRefusedException(Words.Of("The date of birth can't be in the future."));
        }
        if (province == Provinces.Alberta)
        {
            if (dateOfBirth <= today.AddYears(-AlbertaSpecialNeedUnderYears))
            {
                throw new ChildrenRefusedException(Words.Of(
                    "Child care is for children under {0}, or under {1} with a special need. Check the date of birth.", ChildUnderYears, AlbertaSpecialNeedUnderYears));
            }
        }
        else if (dateOfBirth <= today.AddYears(-ChildUnderYears))
        {
            throw new ChildrenRefusedException(Words.Of("Child care is for children under {0}. Check the date of birth.", ChildUnderYears));
        }
    }

    /// <summary>
    /// A child's age as staff say it: in months up to two years ("18 months"), then in years and
    /// months ("3 years 2 months").
    /// </summary>
    public static string AgeText(DateOnly dateOfBirth, DateOnly today)
    {
        var months = (today.Year - dateOfBirth.Year) * 12 + today.Month - dateOfBirth.Month;
        if (today.Day < dateOfBirth.Day)
        {
            months--;
        }
        months = Math.Max(months, 0);

        if (months < 1)
        {
            var days = today.DayNumber - dateOfBirth.DayNumber;
            return days == 1 ? Words.Of("1 day") : Words.Of("{0} days", Math.Max(days, 0));
        }
        if (months < 24)
        {
            return months == 1 ? Words.Of("1 month") : Words.Of("{0} months", months);
        }

        var years = months / 12;
        var rest = months % 12;
        var yearText = Words.Of("{0} years", years);
        return rest == 0 ? yearText : rest == 1 ? Words.Of("{0} 1 month", yearText) : Words.Of("{0} {1} months", yearText, rest);
    }
}
