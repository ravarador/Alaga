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
        [Role.Educator, Role.Parent, Role.Director, Role.RegionalManager, Role.BillingAdmin, Role.Owner];

    /// <summary>
    /// Roles held at the centres the inviter looks after, who may invite people there: a director
    /// at their centre, a regional manager at each of theirs (Milestone 4.3, task 1).
    /// </summary>
    public static readonly IReadOnlySet<Role> CentreManagers = new HashSet<Role> { Role.Director, Role.RegionalManager };

    /// <summary>The roles this inviter may give, in form order.</summary>
    public static IReadOnlyList<Role> RolesFor(ClaimsPrincipal inviter)
    {
        var roles = AlagaClaims.RolesOf(inviter);
        if (roles.Any(r => r.Role == Role.Owner))
        {
            return Invitable;
        }
        return roles.Any(r => CentreManagers.Contains(r.Role) && r.CentreId is not null)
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
        return roles.Where(r => CentreManagers.Contains(r.Role) && r.CentreId is not null).Select(r => r.CentreId!.Value).ToHashSet();
    }

    /// <summary>Why this invitation isn't allowed, or null when it is.</summary>
    public static string? Refusal(ClaimsPrincipal inviter, Role role, Guid? centreId)
    {
        if (!RolesFor(inviter).Contains(role))
        {
            return Alaga.Ratios.Localization.Words.Of("Your role can't invite someone as {0}.", RoleNames.Of(role));
        }
        if (OrganisationWide.Contains(role))
        {
            return centreId is null ? null : Alaga.Ratios.Localization.Words.Of("{0} covers the whole organisation, so don't choose a centre.", RoleNames.Of(role));
        }
        if (centreId is not { } centre)
        {
            return Alaga.Ratios.Localization.Words.Of("Choose the centre this person will be {0} at.", RoleNames.Of(role).ToLowerInvariant());
        }
        var centres = CentresFor(inviter);
        return centres is null || centres.Contains(centre) ? null : Alaga.Ratios.Localization.Words.Of("You can only invite people to a centre you look after.");
    }
}

/// <summary>The names people see for each role.</summary>
public static class RoleNames
{
    public static string Of(Role role) => role switch
    {
        Role.Owner => Alaga.Ratios.Localization.Words.Of("Owner"),
        Role.RegionalManager => Alaga.Ratios.Localization.Words.Of("Regional manager"),
        Role.Director => Alaga.Ratios.Localization.Words.Of("Director"),
        Role.Educator => Alaga.Ratios.Localization.Words.Of("Educator"),
        Role.BillingAdmin => Alaga.Ratios.Localization.Words.Of("Billing admin"),
        Role.Parent => Alaga.Ratios.Localization.Words.Of("Parent"),
        _ => role.ToString(),
    };

    /// <summary>"Maple", "Maple and Oak", "Maple, Oak and Pine".</summary>
    public static string List(IEnumerable<string> names)
    {
        var all = names.ToList();
        return all.Count <= 1 ? string.Concat(all) : Alaga.Ratios.Localization.Words.Of("{0} and {1}", string.Join(", ", all[..^1]), all[^1]);
    }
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
    public Task<InvitationOutcome> InviteAsync(
        string emailAddress, string displayName, Role role, Guid? centreId, string baseUri,
        CancellationToken cancellationToken = default) =>
        InviteAsync(emailAddress, displayName, role, [centreId], baseUri, cancellationToken);

