using System.Security.Claims;
using Alaga.Data.Entities;
using Alaga.Web.Support;
using Alaga.Web.Tablets;
using Microsoft.AspNetCore.Authorization;

namespace Alaga.Web.Identity;

/// <summary>
/// One part of the app, the roles that may open it, and its place in the menu. The menu and the
/// page checks both come from this list, so a page that isn't in someone's menu also refuses them.
/// </summary>
/// <param name="Policy">The authorization policy name pages use in <c>[Authorize(Policy = …)]</c>.</param>
/// <param name="ParentLabel">The menu label for a parent, when it differs (for example "My children").</param>
/// <param name="ParentPath">Where the menu takes a parent, when it differs (their own server-rendered pages).</param>
public sealed record AppArea(
    string Policy,
    string Label,
    string Path,
    IReadOnlySet<Role> Roles,
    string? ParentLabel = null,
    string? ParentPath = null)
{
    public bool Allows(ClaimsPrincipal user) => AlagaClaims.RolesOf(user).Any(r => Roles.Contains(r.Role));

    /// <summary>The label this person sees: <see cref="ParentLabel"/> when parenting is their only role here.</summary>
    public string LabelFor(ClaimsPrincipal user) => ParentLabel is not null && OnlyParent(user) ? ParentLabel : Label;

    /// <summary>The path this person's menu links to: <see cref="ParentPath"/> when parenting is their only role here.</summary>
    public string PathFor(ClaimsPrincipal user) => ParentPath is not null && OnlyParent(user) ? ParentPath : Path;

    private bool OnlyParent(ClaimsPrincipal user) =>
        AlagaClaims.RolesOf(user).Select(r => r.Role).Where(Roles.Contains).ToHashSet().SetEquals([Role.Parent]);
}

/// <summary>
/// The app's areas, in menu order. Who may open each follows the roles table in the product plan:
/// billing admins never see child records; educators and parents never see billing or the audit log.
/// </summary>
public static class AppAreas
{
    public const string HomePolicy = "Area.Home";

    /// <summary>
    /// Anyone signed in, an unlocked classroom tablet included: for the few endpoints both use,
    /// such as photo links, which check the viewer themselves.
    /// </summary>
    public const string SignedInOrTabletPolicy = "SignedInOrTablet";

    public const string OverviewPolicy = "Area.Overview";

    public const string AttendancePolicy = "Area.Attendance";

    public const string RoomsPolicy = "Area.Rooms";

    public const string ChildrenPolicy = "Area.Children";

    public const string ObservationsPolicy = "Area.Observations";

    public const string PlannerPolicy = "Area.Planner";

    public const string OutingsPolicy = "Area.Outings";

    public const string CalendarPolicy = "Area.Calendar";

    public const string StaffPolicy = "Area.Staff";

    public const string SchedulePolicy = "Area.Schedule";

    public const string SafetyPolicy = "Area.Safety";

    public const string InspectionPolicy = "Area.Inspection";

    public const string TabletsPolicy = "Area.Tablets";

    public const string MenusPolicy = "Area.Menus";

    public const string ReportsPolicy = "Area.Reports";

    public const string AnnouncementsPolicy = "Area.Announcements";

    public const string ConcernsPolicy = "Area.Concerns";

    public const string EnrollmentPolicy = "Area.Enrollment";

    public const string DocumentsPolicy = "Area.Documents";

    public const string BillingPolicy = "Area.Billing";

    /// <summary>
    /// The monthly claim, a page of Billing: it names children, so only the roles that may see both open
    /// it (Alberta plan, task 11).
    /// </summary>
    public const string ClaimPolicy = "Area.Claim";

    public const string PeoplePolicy = "Area.People";

    public const string OrganisationPolicy = "Area.Organisation";

    public const string AuditLogPolicy = "Area.AuditLog";

    public static readonly AppArea Home = new(
        HomePolicy, "Today", "/app",
        new HashSet<Role>(Enum.GetValues<Role>()));

    /// <summary>The organisation dashboard: each centre side by side (Milestone 4.3, task 2).</summary>
    public static readonly AppArea Overview = new(
        OverviewPolicy, "Centres", "/app/overview",
        new HashSet<Role> { Role.Owner, Role.RegionalManager });

    /// <summary>Every room's ratio now and who is here, from the office: owners, regional managers and directors.</summary>
    public static readonly AppArea Attendance = new(
        AttendancePolicy, "Attendance", Alaga.Web.Attendance.CentreTodayService.Path,
        new HashSet<Role> { Role.Owner, Role.RegionalManager, Role.Director });

