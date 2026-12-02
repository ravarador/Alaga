using Alaga.Data.Entities;

namespace Alaga.Data.Demo;

/// <summary>
/// The demo organisation, centre and test logins that a development database starts with,
/// one login for each role in the Milestone 0.2 checklist. Never seeded in Production.
/// </summary>
public static class DemoData
{
    /// <summary>
    /// The password of every test login. These accounts exist only in development and staging
    /// databases, so the password is public on purpose.
    /// </summary>
    public const string Password = "Alaga-Demo-2026";

    public static readonly Guid OrganisationId = new("0a1a6a00-0000-4000-8000-000000000001");
    public const string OrganisationName = "Sunrise Childcare (demo)";

    public static readonly Guid CentreId = new("0a1a6a00-0000-4000-8000-000000000101");
    public const string CentreName = "Sunrise Main Street";

    /// <summary>One test login: who it is, and the role it holds.</summary>
    /// <param name="WholeOrganisation">True when the role covers the whole organisation; otherwise it covers the demo centre.</param>
    public sealed record Login(string Email, string DisplayName, Role Role, bool WholeOrganisation);

    public static readonly IReadOnlyList<Login> Logins =
    [
        new("owner@demo.alaga.test", "Demo Owner", Role.Owner, WholeOrganisation: true),
        new("director@demo.alaga.test", "Demo Director", Role.Director, WholeOrganisation: false),
        new("educator@demo.alaga.test", "Demo Educator", Role.Educator, WholeOrganisation: false),
        new("billing@demo.alaga.test", "Demo Billing Admin", Role.BillingAdmin, WholeOrganisation: true),
        new("parent@demo.alaga.test", "Demo Parent", Role.Parent, WholeOrganisation: false),
    ];

    /// <summary>
    /// A second, separate organisation, so a tester can check that one organisation never sees
    /// another's data (Milestone 0.3 checklist). It has one centre and one owner login.
    /// </summary>
    public static readonly Guid SecondOrganisationId = new("0a1a6a00-0000-4000-8000-000000000002");
    public const string SecondOrganisationName = "Maple Grove Child Care (demo)";

    public static readonly Guid SecondCentreId = new("0a1a6a00-0000-4000-8000-000000000201");
    public const string SecondCentreName = "Maple Grove West";

    public static readonly IReadOnlyList<Login> SecondOrganisationLogins =
    [
        new("owner@maple.alaga.test", "Maple Owner", Role.Owner, WholeOrganisation: true),
    ];
}
