using Alaga.Data;
using Alaga.Web.App;
using Alaga.Data.Auditing;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Shared;
using Alaga.Shared.Status;
using Alaga.Web;
using Alaga.Web.Children.Import;
using Alaga.Web.Menus;
using Alaga.Web.Photos;
using Alaga.Web.Push;
using Alaga.Web.Tablets;
using Alaga.Web.Components;
using Alaga.Web.Email;
using Alaga.Web.Identity;
using Alaga.Web.Localization;
using Alaga.Web.Support;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Server.Circuits;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

// Add services to the container.
// Milestone 4.4: the app's words in French come from Resources/Strings.fr.resx.
builder.Services.AddLocalization(options => options.ResourcesPath = "Resources");

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

// "api" is resolved by Aspire service discovery; https is preferred when the API offers it.
builder.Services.AddHttpClient<IPlatformStatusClient, HttpPlatformStatusClient>(client =>
    client.BaseAddress = new Uri("https+http://api"));

// The public website is served by this app (see PublicSite), so pages such as /status can link back to it.
builder.Services.AddSingleton(new PublicWebsite("/"));

// Sign-in reads accounts from the Alaga database. Accounts (AspNetUsers) belong to no
// organisation, so reading them needs no tenant scope; organisation data needs a sign-in.
// Interactive pages make a context per operation from the factory, as Microsoft advises for
// Blazor Server, since a circuit outlives what one context should. The factory is scoped, so each
// context it makes takes the tenant scope and audit actor of its request or circuit. It also
// registers the context itself as scoped, which Identity uses.
builder.Services.AddDbContextFactory<AlagaDbContext>(options => options.UseSqlServer(
    builder.Configuration.GetConnectionString(AlagaDbContext.ConnectionName)
    ?? throw new InvalidOperationException($"No connection string named '{AlagaDbContext.ConnectionName}'. Start the app through the AppHost.")),
    ServiceLifetime.Scoped);
// Not AddSqlServerDbContext: it pools contexts, and a pooled context can't take a tenant scope.
builder.EnrichSqlServerDbContext<AlagaDbContext>();
// Each request and each interactive page sees only the signed-in person's organisation, and
// its changes are logged under their name (see CurrentUser). Signed out, the scope is none.
builder.Services.AddScoped<CurrentUser>();
builder.Services.TryAddEnumerable(ServiceDescriptor.Scoped<CircuitHandler, CurrentUserCircuitHandler>());
builder.Services.AddScoped<ITenantContext, SignedInTenantContext>();
builder.Services.AddScoped<IAuditActor, SignedInAuditActor>();
builder.Services.AddScoped<MembershipReader>();
builder.Services.AddScoped<SupportReader>();
builder.Services.AddScoped<SupportService>();
// Milestone 4.5, task 2: a beat each minute the website is up, for the status page's uptime.
builder.Services.AddHostedService<Alaga.Web.Platform.UptimeRecorder>();
// Only the claims factory uses it, during a request, to read the organisation chosen on this device.
builder.Services.AddHttpContextAccessor();
// The app's clock. Development and staging get the demo clock, which a tester can move to try
// time-based rules (Milestone 1.2, task 8); production never has it.
if (builder.Environment.IsProduction())
{
    builder.Services.AddSingleton(TimeProvider.System);
}
else
{
    builder.Services.AddSingleton(new Alaga.Web.Demo.DemoClock(TimeProvider.System));
    builder.Services.AddSingleton<TimeProvider>(services => services.GetRequiredService<Alaga.Web.Demo.DemoClock>());
    builder.Services.AddScoped<Alaga.Web.Demo.DemoClockService>();
    builder.Services.AddHostedService<Alaga.Web.Demo.DemoClockLoader>();
}
builder.Services.AddAlagaIdentitySchema();

// Sign-in: ASP.NET Core Identity with a cookie.
builder.Services.AddCascadingAuthenticationState();
builder.Services.AddScoped<AuthenticationStateProvider, IdentityRevalidatingAuthenticationStateProvider>();
// The default scheme picks, for each request, the account sign-in or a classroom tablet's
// session (see TabletAuthentication).
var authentication = builder.Services.AddAuthentication(options =>
    {
        options.DefaultScheme = Alaga.Web.Tablets.TabletAuthentication.SelectorScheme;
        options.DefaultSignInScheme = IdentityConstants.ExternalScheme;
    });
