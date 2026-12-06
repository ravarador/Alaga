using System.Net.Mail;
using Alaga.Data;
using Alaga.Data.Auditing;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Shared;
using Alaga.Web.Email;
using Alaga.Web.Enrollment;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Alaga.Web.SignUp;

/// <summary>Whether the public sign-up page takes new organisations (section "SignUp").</summary>
public sealed class SignUpOptions
{
    public const string Section = "SignUp";

    /// <summary>
    /// True to let anyone create an organisation. Off unless set, outside development: a site
    /// opens sign-up once its terms of service and privacy policy are published (Milestone 4.6).
    /// </summary>
    public bool Open { get; set; }
}

/// <summary>At most <see cref="PerHour"/> sign-ups an hour from one address, in this web server's memory.</summary>
public sealed class SignUpLimiter() : HourlyLimiter(PerHour)
{
    public const int PerHour = 5;
}

/// <summary>What someone types on the sign-up page.</summary>
public sealed record SignUpInput(string? OrganisationName, string? OwnerName, string? Email, string? Trap = null);

/// <summary>What sending the sign-up page gave: sent, or the sentences to show.</summary>
public sealed record SignUpResult(bool Sent, IReadOnlyList<string> Problems)
{
    public static readonly SignUpResult Ok = new(true, []);

    public static SignUpResult Refused(params string[] problems) => new(false, problems);
}

public enum SignUpLinkState
{
    /// <summary>The link can create the organisation.</summary>
    Ready,

    /// <summary>The link created its organisation already.</summary>
    Used,

    /// <summary>The link is past its time.</summary>
    Expired,

    /// <summary>No such link, or sign-up is closed.</summary>
    NotFound,
}

/// <summary>An emailed sign-up link as its page shows it. <see cref="HasAccount"/>: the email already signs in to Alaga.</summary>
public sealed record SignUpLink(SignUpLinkState State, string OrganisationName = "", string Email = "", bool HasAccount = false);

/// <summary>What finishing a sign-up gave: the new organisation and its owner, or the sentences to show.</summary>
public sealed record SignUpDone(Guid? OrganisationId, AlagaUser? Owner, IReadOnlyList<string> Problems)
{
    public static SignUpDone Refused(params string[] problems) => new(null, null, problems);
}

