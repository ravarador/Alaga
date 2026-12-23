using Alaga.Data.Entities;
using Alaga.Ratios.Localization;

namespace Alaga.Ratios;

/// <summary>
/// What a child's individualized plan says (gaps in the plan, task 6): what the child has, what staff
/// watch for, and what they do. A parent agrees to exactly this, and staff read exactly this.
/// </summary>
/// <param name="SevereAllergy">It is for an allergy that can cause anaphylaxis.</param>
/// <param name="MedicalNeed">It is for another medical need, such as asthma, diabetes or epilepsy.</param>
/// <param name="Condition">What the child has: "Anaphylactic allergy to peanuts".</param>
/// <param name="Signs">What staff see when it happens.</param>
/// <param name="Steps">What staff do then, step by step.</param>
/// <param name="Medication">The medication for it: which, how much, when to give it, and where it is kept.</param>
/// <param name="CarriedBy">Who may carry the medication.</param>
/// <param name="Prevention">What staff do so that it doesn't happen.</param>
/// <param name="Devices">The medical devices the child uses, and how to use them.</param>
/// <param name="Supports">The help the child gets at the centre.</param>
/// <param name="Away">What staff do besides in an evacuation, or on an outing.</param>
/// <param name="Consulted">A health professional who helped to make it, when the parent wanted one consulted.</param>
/// <param name="Note">Anything else.</param>
public sealed record IndividualPlanContent(
    bool SevereAllergy, bool MedicalNeed, string Condition, string Signs, string Steps,
    string? Medication = null, string? CarriedBy = null, string? Prevention = null, string? Devices = null,
    string? Supports = null, string? Away = null, string? Consulted = null, string? Note = null);

/// <summary>That a parent agreed to a plan: by typing their name in the app, or on paper.</summary>
/// <param name="SignedOn">The day, in the centre's calendar.</param>
/// <param name="Relationship">Who they are to the child, when they signed in the app.</param>
/// <param name="RecordedBy">The director who typed in a form signed on paper; null when the parent signed in the app.</param>
public sealed record IndividualPlanAgreed(DateOnly SignedOn, DateTimeOffset RecordedAtUtc, string SignedBy, string? Relationship, string? RecordedBy);

/// <summary>
/// The rules of individualized plans (gaps in the plan, task 6), by province.
/// <para>
/// Ontario (O. Reg. 137/15, read on ontario.ca on December 23, 2026): a centre has an individualized plan
/// for each child with an anaphylactic allergy (s. 39(1), item 3) and for each child with medical needs,
/// a child whose chronic or acute medical condition calls for additional supports, accommodation or
/// assistance (ss. 1(1) and 39.1(1)). One plan does for both. It is made with a parent, and with any
/// regulated health professional involved in the child's care whom the parent wants consulted (ss.
/// 39(2)(a) and 39.1(2)). It says who may carry the child's medication and what to do in an allergic
/// reaction or other medical emergency (s. 39(2)(a.1) and (b)). For medical needs it also has the steps
/// that lower the risk, any medical devices and how to use them, the supports the child gets, and any
/// further steps in an evacuation or on a field trip (s. 39.1(3)). The regulation asks for no signature,
/// no yearly review and no list of who read it; the ministry's licensing manual, part 1, recommends that
/// every plan is reviewed with all staff, volunteers and students, with a record of who and when.
/// </para>
/// <para>
/// Alberta (Alta. Reg. 143/2008, Schedule 1, s. 10(3)(b), read December 22, 2026 in a copy current to
/// September 30, 2025; UNVERIFIED against the King's Printer's own text): medication a child needs to
/// prevent a medical emergency is handled under a plan that keeps it where staff and the child can reach
/// it and other children can't, and that the licence holder and the child's parent agreed on. The
/// province's Child Care Licensing Handbook (September 2025, page 13) gives an EpiPen as its example.
/// </para>
/// </summary>
public static class IndividualPlanRules
{
    // These lengths are this app's, to catch pasted documents, not a regulation's.
    public const int MaxConditionLength = 300;

    public const int MaxTextLength = 2000;

    public const int MaxCarriedByLength = 300;

    public const int MaxConsultedLength = 300;

    public const int MaxNameLength = 200;

    /// <summary>How long before the year is over a parent is asked again, and new medication is asked for.</summary>
    public const int AheadDays = 30;

    /// <summary>The plan with its text trimmed, and what is empty taken out.</summary>
    public static IndividualPlanContent Tidy(IndividualPlanContent content)
    {
        ArgumentNullException.ThrowIfNull(content);
        return content with
        {
            Condition = content.Condition?.Trim() ?? "",
            Signs = Lines(content.Signs) ?? "",
            Steps = Lines(content.Steps) ?? "",
            Medication = Lines(content.Medication),
            CarriedBy = Lines(content.CarriedBy),
            Prevention = Lines(content.Prevention),
            Devices = Lines(content.Devices),
            Supports = Lines(content.Supports),
            Away = Lines(content.Away),
            Consulted = Lines(content.Consulted),
            Note = Lines(content.Note),
        };
    }

