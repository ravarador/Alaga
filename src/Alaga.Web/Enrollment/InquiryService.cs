using System.Net.Mail;
using Alaga.Data;
using Alaga.Data.Auditing;
using Alaga.Data.Entities;
using Alaga.Data.Rules;
using Alaga.Data.Tenancy;
using Alaga.Web.Email;
using Alaga.Web.Identity;
using Alaga.Web.Setup;
using Microsoft.EntityFrameworkCore;
using Alaga.Ratios.Localization;
using Alaga.Ratios;

namespace Alaga.Web.Enrollment;

/// <summary>
/// A centre as the public inquiry form shows it, with its written waitlist policy (Milestone 2.5,
/// task 2) when the form shows one.
/// </summary>
public sealed record InquiryCentre(Guid Id, string Name, string? WaitlistPolicy = null)
{
    /// <summary>The kinds of care the form asks the family to choose from: none unless the centre gives more than one (Alberta).</summary>
    public IReadOnlyList<CareProgram> Programs { get; init; } = [];
}

/// <summary>What a family types on the inquiry form. Dates come as the form's yyyy-MM-dd text.</summary>
public sealed record InquiryInput(
    string? ChildFirstName, string? ChildLastName, DateOnly? ChildDateOfBirth, DateOnly? WantedStartDate, CareDays Days,
    string? ParentName, string? ParentEmail, string? ParentPhone, string? Notes, bool Consent,
    string? Trap = null, CareProgram? Program = null);

/// <summary>What sending the form gave: sent, or the sentences to show.</summary>
public sealed record InquiryResult(bool Sent, IReadOnlyList<string> Problems)
{
    public static readonly InquiryResult Ok = new(true, []);

    public static InquiryResult Refused(params string[] problems) => new(false, problems);
}

/// <summary>One inquiry as the centre lists it.</summary>
public sealed record InquiryRow(
    Guid Id, string ChildName, DateOnly ChildDateOfBirth, DateOnly WantedStartDate, CareDays Days,
    string ParentName, string ParentEmail, string? ParentPhone, string? Notes, DateTimeOffset ReceivedAt);

/// <summary>
/// Turns away a sender who sends too many inquiries: at most <see cref="PerHour"/> an hour from
/// one address, in this web server's memory.
/// </summary>
public sealed class InquiryLimiter() : HourlyLimiter(PerHour)
{
    public const int PerHour = 5;
}