authentication.AddIdentityCookies();
authentication.AddTabletAuthentication();
// The Android app's tablet: a director's one-time sign-in and the unlocked session (Milestone 1.7).
authentication.AddAppAuthentication();
builder.Services.ConfigureApplicationCookie(options =>
{
    options.LoginPath = SignInEndpoints.SignInPath;
    options.LogoutPath = SignInEndpoints.SignOutPath;
    options.AccessDeniedPath = SignInEndpoints.NotAllowedPath;
    // Milestone 4.5, task 1: after Identity's own check, a support session that has ended leaves the sign-in.
    options.Events.OnValidatePrincipal = SupportSessionCheck.After(options.Events.OnValidatePrincipal);
});
builder.Services.AddAuthorizationBuilder().AddAppAreaPolicies().AddTabletPolicy().AddAppPolicies().AddSupportPolicy();
builder.Services.AddIdentityCore<AlagaUser>(options => SignInRules.Apply(options.Lockout))
    .AddEntityFrameworkStores<AlagaDbContext>()
    .AddSignInManager()
    .AddClaimsPrincipalFactory<AlagaClaimsPrincipalFactory>()
    .AddErrorDescriber<LocalizedIdentityErrors>()
    .AddDefaultTokenProviders()
    .AddTokenProvider<InvitationTokenProvider>(InvitationTokenProvider.ProviderName);
builder.Services.AddScoped<InvitationService>();
builder.Services.AddScoped<Alaga.Web.Setup.SetupService>();
// Alberta plan, task 2: the provinces a centre can be added in, "Provinces:Offered". Alberta and Ontario unless set.
builder.Services.AddSingleton(Alaga.Web.Setup.OfferedProvinces.From(builder.Configuration[Alaga.Web.Setup.OfferedProvinces.Setting]));
builder.Services.AddScoped<Alaga.Web.Children.ChildrenService>();
builder.Services.AddScoped<Alaga.Web.Children.Import.ChildImportService>();
builder.Services.AddScoped<Alaga.Web.Staff.StaffService>();
builder.Services.AddScoped<Alaga.Web.Family.FamilyService>();
builder.Services.AddScoped<Alaga.Web.Family.FamilyTodayWatch>();
builder.Services.AddScoped<Alaga.Web.Family.FamilyEmailSettingsService>();
builder.Services.AddScoped<Alaga.Web.Family.FamilyNotificationService>();
builder.Services.AddScoped<Alaga.Web.Messages.MessageService>();
builder.Services.AddScoped<Alaga.Web.Incidents.IncidentService>();
builder.Services.AddScoped<Alaga.Web.Medications.MedicationService>();
builder.Services.AddScoped<Alaga.Web.Announcements.AnnouncementService>();
// Milestone 2.5: the public inquiry form, and its per-sender limit kept in this server's memory.
builder.Services.AddSingleton<Alaga.Web.Enrollment.InquiryLimiter>();
builder.Services.AddScoped<Alaga.Web.Enrollment.InquiryService>();
// Milestone 4.1, task 1: public sign-up, open in development and wherever SignUp:Open is true.
builder.Services.Configure<Alaga.Web.SignUp.SignUpOptions>(options =>
    options.Open = builder.Configuration.GetValue($"{Alaga.Web.SignUp.SignUpOptions.Section}:Open", builder.Environment.IsDevelopment()));
