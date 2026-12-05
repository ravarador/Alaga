using System.Security.Claims;
using System.Text;
using Alaga.Data;
using Alaga.Data.Entities;
using Alaga.Shared;
using Alaga.Web.Email;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Alaga.Web.Identity;

/// <summary>
/// Who may invite whom (Milestone 0.2, task 7b). An owner invites anyone, to the whole
/// organisation or one centre. A director invites educators, parents and other directors, only
/// to a centre they direct. Regional managers wait for their own screens (Milestone 4.3).
/// </summary>
public static class InvitationRules
{
    /// <summary>Roles that cover the whole organisation; the rest cover one centre.</summary>
    public static readonly IReadOnlySet<Role> OrganisationWide = new HashSet<Role> { Role.Owner, Role.BillingAdmin };

    /// <summary>The roles an invitation can give, in the order the form lists them.</summary>
    public static readonly IReadOnlyList<Role> Invitable =
        [Role.Educator, Role.Parent, Role.Director, Role.BillingAdmin, Role.Owner];

    /// <summary>The roles this inviter may give, in form order.</summary>
    public static IReadOnlyList<Role> RolesFor(ClaimsPrincipal inviter)
    {
        var roles = AlagaClaims.RolesOf(inviter);
        if (roles.Any(r => r.Role == Role.Owner))
        {
            return Invitable;
        }
        return roles.Any(r => r.Role == Role.Director)
            ? [Role.Educator, Role.Parent, Role.Director]
            : [];
    }

    /// <summary>The centres this inviter may invite into, or null for every centre in the organisation.</summary>
    public static IReadOnlySet<Guid>? CentresFor(ClaimsPrincipal inviter)
    {
        var roles = AlagaClaims.RolesOf(inviter);
        if (roles.Any(r => r.Role == Role.Owner))
        {
            return null;
        }
        return roles.Where(r => r.Role == Role.Director && r.CentreId is not null).Select(r => r.CentreId!.Value).ToHashSet();
    }

    /// <summary>Why this invitation isn't allowed, or null when it is.</summary>
    public static string? Refusal(ClaimsPrincipal inviter, Role role, Guid? centreId)
    {
        if (!RolesFor(inviter).Contains(role))
        {
            return "Your role can't invite someone as " + RoleNames.Of(role) + ".";
        }
        if (OrganisationWide.Contains(role))
        {
            return centreId is null ? null : RoleNames.Of(role) + " covers the whole organisation, so don't choose a centre.";
        }
        if (centreId is not { } centre)
        {
            return "Choose the centre this person will be " + RoleNames.Of(role).ToLowerInvariant() + " at.";
        }
        var centres = CentresFor(inviter);
        return centres is null || centres.Contains(centre) ? null : "You can only invite people to a centre you direct.";
    }
}

/// <summary>The names people see for each role.</summary>
public static class RoleNames
{
    public static string Of(Role role) => role switch
    {
        Role.Owner => "Owner",
        Role.RegionalManager => "Regional manager",
        Role.Director => "Director",
        Role.Educator => "Educator",
        Role.BillingAdmin => "Billing admin",
        Role.Parent => "Parent",
        _ => role.ToString(),
    };
}

/// <summary>The invitation token: like a reset token, but it works for 7 days.</summary>
public sealed class InvitationTokenProvider(
    IDataProtectionProvider dataProtectionProvider,
    IOptions<InvitationTokenProviderOptions> options,
    ILogger<DataProtectorTokenProvider<AlagaUser>> logger)
    : DataProtectorTokenProvider<AlagaUser>(dataProtectionProvider, options, logger)
{
    public const string ProviderName = "Invitation";

    public const string Purpose = "accept-invitation";
}

public sealed class InvitationTokenProviderOptions : DataProtectionTokenProviderOptions
{
    public static readonly TimeSpan Lifespan = TimeSpan.FromDays(7);

    public const string LifespanText = "7 days";

    public InvitationTokenProviderOptions()
    {
        Name = InvitationTokenProvider.ProviderName;
        TokenLifespan = Lifespan;
    }
}

/// <summary>What happened when someone was invited.</summary>
public enum InvitationOutcome
{
    /// <summary>A new account was made and an invitation email sent.</summary>
    Invited,

    /// <summary>The person was already invited but hasn't accepted; the invitation was sent again with the new role.</summary>
    InvitedAgain,