/// <summary>
/// The public inquiry form (Milestone 2.5, task 1): a family asks a centre about a place without
/// signing in. The link names the centre by its ID, which the director copies from the Enrollment
/// page. An inquiry is written as "Inquiry form" and audited; the family gets an email that it
/// arrived, which repeats nothing they typed, so the form can't be used to send others a message.
/// The centre's managers (<see cref="SetupAccess.CanManageEnrollment"/>) list a centre's inquiries.
/// </summary>
public sealed class InquiryService(
    IDbContextFactory<AlagaDbContext> dbFactory,
    DbContextOptions<AlagaDbContext> options,
    CurrentUser currentUser,
    TimeProvider time,
    IEmailSender email,
    InquiryLimiter limiter,
    ILogger<InquiryService> logger)
{
    /// <summary>The name the audit log shows for an inquiry.</summary>
    public const string ActorName = "Inquiry form";

    public const string TooMany = "Too many inquiries were sent from here. Try again in an hour, or call the centre.";

    public const string NotAllowed = "You can't see this centre's inquiries.";

    /// <summary>
    /// The form takes children younger than this: the Child Care and Early Years Act, 2014, s. 2(1),
    /// defines a child as "a person who is younger than 13 years old" (e-Laws, read Dec 5, 2026).
    /// Alberta's Child Care Licensing Handbook (September 2025) says the same under "Child", except
    /// for a child with a special need, who may be 13: that family has to call the centre, which can
    /// add the child itself.
    /// </summary>
    public const int OldestYears = 13;

    /// <summary>The public form's address for a centre.</summary>
    public static string FormPath(Guid centreId) => $"/inquire/{centreId}";

    /// <summary>The centre the form is for, or null when there is no such centre.</summary>
    public async Task<InquiryCentre?> CentreAsync(Guid centreId, CancellationToken cancellationToken = default)
    {
        await using var db = SystemContext();
        if (await db.Centres.AsNoTracking().SingleOrDefaultAsync(c => c.Id == centreId, cancellationToken) is not { } centre)
        {
            return null;
        }
        var programs = WaitlistRules.ProgramsIn(await WaitlistService.RulesAsync(db, centre, cancellationToken));
        return new InquiryCentre(centre.Id, centre.Name, centre.WaitlistPolicy) { Programs = programs.Count > 1 ? programs : [] };
    }

    /// <summary>Today at the centre, for the form's date limits.</summary>
    public async Task<DateOnly?> TodayAtAsync(Guid centreId, CancellationToken cancellationToken = default)
    {
        await using var db = SystemContext();
        var zone = await db.Centres.Where(c => c.Id == centreId).Select(c => c.TimeZoneId).SingleOrDefaultAsync(cancellationToken);
        return zone is null ? null : Today(zone);
    }

    /// <summary>
    /// What is wrong with an inquiry, in the order the form asks, or nothing. Dates are checked
    /// against <paramref name="today"/> at the centre.
    /// </summary>
    /// <param name="rules">
    /// The rules that place children at the centre (<see cref="WaitlistRules.RulesAt"/>). When they
    /// have more than one kind of care, the family has to choose one.
    /// </param>
    public static IReadOnlyList<string> Check(InquiryInput input, DateOnly today, IReadOnlyCollection<RatioRule> rules)
    {
        ArgumentNullException.ThrowIfNull(input);
        var problems = new List<string>();
        if (string.IsNullOrWhiteSpace(input.ChildFirstName) || string.IsNullOrWhiteSpace(input.ChildLastName))
        {
            problems.Add(Words.Of("Enter your child's first and last name."));
        }
        else if (input.ChildFirstName.Trim().Length > Inquiry.MaxNameLength || input.ChildLastName.Trim().Length > Inquiry.MaxNameLength)
        {
            problems.Add(Words.Of("Your child's names can be at most {0} characters each.", Inquiry.MaxNameLength));
        }
        if (input.ChildDateOfBirth is not { } born)
        {
            problems.Add(Words.Of("Enter your child's date of birth, or the expected one."));
        }
        else if (born > today.AddYears(1) || born <= today.AddYears(-OldestYears))
        {
            problems.Add(Words.Of("Check your child's date of birth: it should be within the last {0} years, or the expected date within a year.", OldestYears - 1));
        }
        if (WaitlistRules.ProgramsIn(rules) is { Count: > 1 } programs)
        {
            if (input.Program is not { } program || !programs.Contains(program))
            {
                problems.Add(Words.Of("Choose the kind of care you'd like."));
            }
            else if (input is { ChildDateOfBirth: { } childBorn, WantedStartDate: { } firstDay } && WaitlistRules.AnotherProgramFits(rules, program, childBorn, firstDay))
            {
                problems.Add(Words.Of("{0} isn't for a child of that age on the day you'd start. Choose another kind of care, or check the dates.", AgeGroupNames.Program(program)));
            }
        }
        if (input.WantedStartDate is not { } start)
        {
            problems.Add(Words.Of("Enter the date you'd like care to start."));
        }
        else if (start < today || start > today.AddYears(3))
        {
            problems.Add(Words.Of("The start date should be from today to three years from now."));
        }
        if ((input.Days & CareDays.Weekdays) == CareDays.None || (input.Days & ~CareDays.Weekdays) != CareDays.None)
        {
            problems.Add(Words.Of("Choose at least one day of the week."));
        }
        if (string.IsNullOrWhiteSpace(input.ParentName))
        {
            problems.Add(Words.Of("Enter your name."));
        }
        else if (input.ParentName.Trim().Length > Inquiry.MaxParentNameLength)
        {
            problems.Add(Words.Of("Your name can be at most {0} characters.", Inquiry.MaxParentNameLength));
        }
        if (!IsEmail(input.ParentEmail))
        {
            problems.Add(Words.Of("Enter your email address, so the centre can reply."));
        }
        if (input.ParentPhone is { } phone && phone.Trim().Length > Inquiry.MaxPhoneLength)
        {
            problems.Add(Words.Of("The phone number can be at most {0} characters.", Inquiry.MaxPhoneLength));
        }
        if (input.Notes is { } notes && notes.Trim().Length > Inquiry.MaxNotesLength)
        {
            problems.Add(Words.Of("Anything else can be at most {0} characters.", Inquiry.MaxNotesLength));
        }
        if (!input.Consent)
        {
            problems.Add(Words.Of("Tick the box to let the centre keep these details and contact you."));
        }
        return problems;
    }

    /// <summary>
    /// Sends an inquiry to the centre. <paramref name="sender"/> identifies who sent it (their
    /// address), for <see cref="InquiryLimiter"/>. A form with the hidden trap field filled in is a
    /// robot's: it looks sent, and nothing is kept. The family's email carries their private link
    /// to their child's place on the waitlist (task 2), on <paramref name="baseUri"/>.
    /// </summary>
    public async Task<InquiryResult> SubmitAsync(
        Guid centreId, InquiryInput input, string sender, string baseUri, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentException.ThrowIfNullOrEmpty(sender);
        ArgumentException.ThrowIfNullOrEmpty(baseUri);
        Centre? centre;
        List<RatioRule> rules = [];
        await using (var system = SystemContext())
        {
            centre = await system.Centres.AsNoTracking().SingleOrDefaultAsync(c => c.Id == centreId, cancellationToken);
            if (centre is not null)
            {
                rules = await WaitlistService.RulesAsync(system, centre, cancellationToken);
            }
        }
        if (centre is null)
        {
            return InquiryResult.Refused(Words.Of("This inquiry form's link isn't right. Ask the centre for it again."));
        }
        var problems = Check(input, Today(centre.TimeZoneId), rules);
        if (problems.Count > 0)
        {
            return new InquiryResult(false, problems);
        }
        if (!limiter.TryTake(sender))
        {
            logger.LogWarning("Too many inquiries from one sender to centre {CentreId}", centreId);
            return InquiryResult.Refused(Words.Of(TooMany));
        }
        if (!string.IsNullOrEmpty(input.Trap))
        {
            logger.LogInformation("An inquiry to centre {CentreId} filled in the hidden field and was dropped", centreId);
            return InquiryResult.Ok;
        }

        // A centre that gives one kind of care doesn't ask, and that is the one the family wants.
        CareProgram? wanted = WaitlistRules.ProgramsIn(rules) switch { [] => null, [var only] => only, _ => input.Program };
        var parentEmail = input.ParentEmail!.Trim();
        var (token, hash) = WaitlistLinks.Create();
        await using (var db = new AlagaDbContext(
            options, new FixedTenantContext(TenantScope.ForOrganisation(centre.OrganisationId)), new FixedAuditActor(null, ActorName), time))
        {
            db.Inquiries.Add(new Inquiry
            {
                Id = Guid.NewGuid(), OrganisationId = centre.OrganisationId, CentreId = centre.Id,
                ChildFirstName = input.ChildFirstName!.Trim(), ChildLastName = input.ChildLastName!.Trim(),
                ChildDateOfBirth = input.ChildDateOfBirth!.Value, WantedStartDate = input.WantedStartDate!.Value, Days = input.Days,
                Program = wanted,
                ParentName = input.ParentName!.Trim(), ParentEmail = parentEmail,
                ParentPhone = string.IsNullOrWhiteSpace(input.ParentPhone) ? null : input.ParentPhone.Trim(),
                Notes = string.IsNullOrWhiteSpace(input.Notes) ? null : input.Notes.Trim(),
                ReceivedAtUtc = time.GetUtcNow(),
                PositionLinkHash = hash,
                // Milestone 4.4: the language of the form, for the centre's later emails to the family.
                Language = Alaga.Web.Localization.Languages.Current,
            });
            await db.SaveChangesAsync(cancellationToken);
        }

        try
        {
            var link = WaitlistLinks.Build(baseUri, token);
            await email.SendAsync(new EmailMessage(
                parentEmail,
                Alaga.Ratios.Localization.Words.Of("Your inquiry to {0}", centre.Name),
                Alaga.Ratios.Localization.Words.Of("{0} has your inquiry about a place for your child. The centre will contact you.", centre.Name) + "\n\n"
                + Alaga.Ratios.Localization.Words.Of("Your child is now on the centre's waitlist, at no cost. See their place on it here: {0}", link) + "\n"
                + Alaga.Ratios.Localization.Words.Of("Keep this link to yourself: anyone with it sees your child's place.") + "\n\n"
                + Alaga.Ratios.Localization.Words.Of("If you didn't send it, you can ignore this email."), link), cancellationToken);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // The inquiry is kept; the centre still sees it.
            logger.LogWarning(e, "The email confirming an inquiry to centre {CentreId} didn't go out", centreId);
        }
        return InquiryResult.Ok;
    }

    /// <summary>The centres whose inquiries the signed-in person sees.</summary>
    public async Task<IReadOnlyList<InquiryCentre>> CentresAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        return (await db.Centres.AsNoTracking().OrderBy(c => c.Name).ToListAsync(cancellationToken))
            .Where(c => SetupAccess.CanManageEnrollment(currentUser.User, c.Id))
            .Select(c => new InquiryCentre(c.Id, c.Name))
            .ToList();
    }

    /// <summary>A centre's inquiries, newest first, with the times local to the centre.</summary>
    public async Task<IReadOnlyList<InquiryRow>> ListAsync(Guid centreId, CancellationToken cancellationToken = default)
    {
        if (!SetupAccess.CanManageEnrollment(currentUser.User, centreId))
        {
            throw new InvalidOperationException(NotAllowed);
        }
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var zoneId = await db.Centres.Where(c => c.Id == centreId).Select(c => c.TimeZoneId).SingleOrDefaultAsync(cancellationToken);
        if (zoneId is null)
        {
            return [];
        }
        var zone = CentreTime.Zone(zoneId);
        var rows = await db.Inquiries.AsNoTracking()
            .Where(i => i.CentreId == centreId)
            .OrderByDescending(i => i.ReceivedAtUtc)
            .ToListAsync(cancellationToken);
        return rows.Select(i => new InquiryRow(
            i.Id, $"{i.ChildFirstName} {i.ChildLastName}", i.ChildDateOfBirth, i.WantedStartDate, i.Days,
            i.ParentName, i.ParentEmail, i.ParentPhone, i.Notes, TimeZoneInfo.ConvertTime(i.ReceivedAtUtc, zone))).ToList();
    }

    /// <summary>The days as the centre reads them: "Monday to Friday", or "Monday, Wednesday, Friday".</summary>
    public static string Describe(CareDays days)
    {
        if ((days & CareDays.Weekdays) == CareDays.Weekdays)
        {
            return Alaga.Ratios.Localization.Words.Of("Monday to Friday");
        }
        return string.Join(", ", Enum.GetValues<CareDays>()
            .Where(d => d is not (CareDays.None or CareDays.Weekdays) && days.HasFlag(d))
            .Select(DayName));
    }

    private static string DayName(CareDays day) => day switch
    {
        CareDays.Monday => Alaga.Ratios.Localization.Words.Of("Monday"),
        CareDays.Tuesday => Alaga.Ratios.Localization.Words.Of("Tuesday"),
        CareDays.Wednesday => Alaga.Ratios.Localization.Words.Of("Wednesday"),
        CareDays.Thursday => Alaga.Ratios.Localization.Words.Of("Thursday"),
        CareDays.Friday => Alaga.Ratios.Localization.Words.Of("Friday"),
        _ => day.ToString(),
    };

    private static bool IsEmail(string? text)
    {
        var trimmed = text?.Trim();
        return !string.IsNullOrEmpty(trimmed)
            && trimmed.Length <= Inquiry.MaxEmailLength
            && MailAddress.TryCreate(trimmed, out var address)
            && address.Address == trimmed
            && address.Host.Contains('.', StringComparison.Ordinal);
    }

    private DateOnly Today(string timeZoneId) =>
        CentreTime.DayAt(time.GetUtcNow(), timeZoneId);

    private AlagaDbContext SystemContext() =>
        new(options, new FixedTenantContext(TenantScope.System), FixedAuditActor.System, time);
}