    /// <summary>What is missing or too long in a plan, in words for the director, or null when it can be saved. Check it tidied.</summary>
    /// <param name="province">The centre's: Ontario's regulation asks for more parts.</param>
    public static string? Check(IndividualPlanContent content, string province)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (!content.SevereAllergy && !content.MedicalNeed)
        {
            return Words.Of("Choose what the plan is for.");
        }
        if (content.Condition.Length == 0)
        {
            return Words.Of("Say what the child has, for example an anaphylactic allergy to peanuts.");
        }
        if (content.Signs.Length == 0)
        {
            return Words.Of("Say which signs staff watch for.");
        }
        if (content.Steps.Length == 0)
        {
            return Words.Of("Say what staff do when it happens.");
        }
        if (province == Provinces.Ontario)
        {
            if (content.Medication is not null && content.CarriedBy is null)
            {
                return Words.Of("Say who may carry the medication, or that nobody does. Ontario asks for it in the plan.");
            }
            if (content.MedicalNeed && content.Prevention is null)
            {
                return Words.Of("Say what staff do to prevent it. Ontario asks for it in a plan for a medical need.");
            }
            if (content.MedicalNeed && content.Supports is null)
            {
                return Words.Of("Say what help the child gets at the centre. Ontario asks for it in a plan for a medical need.");
            }
        }
        foreach (var (heading, text, longest) in new[]
        {
            (Words.Of("Allergy or medical need"), content.Condition, MaxConditionLength),
            (Words.Of("Signs to watch for"), content.Signs, MaxTextLength),
            (Words.Of("What staff do"), content.Steps, MaxTextLength),
            (Words.Of("Medication"), content.Medication, MaxTextLength),
            (Words.Of("Who may carry it"), content.CarriedBy, MaxCarriedByLength),
            (Words.Of("Prevention"), content.Prevention, MaxTextLength),
            (Words.Of("Medical devices"), content.Devices, MaxTextLength),
            (Words.Of("Help at the centre"), content.Supports, MaxTextLength),
            (Words.Of("In an evacuation or on an outing"), content.Away, MaxTextLength),
            (Words.Of("Health professional consulted"), content.Consulted, MaxConsultedLength),
            (Words.Of("Good to know"), content.Note, MaxTextLength),
        })
        {
            if (text is not null && text.Length > longest)
            {
                return Words.Of("\"{0}\" is longer than {1} characters.", heading, longest);
            }
        }
        return null;
    }

    /// <summary>
    /// The last day a parent's agreement holds before the centre goes through the plan with them again: a
    /// year, by Alaga's choice. Neither province sets a time.
    /// </summary>
    public static DateOnly AgreedUntil(DateOnly signedOn) => signedOn.AddYears(1).AddDays(-1);

    /// <summary>Whether the parent agreed to the plan, and less than a year ago.</summary>
    public static bool IsAgreed(IndividualPlanAgreed? latest, DateOnly day) => latest is not null && day <= AgreedUntil(latest.SignedOn);

    /// <summary>Whether the centre waits for a parent: nobody agreed yet, or the year is over or ends within a month.</summary>
    public static bool IsAwaited(IndividualPlanAgreed? latest, DateOnly day) =>
        latest is null || AgreedUntil(latest.SignedOn) <= day.AddDays(AheadDays);

    /// <summary>What counts: the last day signed, and on that day the last one recorded.</summary>
    public static IndividualPlanAgreed? Latest(IEnumerable<IndividualPlanAgreed> agreements)
    {
        ArgumentNullException.ThrowIfNull(agreements);
        return agreements.OrderByDescending(a => a.SignedOn).ThenByDescending(a => a.RecordedAtUtc).FirstOrDefault();
    }

    /// <summary>Whether the medication is past its date.</summary>
    public static bool IsExpired(DateOnly? expiresOn, DateOnly day) => expiresOn < day;

    /// <summary>Whether the centre should ask for new medication: it is past its date, or will be within a month.</summary>
    public static bool IsExpiring(DateOnly? expiresOn, DateOnly day) => expiresOn <= day.AddDays(AheadDays);

    /// <summary>The text without spaces around it or at the ends of its lines, or null when nothing is left.</summary>
    private static string? Lines(string? text)
    {
        var lines = (text ?? "").ReplaceLineEndings("\n").Split('\n').Select(l => l.TrimEnd());
        var tidy = string.Join('\n', lines).Trim();
        return tidy.Length == 0 ? null : tidy;
    }
}