    public static readonly AppArea Rooms = new(
        RoomsPolicy, "Rooms", "/app/rooms",
        new HashSet<Role> { Role.Owner, Role.RegionalManager, Role.Director, Role.Educator });

    public static readonly AppArea Children = new(
        ChildrenPolicy, "Children", "/app/children",
        new HashSet<Role> { Role.Owner, Role.RegionalManager, Role.Director, Role.Educator, Role.Parent },
        ParentLabel: "My children",
        ParentPath: FamilyPath);

    /// <summary>A room's evidence report of observations by foundation: the centre's staff (Milestone 3.1, task 4).</summary>
    public static readonly AppArea Observations = new(
        ObservationsPolicy, "Observations", "/app/observations",
        new HashSet<Role> { Role.Owner, Role.RegionalManager, Role.Director, Role.Educator });

    /// <summary>The weekly planner of a room's activities: the centre's staff (Milestone 3.2, task 1).</summary>
    public static readonly AppArea Planner = new(
        PlannerPolicy, "Planner", "/app/planner",
        new HashSet<Role> { Role.Owner, Role.RegionalManager, Role.Director, Role.Educator });

    /// <summary>Outings and the parents' consent to them: owners, regional managers and directors (gaps in the plan, task 5).</summary>
    public static readonly AppArea Outings = new(
        OutingsPolicy, "Outings", Alaga.Web.Outings.OutingService.Path,
        new HashSet<Role> { Role.Owner, Role.RegionalManager, Role.Director });

    /// <summary>A centre's closed days and events: owners, regional managers and directors (gaps in the plan, task 7).</summary>
    public static readonly AppArea Calendar = new(
        CalendarPolicy, "Calendar", Alaga.Web.CentreCalendars.CalendarService.Path,
        new HashSet<Role> { Role.Owner, Role.RegionalManager, Role.Director });

    /// <summary>A parent's own pages (Milestone 1.1, task 6), server-rendered for their phone.</summary>
    public const string FamilyPath = "/app/family";

    /// <summary>Staff records: owners, regional managers and directors (Milestone 1.1, task 4).</summary>
    public static readonly AppArea Staff = new(
        StaffPolicy, "Staff", "/app/staff",
        new HashSet<Role> { Role.Owner, Role.RegionalManager, Role.Director });

    /// <summary>The staff schedule: owners, regional managers and directors (Milestone 3.4, task 2).</summary>
    public static readonly AppArea Schedule = new(
        SchedulePolicy, "Schedule", "/app/schedule",
        new HashSet<Role> { Role.Owner, Role.RegionalManager, Role.Director });

    /// <summary>Serious occurrences and emergencies: owners, regional managers and directors, the licensee and supervisor whose duties they are (Milestone 3.5, task 1).</summary>
    public static readonly AppArea Safety = new(
        SafetyPolicy, "Safety", "/app/safety",
        new HashSet<Role> { Role.Owner, Role.RegionalManager, Role.Director });

    /// <summary>The inspection dashboard of gaps in a centre's records: owners, regional managers and directors (Milestone 3.6, task 1).</summary>
    public static readonly AppArea Inspection = new(
        InspectionPolicy, "Inspection", "/app/inspection",
        new HashSet<Role> { Role.Owner, Role.RegionalManager, Role.Director });

    /// <summary>Classroom tablets and staff PINs: owners, regional managers and directors (Milestone 1.2, task 4).</summary>
    public static readonly AppArea Tablets = new(
        TabletsPolicy, "Tablets", "/app/tablets",
        new HashSet<Role> { Role.Owner, Role.RegionalManager, Role.Director });

    /// <summary>Centres' menus, which pre-fill meals on the tablet: owners, regional managers and directors (Milestone 1.3, task 3).</summary>
    public static readonly AppArea Menus = new(
        MenusPolicy, "Menus", "/app/menus",
        new HashSet<Role> { Role.Owner, Role.RegionalManager, Role.Director });

    /// <summary>Sending daily reports to families, and their send time: owners, regional managers and directors (Milestone 1.3, task 4).</summary>
    public static readonly AppArea Reports = new(
        ReportsPolicy, "Daily reports", "/app/reports",
        new HashSet<Role> { Role.Owner, Role.RegionalManager, Role.Director });

    /// <summary>Announcements to a centre's families, now or at a set time: owners, regional managers and directors (Milestone 1.5, task 2).</summary>
    public static readonly AppArea Announcements = new(
        AnnouncementsPolicy, "Announcements", "/app/announcements",
        new HashSet<Role> { Role.Owner, Role.RegionalManager, Role.Director });