    /// <summary>
    /// Invites a person to a role at one or more centres at once, such as a regional manager for
    /// the centres in their region (Milestone 4.3, task 1): one role for each centre, and one email.
    /// An organisation-wide role takes a single null centre.
    /// </summary>
    public async Task<InvitationOutcome> InviteAsync(
        string emailAddress, string displayName, Role role, IReadOnlyList<Guid?> centreIds, string baseUri,
        CancellationToken cancellationToken = default)
    {
        var inviter = currentUser.User;
        centreIds = [.. centreIds.Distinct()];
        if (centreIds.Count == 0)
        {
            centreIds = [null];
        }
        foreach (var centreId in centreIds)
        {
            if (InvitationRules.Refusal(inviter, role, centreId) is { } refusal)
            {
                throw new InvitationRefusedException(refusal);
            }
        }
        var organisationId = AlagaClaims.OrganisationIdOf(inviter)
            ?? throw new InvitationRefusedException(Alaga.Ratios.Localization.Words.Of("You need to be signed in to an organisation to invite people."));
        // The tenant scope hides other organisations' centres, so this also checks the centres are ours.
        var organisation = await db.Organisations.SingleAsync(o => o.Id == organisationId, cancellationToken);
        var wanted = centreIds.OfType<Guid>().ToList();
        var centreNames = await db.Centres.Where(c => wanted.Contains(c.Id)).OrderBy(c => c.Name).Select(c => new { c.Id, c.Name }).ToListAsync(cancellationToken);
        if (centreNames.Count != wanted.Count)
        {
            throw new InvitationRefusedException(wanted.Count == 1
                ? Alaga.Ratios.Localization.Words.Of("That centre isn't part of your organisation.")
                : Alaga.Ratios.Localization.Words.Of("One of those centres isn't part of your organisation."));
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

        var held = await db.RoleAssignments.Where(r => r.UserId == user.Id && r.Role == role).Select(r => r.CentreId).ToListAsync(cancellationToken);
        var missing = centreIds.Where(c => !held.Contains(c)).ToList();
        if (missing.Count == 0 && user.EmailConfirmed)
        {
            return InvitationOutcome.AlreadyHasRole;
        }
        if (missing.Count > 0)
        {
            foreach (var centreId in missing)
            {
                db.RoleAssignments.Add(new RoleAssignment
                {
                    UserId = user.Id,
                    Role = role,
                    OrganisationId = organisationId,
                    CentreId = centreId,
                    CreatedAtUtc = now,
                });
            }
            await db.SaveChangesAsync(cancellationToken);
        }

        // Milestone 4.4: in the language the person chose, or else the one the inviter works in.
        var language = user.Language ?? Localization.Languages.Current;
        // "as regional manager for Maple and Oak": the centres are named when there are several.
        string AsWhat() => centreNames.Count > 1
            ? Alaga.Ratios.Localization.Words.Of("{0} for {1}", RoleNames.Of(role).ToLowerInvariant(), RoleNames.List(centreNames.Select(c => c.Name)))
            : RoleNames.Of(role).ToLowerInvariant();
        var inviterName = AlagaClaims.DisplayNameOf(inviter);
        if (!user.EmailConfirmed)
        {
            var token = await userManager.GenerateUserTokenAsync(user, InvitationTokenProvider.ProviderName, InvitationTokenProvider.Purpose);
            await email.SendAsync(Localization.Languages.In(language, () => new EmailMessage(
                emailAddress,
                Alaga.Ratios.Localization.Words.Of("{0} invited you to {1} on {2}", inviterName, organisation.Name, Product.Name),
                Alaga.Ratios.Localization.Words.Of("{0} invited you to join {1} on {2} as {3}. Open the link below to choose a password and sign in. It works for {4}.",
                    inviterName, organisation.Name, Product.Name, AsWhat(), Alaga.Ratios.Localization.Words.Of(InvitationTokenProviderOptions.LifespanText)),
                InvitationLinks.Build(baseUri, emailAddress, token))), cancellationToken);
            return isNew ? InvitationOutcome.Invited : InvitationOutcome.InvitedAgain;
        }

        // An account that already exists becomes a parent here: link it to the guardian with its
        // email, if the director added one (QA BUG-003). A new account is linked once it accepts.
        if (role == Role.Parent)
        {
            await Alaga.Web.Family.FamilyAccountLinker.LinkAsync(db, [user.Email], cancellationToken);
        }

        await email.SendAsync(Localization.Languages.In(language, () => new EmailMessage(
            emailAddress,
            Alaga.Ratios.Localization.Words.Of("You've been added to {0} on {1}", organisation.Name, Product.Name),
            Alaga.Ratios.Localization.Words.Of("{0} added you to {1} as {2}. Sign in with your usual email and password.", inviterName, organisation.Name, AsWhat()),
            baseUri.TrimEnd('/') + SignInEndpoints.SignInPath)), cancellationToken);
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