    /// <summary>The person already has an account; the role was added and they were told by email.</summary>
    RoleAdded,

    /// <summary>The person already holds this role here; nothing changed.</summary>
    AlreadyHasRole,
}

/// <summary>Invites a person to a role in the signed-in person's organisation.</summary>
public sealed class InvitationService(
    AlagaDbContext db,
    UserManager<AlagaUser> userManager,
    IEmailSender email,
    CurrentUser currentUser,
    TimeProvider timeProvider)
{
    public async Task<InvitationOutcome> InviteAsync(
        string emailAddress, string displayName, Role role, Guid? centreId, string baseUri,
        CancellationToken cancellationToken = default)
    {
        var inviter = currentUser.User;
        if (InvitationRules.Refusal(inviter, role, centreId) is { } refusal)
        {
            throw new InvitationRefusedException(refusal);
        }
        var organisationId = AlagaClaims.OrganisationIdOf(inviter)
            ?? throw new InvitationRefusedException("You need to be signed in to an organisation to invite people.");
        // The tenant scope hides other organisations' centres, so this also checks the centre is ours.
        var organisation = await db.Organisations.SingleAsync(o => o.Id == organisationId, cancellationToken);
        if (centreId is { } id && !await db.Centres.AnyAsync(c => c.Id == id, cancellationToken))
        {
            throw new InvitationRefusedException("That centre isn't part of your organisation.");
        }

        emailAddress = emailAddress.Trim();
        var now = timeProvider.GetUtcNow();
        var user = await userManager.FindByEmailAsync(emailAddress);
        var isNew = user is null;
        if (user is null)
        {
            user = new AlagaUser
            {
                UserName = emailAddress,
                Email = emailAddress,
                EmailConfirmed = false,
                DisplayName = displayName.Trim(),
                CreatedAtUtc = now,
            };
            var created = await userManager.CreateAsync(user);
            if (!created.Succeeded)
            {
                throw new InvitationRefusedException(string.Join(" ", created.Errors.Select(e => e.Description)));
            }
        }

        var alreadyHasRole = await db.RoleAssignments.AnyAsync(
            r => r.UserId == user.Id && r.Role == role && r.CentreId == centreId, cancellationToken);
        if (alreadyHasRole && user.EmailConfirmed)
        {
            return InvitationOutcome.AlreadyHasRole;
        }
        if (!alreadyHasRole)
        {
            db.RoleAssignments.Add(new RoleAssignment
            {
                UserId = user.Id,
                Role = role,
                OrganisationId = organisationId,
                CentreId = centreId,
                CreatedAtUtc = now,
            });
            await db.SaveChangesAsync(cancellationToken);
        }

        var inviterName = AlagaClaims.DisplayNameOf(inviter);
        if (!user.EmailConfirmed)
        {
            var token = await userManager.GenerateUserTokenAsync(user, InvitationTokenProvider.ProviderName, InvitationTokenProvider.Purpose);
            await email.SendAsync(new EmailMessage(
                emailAddress,
                $"{inviterName} invited you to {organisation.Name} on {Product.Name}",
                $"{inviterName} invited you to join {organisation.Name} on {Product.Name} as {RoleNames.Of(role).ToLowerInvariant()}. Open the link below to choose a password and sign in. It works for {InvitationTokenProviderOptions.LifespanText}.",
                InvitationLinks.Build(baseUri, emailAddress, token)), cancellationToken);
            return isNew ? InvitationOutcome.Invited : InvitationOutcome.InvitedAgain;
        }

        await email.SendAsync(new EmailMessage(
            emailAddress,
            $"You've been added to {organisation.Name} on {Product.Name}",
            $"{inviterName} added you to {organisation.Name} as {RoleNames.Of(role).ToLowerInvariant()}. Sign in with your usual email and password.",
            baseUri.TrimEnd('/') + SignInEndpoints.SignInPath), cancellationToken);
        return InvitationOutcome.RoleAdded;
    }
}

public sealed class InvitationRefusedException(string message) : InvalidOperationException(message);

/// <summary>The link in an invitation email.</summary>
public static class InvitationLinks
{
    public const string Path = "/accept-invitation";

    public const string ExpiredMessage =
        "This invitation has expired or has already been used. Ask the person who invited you to send a new one.";

    public static string Build(string baseUri, string email, string token) =>
        $"{baseUri.TrimEnd('/')}{Path}?email={Uri.EscapeDataString(email)}&code={WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(token))}";
}
