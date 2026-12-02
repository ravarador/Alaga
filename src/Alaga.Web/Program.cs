using Alaga.Data;
using Alaga.Data.Auditing;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Shared;
using Alaga.Shared.Status;
using Alaga.Web;
using Alaga.Web.Components;
using Alaga.Web.Identity;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

// Add services to the container.
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

// "api" is resolved by Aspire service discovery; https is preferred when the API offers it.
builder.Services.AddHttpClient<IPlatformStatusClient, HttpPlatformStatusClient>(client =>
    client.BaseAddress = new Uri("https+http://api"));

// The public website is served by this app (see PublicSite), so pages such as /status can link back to it.
builder.Services.AddSingleton(new PublicWebsite("/"));

// Sign-in reads accounts from the Alaga database. Accounts (AspNetUsers) belong to no
// organisation, so the web app's context needs no tenant scope for them: it sees no
// organisation data, like the API, until sign-in picks the user's organisation.
builder.Services.AddDbContext<AlagaDbContext>(options => options.UseSqlServer(
    builder.Configuration.GetConnectionString(AlagaDbContext.ConnectionName)
    ?? throw new InvalidOperationException($"No connection string named '{AlagaDbContext.ConnectionName}'. Start the app through the AppHost.")));
// Not AddSqlServerDbContext: it pools contexts, and a pooled context can't take a tenant scope.
builder.EnrichSqlServerDbContext<AlagaDbContext>();
builder.Services.AddSingleton<ITenantContext>(new FixedTenantContext(TenantScope.None));
builder.Services.AddSingleton<IAuditActor>(FixedAuditActor.Unknown);
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddAlagaIdentitySchema();

// Sign-in: ASP.NET Core Identity with a cookie.
builder.Services.AddCascadingAuthenticationState();
builder.Services.AddScoped<AuthenticationStateProvider, IdentityRevalidatingAuthenticationStateProvider>();
builder.Services.AddAuthentication(options =>
    {
        options.DefaultScheme = IdentityConstants.ApplicationScheme;
        options.DefaultSignInScheme = IdentityConstants.ExternalScheme;
    })
    .AddIdentityCookies();
builder.Services.ConfigureApplicationCookie(options =>
{
    options.LoginPath = SignInEndpoints.SignInPath;
    options.LogoutPath = SignInEndpoints.SignOutPath;
});
builder.Services.AddAuthorization();
builder.Services.AddIdentityCore<AlagaUser>()
    .AddEntityFrameworkStores<AlagaDbContext>()
    .AddSignInManager()
    .AddClaimsPrincipalFactory<AlagaClaimsPrincipalFactory>()
    .AddDefaultTokenProviders();

var app = builder.Build();

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}
app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.UseHttpsRedirection();

// The website's addresses (/, /day, ...) become its pages in wwwroot/site before routing picks an endpoint.
app.UsePublicSite();
app.UseRouting();

app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();

app.MapStaticAssets();

app.MapDefaultEndpoints();
app.MapSignOutEndpoint();

app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode()
    .AddAdditionalAssemblies(
        typeof(Alaga.Shared._Imports).Assembly);

app.Run();