builder.Services.AddSingleton<Alaga.Web.SignUp.SignUpLimiter>();
builder.Services.AddScoped<Alaga.Web.SignUp.SignUpService>();
builder.Services.AddScoped<Alaga.Web.Setup.GetStartedService>();
builder.Services.AddScoped<Alaga.Web.Dashboard.OrganisationDashboardService>();
builder.Services.AddScoped<Alaga.Web.Enrollment.WaitlistService>();
builder.Services.AddScoped<Alaga.Web.Enrollment.EnrollmentFormService>();
builder.Services.AddScoped<Alaga.Web.Enrollment.OfferService>();
builder.Services.AddScoped<Alaga.Web.Attendance.AttendanceService>();
builder.Services.AddScoped<Alaga.Web.Attendance.CentreTodayService>();
builder.Services.AddScoped<Alaga.Web.Reports.ReportService>();
builder.Services.AddScoped<Alaga.Web.Photos.ClassroomPhotoService>();
builder.Services.AddScoped<Alaga.Web.Menus.MenuService>();
builder.Services.AddScoped<Alaga.Web.Menus.MenuMonths>();
builder.Services.AddScoped<Alaga.Web.Menus.AllergyListService>();
builder.Services.AddScoped<Alaga.Web.Documents.DocumentService>();
builder.Services.AddScoped<Alaga.Web.Concerns.ParentConcernService>();
builder.Services.AddScoped<Alaga.Web.Observations.ObservationService>();
builder.Services.AddScoped<Alaga.Web.Planner.PlannerService>();
builder.Services.AddScoped<Alaga.Web.Staff.StaffCredentialService>();
builder.Services.AddScoped<Alaga.Web.Staff.TrainingService>();
builder.Services.AddScoped<Alaga.Web.Children.ChildScheduleService>();
builder.Services.AddScoped<Alaga.Web.Children.LeavingPermissionService>();
builder.Services.AddScoped<Alaga.Web.Attendance.AttendanceNoticeService>();
builder.Services.AddScoped<Alaga.Web.Outings.OutingService>();
builder.Services.AddScoped<Alaga.Web.IndividualPlans.IndividualPlanService>();
builder.Services.AddScoped<Alaga.Web.CentreCalendars.CalendarService>();
builder.Services.AddScoped<Alaga.Web.Attendance.DoorService>();
builder.Services.AddScoped<Alaga.Web.Children.ChildMoveService>();
builder.Services.AddScoped<Alaga.Web.Schedule.ScheduleService>();
builder.Services.AddScoped<Alaga.Web.Schedule.TimeClockService>();
builder.Services.AddScoped<Alaga.Web.Schedule.TimeOffService>();
builder.Services.AddScoped<Alaga.Web.Schedule.TimesheetService>();
builder.Services.AddScoped<Alaga.Web.Safety.SeriousOccurrenceService>();
builder.Services.AddScoped<Alaga.Web.Safety.RollCallService>();
builder.Services.AddScoped<Alaga.Web.Safety.DrillService>();
builder.Services.AddScoped<Alaga.Web.Safety.HazardService>();
builder.Services.AddScoped<Alaga.Web.Safety.EmergencyRecordService>();
builder.Services.AddScoped<Alaga.Web.Safety.ReportableIncidentService>();
builder.Services.AddScoped<Alaga.Web.Claims.ClaimService>();
builder.Services.AddScoped<Alaga.Web.Billing.FeeService>();
builder.Services.AddScoped<Alaga.Web.Billing.ChildBillingService>();
builder.Services.AddScoped<Alaga.Web.Billing.ChargeService>();
builder.Services.AddScoped<Alaga.Web.Billing.InvoiceService>();
builder.Services.AddScoped<Alaga.Web.Billing.PaymentService>();
builder.Services.AddScoped<Alaga.Web.Billing.FamilyInvoiceService>();
builder.Services.AddScoped<Alaga.Web.Inspection.InspectionService>();
builder.Services.AddScoped<Alaga.Web.Inspection.RoomPackService>();
builder.Services.AddScoped<Alaga.Web.Safety.OccurrenceAnalysisService>();
// Daily reports go to families at each centre's send time (Milestone 1.3, task 4).
builder.Services.AddScoped<Alaga.Web.Reports.ReportSendService>();
builder.Services.AddSingleton<Alaga.Web.Reports.ReportSendSchedule>();
builder.Services.AddHostedService<Alaga.Web.Reports.ScheduledReportSender>();
builder.Services.AddSingleton<Alaga.Web.Reports.SupplyAlertWake>();
builder.Services.AddHostedService<Alaga.Web.Reports.SupplyAlertSender>();
builder.Services.AddSingleton<Alaga.Web.Announcements.AnnouncementWake>();
builder.Services.AddHostedService<Alaga.Web.Announcements.AnnouncementSender>();
builder.Services.AddSingleton<Alaga.Web.Enrollment.EnrollmentStartWake>();
builder.Services.AddHostedService<Alaga.Web.Enrollment.EnrollmentStarter>();
// Milestone 4.3, task 3: children's moves to another centre, made on their day.
builder.Services.AddSingleton<Alaga.Web.Children.ChildMoveWake>();
builder.Services.AddHostedService<Alaga.Web.Children.ChildMover>();
// Guardians hear about new photos of their child at most once an hour (Milestone 1.5, task 3).
builder.Services.AddSingleton<Alaga.Web.Photos.PhotoEmailWake>();
builder.Services.AddHostedService<Alaga.Web.Photos.PhotoEmailSender>();
builder.Services.AddScoped<Alaga.Web.Tablets.TabletService>();
builder.Services.AddScoped<Alaga.Shared.Classroom.IClassroomStore, Alaga.Web.Classroom.ServerClassroomStore>();
builder.Services.AddSingleton<Alaga.Web.Classroom.ClassroomChanges>();
// Staff PINs are hashed like passwords: salted and slow (Milestone 1.2, task 4).
builder.Services.AddSingleton<IPasswordHasher<StaffMember>, PasswordHasher<StaffMember>>();
builder.Services.AddSingleton<PhotoLinks>();
builder.Services.AddSingleton<IPhotoStore>(services =>
{
    var root = builder.Configuration[$"{PhotoStoreOptions.Section}:Root"];
    if (string.IsNullOrWhiteSpace(root))
    {
        root = builder.Environment.IsDevelopment()
            ? Path.Combine(builder.Environment.ContentRootPath, "App_Data", "photos")
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Alaga", "photos");
    }
    return new FileSystemPhotoStore(root);
});
builder.Services.AddScoped<Alaga.Web.Auditing.AuditLogReader>();

