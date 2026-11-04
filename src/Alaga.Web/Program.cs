using Alaga.Shared;
using Alaga.Shared.Status;
using Alaga.Web;
using Alaga.Web.Components;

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

app.UseAntiforgery();

app.MapStaticAssets();

app.MapDefaultEndpoints();

app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode()
    .AddAdditionalAssemblies(
        typeof(Alaga.Shared._Imports).Assembly);

app.Run();