/// <summary>
/// Public sign-up (Milestone 4.1, task 1). Someone names their organisation and gives their name
/// and email; Alaga emails them a link, which works once within <see cref="LinkLifespan"/>. Nothing
/// but the request is kept until the link is opened, which proves the address is theirs: then the
/// organisation is created with them as its owner, with a new account (choosing a password) or,
/// when the email already signs in to Alaga, on that account once they sign in. The organisation
/// and the owner's role are written in the new organisation as its owner, so the audit log starts
/// with them. The email repeats nothing that was typed, so the page can't send others a message.
/// </summary>
public sealed class SignUpService(
    DbContextOptions<AlagaDbContext> options,
    UserManager<AlagaUser> userManager,
    TimeProvider time,
    IEmailSender email,
    SignUpLimiter limiter,
    IOptions<SignUpOptions> settings,
    ILogger<SignUpService> logger)
{
    public static readonly TimeSpan LinkLifespan = TimeSpan.FromHours(24);

    public const string LinkLifespanText = "24 hours";

    /// <summary>One email to an address in this time at most, so the page can't flood someone's inbox.</summary>
    public static readonly TimeSpan EmailGap = TimeSpan.FromMinutes(10);

    /// <summary>Requests are deleted this long after they were made, used or not.</summary>
    public static readonly TimeSpan KeptFor = TimeSpan.FromDays(7);

    public const string Path = "/sign-up";

    public const string TooMany = "Too many sign-ups were sent from here. Try again in an hour.";

    public const string Closed = "Sign-up isn't open yet.";

    public const string LinkProblem = "This link doesn't work any more. Sign up again to get a new one.";

    /// <summary>The page after sign-up: the setup wizard (task 2), where the owner sets up their first centre.</summary>
    public const string FirstPage = Setup.GetStartedService.Path;

    public static string LinkPath(string token) => $"{Path}/{token}";

    public bool IsOpen => settings.Value.Open;

    /// <summary>What is wrong with the page as sent, in the order it asks, or nothing.</summary>
    public static IReadOnlyList<string> Check(SignUpInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var problems = new List<string>();
        var organisation = input.OrganisationName?.Trim();
        if (string.IsNullOrEmpty(organisation))
        {
            problems.Add("Enter your organisation's name.");
        }
        else if (organisation.Length > SignUpRequest.MaxOrganisationNameLength)
        {
            problems.Add($"The organisation's name can be at most {SignUpRequest.MaxOrganisationNameLength} characters.");
        }
        var owner = input.OwnerName?.Trim();
        if (string.IsNullOrEmpty(owner))
        {
            problems.Add("Enter your name.");
        }
        else if (owner.Length > SignUpRequest.MaxOwnerNameLength)
        {
            problems.Add($"Your name can be at most {SignUpRequest.MaxOwnerNameLength} characters.");
        }
        if (!IsEmail(input.Email))
        {
            problems.Add("Enter your email address. We'll send the link to finish there.");
        }
        return problems;
    }

    /// <summary>
    /// Takes a sign-up and emails its link. <paramref name="sender"/> is who sent it (their
    /// address), for <see cref="SignUpLimiter"/>. A page with the hidden trap field filled in is a
    /// robot's, and a second request for an address within <see cref="EmailGap"/> sends nothing:
    /// both look sent, so the page never says whether an address has an account.
    /// </summary>
    public async Task<SignUpResult> SubmitAsync(SignUpInput input, string sender, string baseUri, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentException.ThrowIfNullOrEmpty(sender);
        ArgumentException.ThrowIfNullOrEmpty(baseUri);
        if (!IsOpen)
        {
            return SignUpResult.Refused(Closed);
        }
        var problems = Check(input);
        if (problems.Count > 0)
        {
            return new SignUpResult(false, problems);
        }
        if (!limiter.TryTake(sender))
        {
            logger.LogWarning("Too many sign-ups from one sender");
            return SignUpResult.Refused(TooMany);
        }
        if (!string.IsNullOrEmpty(input.Trap))
        {
            logger.LogInformation("A sign-up filled in the hidden field and was dropped");
            return SignUpResult.Ok;
        }

        var address = input.Email!.Trim();
        var now = time.GetUtcNow();
        var (token, hash) = WaitlistLinks.Create(); // The same kind of secret link as the waitlist's.
        await using (var db = SystemContext())
        {
            await db.SignUpRequests.Where(r => r.RequestedAtUtc < now - KeptFor).ExecuteDeleteAsync(cancellationToken);
            var since = now - EmailGap;
            if (await db.SignUpRequests.AnyAsync(r => r.Email == address && r.RequestedAtUtc > since, cancellationToken))
            {
                logger.LogInformation("A second sign-up for one address within {Gap} sent no email", EmailGap);
                return SignUpResult.Ok;
            }
            db.SignUpRequests.Add(new SignUpRequest
            {
                Id = Guid.NewGuid(), OrganisationName = input.OrganisationName!.Trim(), OwnerName = input.OwnerName!.Trim(), Email = address,
                LinkHash = hash, RequestedAtUtc = now, ExpiresAtUtc = now + LinkLifespan,
            });
            await db.SaveChangesAsync(cancellationToken);
        }

        var link = baseUri.TrimEnd('/') + LinkPath(token);
        var hasAccount = await userManager.FindByEmailAsync(address) is not null;
        try
        {
            // Milestone 4.4: in the language of the sign-up page.
            await email.SendAsync(new EmailMessage(
                address,
                Alaga.Ratios.Localization.Words.Of("Finish creating your organisation on {0}", Product.Name),
                Alaga.Ratios.Localization.Words.Of("Someone, probably you, asked to create an organisation on {0} with this email address.", Product.Name) + " "
                + (hasAccount
                    ? Alaga.Ratios.Localization.Words.Of("You already have an account with it: open the link below and sign in to add the new organisation to your account.")
                    : Alaga.Ratios.Localization.Words.Of("Open the link below to choose a password and finish.")) + " "
                + Alaga.Ratios.Localization.Words.Of("The link works once, for {0}.", Alaga.Ratios.Localization.Words.Of(LinkLifespanText)) + "\n\n"
                + Alaga.Ratios.Localization.Words.Of("If it wasn't you, you can ignore this email: nothing is created until the link is opened."), link), cancellationToken);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogWarning(e, "The email with a sign-up link didn't go out");
            return SignUpResult.Refused("The email with your link couldn't be sent. Please try again later.");
        }
        return SignUpResult.Ok;
    }

    /// <summary>The link's sign-up, as its page shows it.</summary>
    public async Task<SignUpLink> OpenAsync(string? token, CancellationToken cancellationToken = default)
    {
        var request = await FindAsync(token, cancellationToken);
        if (request is null)
        {
            return new SignUpLink(SignUpLinkState.NotFound);
        }
        var state = request.UsedAtUtc is not null ? SignUpLinkState.Used
            : request.ExpiresAtUtc <= time.GetUtcNow() ? SignUpLinkState.Expired
            : SignUpLinkState.Ready;
        var hasAccount = await userManager.FindByEmailAsync(request.Email) is not null;
        return new SignUpLink(state, request.OrganisationName, request.Email, hasAccount);
    }

    /// <summary>
    /// Finishes a sign-up for an email with no account: makes the account with <paramref name="password"/>
    /// (the email is confirmed, as the link was opened from it), then the organisation.
    /// </summary>
    public async Task<SignUpDone> FinishWithPasswordAsync(string? token, string password, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(password);
        if (await ClaimAsync(token, cancellationToken) is not { } request)
        {
            return SignUpDone.Refused(LinkProblem);
        }
        try
        {
            if (await userManager.FindByEmailAsync(request.Email) is not null)
            {
                await ReleaseAsync(request, cancellationToken);
                return SignUpDone.Refused($"{request.Email} already has an account. Sign in with it, then open the link again.");
            }
            var user = new AlagaUser
            {
                UserName = request.Email, Email = request.Email, EmailConfirmed = true, DisplayName = request.OwnerName,
                CreatedAtUtc = time.GetUtcNow(),
            };
            var created = await userManager.CreateAsync(user, password);
            if (!created.Succeeded)
            {
                await ReleaseAsync(request, cancellationToken);
                return SignUpDone.Refused([.. created.Errors.Select(e => e.Description)]);
            }
            await CreateOrganisationAsync(request, user, cancellationToken);
            return new SignUpDone(request.CreatedOrganisationId, user, []);
        }
        catch
        {
            await ReleaseAsync(request, CancellationToken.None);
            throw;
        }
    }

    /// <summary>
    /// Finishes a sign-up for an email that already has an account, signed in as <paramref name="userId"/>:
    /// the organisation is added to that account. Refused for anyone but the account the link was sent to.
    /// </summary>
    public async Task<SignUpDone> FinishForAccountAsync(string? token, Guid userId, CancellationToken cancellationToken = default)
    {
        var user = await userManager.FindByIdAsync(userId.ToString());
        var link = await FindAsync(token, cancellationToken);
        if (user is null || link is null || !string.Equals(user.Email, link.Email, StringComparison.OrdinalIgnoreCase))
        {
            return SignUpDone.Refused("This link was sent to another email address. Sign in with that address to use it.");
        }
        if (await ClaimAsync(token, cancellationToken) is not { } request)
        {
            return SignUpDone.Refused(LinkProblem);
        }
        try
        {
            await CreateOrganisationAsync(request, user, cancellationToken);
            return new SignUpDone(request.CreatedOrganisationId, user, []);
        }
        catch
        {
            await ReleaseAsync(request, CancellationToken.None);
            throw;
        }
    }

    /// <summary>Creates the organisation with <paramref name="owner"/> as its owner, in the new organisation's own scope.</summary>
    private async Task CreateOrganisationAsync(SignUpRequest request, AlagaUser owner, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var organisationId = request.CreatedOrganisationId!.Value;
        await using (var db = new AlagaDbContext(
            options, new FixedTenantContext(TenantScope.ForOrganisation(organisationId)), new FixedAuditActor(owner.Id, request.OwnerName), time))
        {
            db.Organisations.Add(new Organisation { Id = organisationId, Name = request.OrganisationName, CreatedAtUtc = now });
            db.RoleAssignments.Add(new RoleAssignment { UserId = owner.Id, Role = Role.Owner, OrganisationId = organisationId, CreatedAtUtc = now });
            await db.SaveChangesAsync(cancellationToken);
        }
        logger.LogInformation("An organisation was created by sign-up");
    }

    /// <summary>
    /// Marks the link used, once, with the id its organisation will have: of two people opening it
    /// at the same moment, only one gets the request. Null when the link isn't one, is used, is past its time, or sign-up is closed.
    /// </summary>
    private async Task<SignUpRequest?> ClaimAsync(string? token, CancellationToken cancellationToken)
    {
        if (await FindAsync(token, cancellationToken) is not { } request)
        {
            return null;
        }
        var now = time.GetUtcNow();
        var organisationId = Guid.NewGuid();
        await using var db = SystemContext();
        var claimed = await db.SignUpRequests
            .Where(r => r.Id == request.Id && r.UsedAtUtc == null && r.ExpiresAtUtc > now)
            .ExecuteUpdateAsync(set => set.SetProperty(r => r.UsedAtUtc, now).SetProperty(r => r.CreatedOrganisationId, organisationId), cancellationToken);
        if (claimed != 1)
        {
            return null;
        }
        request.UsedAtUtc = now;
        request.CreatedOrganisationId = organisationId;
        return request;
    }

    /// <summary>
    /// Gives a claimed link back when finishing failed, so it can be tried again; not once its
    /// organisation exists, so a link never makes two.
    /// </summary>
    private async Task ReleaseAsync(SignUpRequest request, CancellationToken cancellationToken)
    {
        await using var db = SystemContext();
        if (await db.Organisations.AnyAsync(o => o.Id == request.CreatedOrganisationId, cancellationToken))
        {
            return;
        }
        await db.SignUpRequests.Where(r => r.Id == request.Id)
            .ExecuteUpdateAsync(set => set.SetProperty(r => r.UsedAtUtc, (DateTimeOffset?)null).SetProperty(r => r.CreatedOrganisationId, (Guid?)null), cancellationToken);
    }

    private async Task<SignUpRequest?> FindAsync(string? token, CancellationToken cancellationToken)
    {
        if (!IsOpen || WaitlistLinks.HashOf(token) is not { } hash)
        {
            return null;
        }
        await using var db = SystemContext();
        return await db.SignUpRequests.AsNoTracking().SingleOrDefaultAsync(r => r.LinkHash == hash, cancellationToken);
    }

    private static bool IsEmail(string? text)
    {
        var trimmed = text?.Trim();
        return !string.IsNullOrEmpty(trimmed)
            && trimmed.Length <= SignUpRequest.MaxEmailLength
            && MailAddress.TryCreate(trimmed, out var address)
            && address.Address == trimmed
            && address.Host.Contains('.', StringComparison.Ordinal);
    }

    private AlagaDbContext SystemContext() =>
        new(options, new FixedTenantContext(TenantScope.System), FixedAuditActor.System, time);
}