// Reset links stop working after a few hours (see PasswordResetLinks).
builder.Services.Configure<DataProtectionTokenProviderOptions>(options => options.TokenLifespan = PasswordResetLinks.Lifespan);

// Email: through the SMTP server in "Email:Smtp" when one is set; otherwise the in-memory outbox
// in development, and refused elsewhere (EmailSetup).
builder.Services.AddAlagaEmail(builder.Configuration, builder.Environment);

// Push notifications to the app tablets: through Firebase when "Push:Firebase:CredentialsFile" is
// set; otherwise kept at /dev/pushes.json in development and skipped elsewhere (PushSetup). Those to
// families' phones and browsers need no setup.
builder.Services.AddAlagaPush(builder.Configuration, builder.Environment);

var app = builder.Build();

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}
app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.UseAppStatusCodes();
app.UseHttpsRedirection();

// The website's addresses (/, /day, ...) become its pages in wwwroot/site before routing picks an endpoint.
app.UsePublicSite();
app.UseRouting();

app.UseAuthentication();
// Milestone 4.4: each person's language, after sign-in so it can be read from their account.
app.UseRequestLocalization(Alaga.Web.Localization.Languages.Options());
app.UseCurrentUser();
app.UseAuthorization();
app.UseAntiforgery();

app.MapStaticAssets();

app.MapDefaultEndpoints();
app.MapSignOutEndpoint();
app.MapLanguageEndpoint();
Alaga.Web.Family.FamilyAppEndpoints.MapFamilyAppStart(app);
Alaga.Web.Family.FamilyTodayEndpoints.MapFamilyToday(app);
Alaga.Web.Incidents.IncidentEndpoints.MapIncidentPdfs(app);
Alaga.Web.Enrollment.EnrollmentEndpoints.MapEnrollmentPdfs(app);
Alaga.Web.Documents.DocumentEndpoints.MapDocumentPdfs(app);
app.MapTabletLockEndpoint();
app.MapTabletDoor();
app.MapAppEndpoints();
app.MapAppClassroomEndpoints();
app.MapPasskeyEndpoints();
app.MapOrganisationSwitchEndpoint();
app.MapSupportEndpoints();
app.MapChildImportTemplate();
app.MapMenuTemplate();
app.MapAllergyList();
app.MapMenuToPutUp();
Alaga.Web.Schedule.TimesheetEndpoints.MapTimesheetCsv(app);
Alaga.Web.Safety.SafetyEndpoints.MapSafetyFiles(app);
Alaga.Web.Billing.BillingEndpoints.MapBillingFiles(app);
Alaga.Web.Inspection.InspectionEndpoints.MapInspectionFiles(app);
Alaga.Web.Staff.TrainingEndpoints.MapTrainingFiles(app);
Alaga.Web.Outings.OutingEndpoints.MapOutingFiles(app);
Alaga.Web.IndividualPlans.IndividualPlanEndpoints.MapIndividualPlanFiles(app);
app.MapPhotoEndpoint();
if (app.Environment.IsDevelopment() && app.Services.GetService<DevelopmentOutbox>() is not null)
{
    app.MapDevelopmentOutbox();
}
if (app.Environment.IsDevelopment() && app.Services.GetService<DevelopmentPushOutbox>() is not null)
{
    app.MapDevelopmentPushes();
}

if (app.Environment.IsDevelopment())
{
    DevelopmentPushService.Map(app);
}

app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode()
    .AddAdditionalAssemblies(
        typeof(Alaga.Shared._Imports).Assembly);

app.Run();