    /// <summary>What parents raised, and what the centre answered: owners, regional managers and directors (gaps in the plan, task 11).</summary>
    public static readonly AppArea Concerns = new(
        ConcernsPolicy, "Concerns", Alaga.Web.Concerns.ParentConcernService.Path,
        new HashSet<Role> { Role.Owner, Role.RegionalManager, Role.Director });

    /// <summary>Inquiries from the public form, and later the waitlist and offers: owners, regional managers and directors (Milestone 2.5).</summary>
    public static readonly AppArea Enrollment = new(
        EnrollmentPolicy, "Enrollment", "/app/enrollment",
        new HashSet<Role> { Role.Owner, Role.RegionalManager, Role.Director });

    /// <summary>The parent handbook and program statement families sign: owners, regional managers and directors (Milestone 2.6, task 2).</summary>
    public static readonly AppArea Documents = new(
        DocumentsPolicy, "Documents", "/app/documents",
        new HashSet<Role> { Role.Owner, Role.RegionalManager, Role.Director });

    public static readonly AppArea Billing = new(
        BillingPolicy, "Billing", "/app/billing",
        new HashSet<Role> { Role.Owner, Role.Director, Role.BillingAdmin });

    public static readonly AppArea People = new(
        PeoplePolicy, "People", "/app/people",
        new HashSet<Role> { Role.Owner, Role.RegionalManager, Role.Director });

    public static readonly AppArea Organisation = new(
        OrganisationPolicy, "Organisation", "/app/organisation",
        new HashSet<Role> { Role.Owner });

    public static readonly AppArea AuditLog = new(
        AuditLogPolicy, "Audit log", "/app/audit",
        new HashSet<Role> { Role.Owner, Role.RegionalManager, Role.Director });

    public static IReadOnlyList<AppArea> All { get; } = [Home, Overview, Attendance, Rooms, Children, Observations, Planner, Calendar, Outings, Staff, Schedule, Safety, Inspection, Tablets, Menus, Reports, Announcements, Concerns, Enrollment, Documents, Billing, People, Organisation, AuditLog];

    /// <summary>
    /// The menu for one person: the home page, then the areas their roles in the current
    /// organisation allow. Someone with no role anywhere sees the home page only. A parent has no
    /// menu, because their children's pages are the one place they go.
    /// </summary>
    public static IReadOnlyList<AppArea> MenuFor(ClaimsPrincipal user) =>
        IsFamily(user) ? [] : [Home, .. All.Where(a => a != Home && a.Allows(user))];

    /// <summary>
    /// Whether they are a parent and nothing else here: their pages are made for a phone and open on
    /// their children. Alaga's own support staff keep the menu, which leads to their console.
    /// </summary>
    public static bool IsFamily(ClaimsPrincipal user) =>
        !SupportClaims.IsStaff(user) && AlagaClaims.RolesOf(user) is { Count: > 0 } roles && roles.All(r => r.Role == Role.Parent);

    /// <summary>Where someone lands after signing in, and the way home from any page: a parent's own children, or Today.</summary>
    public static string HomeFor(ClaimsPrincipal user) => IsFamily(user) ? FamilyPath : Home.Path;

    /// <summary>
    /// Adds one authorization policy per area, and makes the default policy (plain
    /// <c>[Authorize]</c>) refuse a classroom tablet's session: a tablet unlocked with a PIN reaches
    /// only the tablet screens, never the office ones (milestone 1.2, task 4).
    /// </summary>
    public static AuthorizationBuilder AddAppAreaPolicies(this AuthorizationBuilder builder)
    {
        builder.AddPolicy(SignedInOrTabletPolicy, policy => policy.RequireAuthenticatedUser());
        builder.SetDefaultPolicy(new AuthorizationPolicyBuilder()
            .RequireAuthenticatedUser()
            .RequireAssertion(context => !TabletClaims.IsTablet(context.User))
            .Build());
        builder.AddPolicy(ClaimPolicy, policy => policy
            .RequireAuthenticatedUser()
            .RequireAssertion(context => !TabletClaims.IsTablet(context.User)
                && AlagaClaims.RolesOf(context.User).Any(r => Claims.ClaimAccess.Roles.Contains(r.Role))));
        foreach (var area in All)
        {
            builder.AddPolicy(area.Policy, policy => policy
                .RequireAuthenticatedUser()
                .RequireAssertion(context => !TabletClaims.IsTablet(context.User) && area.Allows(context.User)));
        }
        return builder;
    }
}
