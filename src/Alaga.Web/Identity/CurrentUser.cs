using System.Security.Claims;
using Alaga.Data.Auditing;
using Alaga.Data.Tenancy;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Server.Circuits;

namespace Alaga.Web.Identity;

/// <summary>
/// The person behind the current request or interactive page, for services that can't take the
/// signed-in user as a parameter (the database context's tenant scope and audit actor).
/// </summary>
/// <remarks>
/// Set by <see cref="CurrentUserMiddleware"/> for each HTTP request, and by
/// <see cref="CurrentUserCircuitHandler"/> for each interactive page's circuit, which outlives the
/// request that opened it. This follows Microsoft's guidance for passing the user to services in
/// Blazor Server ("Circuit handler to capture users for custom services").
/// </remarks>
public sealed class CurrentUser
{
    private static readonly ClaimsPrincipal SignedOut = new(new ClaimsIdentity());

    public ClaimsPrincipal User { get; set; } = SignedOut;
}

/// <summary>Records each HTTP request's user in <see cref="CurrentUser"/>. Runs after authentication.</summary>
public static class CurrentUserMiddleware
{
    public static IApplicationBuilder UseCurrentUser(this IApplicationBuilder app) =>
        app.Use(async (context, next) =>
        {
            context.RequestServices.GetRequiredService<CurrentUser>().User = context.User;
            await next(context);
        });
}

/// <summary>Records an interactive page's user in <see cref="CurrentUser"/> for the life of its circuit.</summary>
public sealed class CurrentUserCircuitHandler(
    AuthenticationStateProvider authenticationStateProvider,
    CurrentUser currentUser)
    : CircuitHandler, IDisposable
{
    public override Task OnCircuitOpenedAsync(Circuit circuit, CancellationToken cancellationToken)
    {
        authenticationStateProvider.AuthenticationStateChanged += OnAuthenticationChanged;
        return base.OnCircuitOpenedAsync(circuit, cancellationToken);
    }

    public override async Task OnConnectionUpAsync(Circuit circuit, CancellationToken cancellationToken)
    {
        var state = await authenticationStateProvider.GetAuthenticationStateAsync();
        currentUser.User = state.User;
    }

    private void OnAuthenticationChanged(Task<AuthenticationState> task) => _ = UpdateAsync(task);

    private async Task UpdateAsync(Task<AuthenticationState> task)
    {
        try
        {
            currentUser.User = (await task).User;
        }
        catch (Exception)
        {
            // A failed authentication state leaves the previous user in place; revalidation
            // signs the person out if their sign-in is no longer valid.
        }
    }

    public void Dispose() => authenticationStateProvider.AuthenticationStateChanged -= OnAuthenticationChanged;
}

/// <summary>The tenant scope of the signed-in person: their current organisation, or none.</summary>
public sealed class SignedInTenantContext(CurrentUser currentUser) : ITenantContext
{
    public TenantScope Scope =>
        AlagaClaims.OrganisationIdOf(currentUser.User) is { } organisationId
            ? TenantScope.ForOrganisation(organisationId)
            : TenantScope.None;
}

/// <summary>The audit log's "who" for the signed-in person, or "Unknown" when signed out.</summary>
public sealed class SignedInAuditActor(CurrentUser currentUser) : IAuditActor
{
    public Guid? UserId => AlagaClaims.UserIdOf(currentUser.User);

    public string Name =>
        Tablets.TabletClaims.IsTablet(currentUser.User)
            // A classroom tablet: the staff member who unlocked it, and which tablet.
            ? $"{AlagaClaims.DisplayNameOf(currentUser.User)} on tablet {Tablets.TabletClaims.TabletNameOf(currentUser.User)}"
            : UserId is null ? FixedAuditActor.Unknown.Name
            : AlagaClaims.DisplayNameOf(currentUser.User) is not { Length: > 0 } name ? FixedAuditActor.Unknown.Name
            // Milestone 4.5, task 1: in a support session, "Sam Lee (Alaga support)".
            : Support.SupportClaims.SessionIdOf(currentUser.User) is not null ? Support.SupportRules.ActorName(name)
            : name;
}