/// <summary>An individualized plan in words, the same on every screen, in the emails and on paper.</summary>
public static class IndividualPlanWords
{
    /// <summary>"A severe allergy (anaphylaxis)", "A medical need", or both.</summary>
    public static string For(IndividualPlanContent content)
    {
        ArgumentNullException.ThrowIfNull(content);
        return (content.SevereAllergy, content.MedicalNeed) switch
        {
            (true, true) => Words.Of("A severe allergy (anaphylaxis), and a medical need"),
            (true, false) => Words.Of("A severe allergy (anaphylaxis)"),
            _ => Words.Of("A medical need"),
        };
    }

    /// <summary>Everything the plan says, each part with its heading: first what staff need when it happens.</summary>
    /// <param name="medicationExpiresOn">When the medication expires, which stands with it.</param>
    public static IReadOnlyList<(string Heading, string Text)> Parts(IndividualPlanContent content, DateOnly? medicationExpiresOn = null) =>
        [.. WhenItHappens(content, medicationExpiresOn), .. Besides(content)];

    /// <summary>What staff need when it happens: what the child has, the signs, what to do, and the medication.</summary>
    public static IReadOnlyList<(string Heading, string Text)> WhenItHappens(IndividualPlanContent content, DateOnly? medicationExpiresOn = null)
    {
        ArgumentNullException.ThrowIfNull(content);
        var medication = content.Medication is { } text && medicationExpiresOn is { } day ? $"{text}\n{ExpiresText(day)}" : content.Medication;
        return Written(
            (Words.Of("Allergy or medical need"), content.Condition),
            (Words.Of("Signs to watch for"), content.Signs),
            (Words.Of("What staff do"), content.Steps),
            (Words.Of("Medication"), medication),
            (Words.Of("Who may carry it"), content.CarriedBy));
    }

    /// <summary>The rest of the plan: every other day at the centre, an evacuation and an outing.</summary>
    public static IReadOnlyList<(string Heading, string Text)> Besides(IndividualPlanContent content)
    {
        ArgumentNullException.ThrowIfNull(content);
        return Written(
            (Words.Of("Medical devices"), content.Devices),
            (Words.Of("Prevention"), content.Prevention),
            (Words.Of("Help at the centre"), content.Supports),
            (Words.Of("In an evacuation or on an outing"), content.Away),
            (Words.Of("Health professional consulted"), content.Consulted),
            (Words.Of("Good to know"), content.Note));
    }

    private static IReadOnlyList<(string Heading, string Text)> Written(params (string Heading, string? Text)[] parts) =>
        parts.Where(p => p.Text is not null).Select(p => (p.Heading, p.Text!)).ToList();

    /// <summary>"It expires on March 31, 2027."</summary>
    public static string ExpiresText(DateOnly day) => Words.Of("It expires on {0}.", Dates.Format(day, "MMMM d, yyyy"));

    /// <summary>For the office and the tablet: that the medication is past its date, or that it soon is.</summary>
    public static string ExpiryText(DateOnly expiresOn, DateOnly day) => IndividualPlanRules.IsExpired(expiresOn, day)
        ? Words.Of("The medication expired on {0}: ask the parent for a new one.", Dates.Format(expiresOn, "MMMM d, yyyy"))
        : Words.Of("The medication expires on {0}: ask the parent for a new one.", Dates.Format(expiresOn, "MMMM d, yyyy"));

    /// <summary>What a parent agrees to by signing.</summary>
    public static string Statement(string childName, bool hasMedication) => hasMedication
        ? Words.Of("I went through this plan for {0} and agree to it. Staff may give the medication in it, as the plan says.", childName)
        : Words.Of("I went through this plan for {0} and agree to it.", childName);

    /// <summary>Who signed, how and when: "Ana Santos (Mother), in the app on January 4, 2027".</summary>
    public static string Signed(IndividualPlanAgreed agreed)
    {
        ArgumentNullException.ThrowIfNull(agreed);
        var who = agreed.Relationship is { } relationship ? $"{agreed.SignedBy} ({relationship})" : agreed.SignedBy;
        var on = Dates.Format(agreed.SignedOn, "MMMM d, yyyy");
        return agreed.RecordedBy is { } by
            ? Words.Of("{0}, on paper on {1} (typed in by {2})", who, on, by)
            : Words.Of("{0}, in the app on {1}", who, on);
    }

    /// <summary>Where the plan stands with the parent.</summary>
    public static string Standing(IndividualPlanAgreed? latest, DateOnly day) => latest switch
    {
        null => Words.Of("No parent has agreed to it yet."),
        _ when !IndividualPlanRules.IsAgreed(latest, day) => Words.Of("It is over a year since a parent agreed to it: {0}.", Signed(latest)),
        _ => Words.Of("Agreed: {0}.", Signed(latest)),
    };
}
