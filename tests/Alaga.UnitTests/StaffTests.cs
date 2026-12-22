using System.Security.Claims;
using Alaga.Data;
using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Alaga.Ratios;
using Alaga.Web.Auditing;
using Alaga.Web.Children;
using Alaga.Web.Identity;
using Alaga.Web.Staff;
using Microsoft.EntityFrameworkCore;

namespace Alaga.UnitTests;

/// <summary>Milestone 1.1, task 4: staff records and who may change them.</summary>
public class StaffTests
{
    private static readonly Guid CentreA = new("33333333-3333-4333-8333-333333333333");
    private static readonly Guid CentreB = new("44444444-4444-4444-8444-444444444444");

    private static ClaimsPrincipal WithRoles(params (Role Role, Guid? CentreId)[] roles) =>
        new(new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString()),
                .. roles.Select(r => new Claim(AlagaClaims.Role, AlagaClaims.RoleValue(r.Role, r.CentreId))),
            ],
            authenticationType: "Identity.Application"));

    [Theory]
    [InlineData(Role.Owner, null, true, true)]
    [InlineData(Role.RegionalManager, null, true, true)]
    [InlineData(Role.Director, "33333333-3333-4333-8333-333333333333", true, false)]
    [InlineData(Role.Educator, "33333333-3333-4333-8333-333333333333", false, false)]
    [InlineData(Role.BillingAdmin, null, false, false)]
    [InlineData(Role.Parent, "33333333-3333-4333-8333-333333333333", false, false)]
    public void WhoManagesStaff(Role role, string? centre, bool centreA, bool centreB)
    {
        var user = WithRoles((role, centre is null ? null : Guid.Parse(centre)));

        Assert.Equal(centreA, StaffAccess.CanManage(user, CentreA));
        Assert.Equal(centreB, StaffAccess.CanManage(user, CentreB));
        Assert.Equal(centreA, AppAreas.Staff.Allows(user));
    }

    [Fact]
    public async Task Director_CantAddStaffToAnotherCentre_AndTheDatabaseIsntTouched()
    {
        var staff = Service(WithRoles((Role.Director, CentreA)));

        var refused = await Assert.ThrowsAsync<StaffRefusedException>(() => staff.AddAsync(Input(CentreB)));

        Assert.Equal("You can't change staff records at that centre.", refused.Message);
    }

    [Fact]
    public async Task Educator_CantAddStaff()
    {
        var staff = Service(WithRoles((Role.Educator, CentreA)));

        await Assert.ThrowsAsync<StaffRefusedException>(() => staff.AddAsync(Input(CentreA)));
    }

    [Theory]
    [InlineData(Provinces.Ontario)]
    [InlineData(Provinces.Alberta)]
    public void EveryKindAndQualification_HasItsOwnWords(string province)
    {
        var kinds = Enum.GetValues<StaffKind>().Select(k => StaffService.KindText(k, province)).ToList();
        var qualifications = Enum.GetValues<StaffQualification>().Select(q => StaffService.QualificationText(q, province)).ToList();

        Assert.Equal(kinds.Count, kinds.Distinct().Count());
        Assert.Equal(qualifications.Count, qualifications.Distinct().Count());
        // None falls through to the enum's own name, which reads as code ("StudentOrVolunteer").
        Assert.All(Enum.GetValues<StaffKind>().Where(k => k is not (StaffKind.Employee or StaffKind.Supervisor)),
            k => Assert.NotEqual(k.ToString(), StaffService.KindText(k, province)));
        Assert.All(Enum.GetValues<StaffQualification>(), q => Assert.NotEqual(q.ToString(), StaffService.QualificationText(q, province)));
    }

    [Fact]
    public void EachProvince_OffersItsOwnKindsAndQualifications()
    {
        // Alberta plan, task 7. Between them the two provinces' lists hold every value, each once.
        Assert.Equal(Enum.GetValues<StaffKind>(), StaffService.KindsIn(Provinces.Ontario));
        Assert.Equal(
            ["Employee", "Program supervisor", "Student or volunteer (not an employee)", "Parent volunteer (preschool care)", "Other staff, such as a cook"],
            StaffService.KindsIn(Provinces.Alberta).Select(k => StaffService.KindText(k, Provinces.Alberta)));
        Assert.Equal(
            ["Not certified", "Level 1 early childhood educator", "Level 2 early childhood educator", "Level 3 early childhood educator"],
            StaffService.QualificationsIn(Provinces.Alberta).Select(q => StaffService.QualificationText(q, Provinces.Alberta)));
        Assert.Equal(
            Enum.GetValues<StaffQualification>().Order(),
            StaffService.QualificationsIn(Provinces.Ontario).Union(StaffService.QualificationsIn(Provinces.Alberta)).Order());
        Assert.Equal([StaffQualification.None], StaffService.QualificationsIn(Provinces.Ontario).Intersect(StaffService.QualificationsIn(Provinces.Alberta)));
    }

    [Theory]
    [InlineData(StaffQualification.None, false, null)]
    [InlineData(StaffQualification.RegisteredEarlyChildhoodEducator, true, null)]
    [InlineData(StaffQualification.OntarioCertifiedTeacher, true, null)]
    [InlineData(StaffQualification.EarlyChildhoodEducatorLevel1, false, 1)]
    [InlineData(StaffQualification.EarlyChildhoodEducatorLevel2, true, 2)]
    [InlineData(StaffQualification.EarlyChildhoodEducatorLevel3, true, 3)]
    public void QualifiedStaff_AreThoseTheRatiosCount(StaffQualification qualification, bool isQualified, int? level)
    {
        // In Alberta, "at least one in every 3 … Level 2" (s. 30(a)): Level 1 doesn't count toward it.
        Assert.Equal(isQualified, StaffQualifications.IsQualified(qualification));
        Assert.Equal(level, StaffQualifications.LevelOf(qualification));
    }

    [Fact]
    public void TheNumberKept_IsNamedAfterTheQualification()
    {
        Assert.Equal("College registration number", StaffService.ReferenceText(StaffQualification.RegisteredEarlyChildhoodEducator));
        Assert.Equal("Certificate number", StaffService.ReferenceText(StaffQualification.EarlyChildhoodEducatorLevel1));
        Assert.Equal("Reference", StaffService.ReferenceText(StaffQualification.ChildAndYouthCare));
    }

    [Fact]
    public void AParentVolunteer_CountsInAlbertasPreschoolCareAlone()
    {
        Assert.Equal("In preschool care only", StaffService.CountsText(StaffKind.DutyParent, Provinces.Alberta));
        Assert.Equal("Yes", StaffService.CountsText(StaffKind.DutyParent, Provinces.Ontario));
        Assert.Equal("Yes", StaffService.CountsText(StaffKind.Employee, Provinces.Alberta));
        Assert.Equal("No", StaffService.CountsText(StaffKind.StudentOrVolunteer, Provinces.Alberta));
    }

    [Theory]
    [InlineData(StaffKind.Employee, true)]
    [InlineData(StaffKind.Other, true)]
    [InlineData(StaffKind.Supervisor, false)]
    [InlineData(StaffKind.StudentOrVolunteer, false)]
    [InlineData(StaffKind.DutyParent, false)]
    public void OnlyAnAlbertaStaffMember_CanTakeTheSupervisorsPlace(StaffKind kind, bool can)
    {
        // S. 26(2) and (4): the licence holder or supervisor designates "a staff member".
        Assert.Equal(can, StaffService.CanStandIn(kind, Provinces.Alberta));
        Assert.False(StaffService.CanStandIn(kind, Provinces.Ontario));
    }

    [Fact]
    public void TheSummary_CountsTheQualified_OrInAlbertaEachLevel()
    {
        StaffRow Row(StaffQualification qualification) =>
            new(Guid.NewGuid(), Guid.Empty, "Someone", null, null, StaffKind.Employee, qualification, null, null, null, true);
        CentreStaff Centre(string province, params StaffQualification[] current) => new(Guid.Empty, "Centre", province, current.Select(Row).ToList(), [Row(StaffQualification.None)], []);

        Assert.Equal("2 current staff, 1 qualified.",
            StaffService.SummaryText(Centre(Provinces.Ontario, StaffQualification.None, StaffQualification.RegisteredEarlyChildhoodEducator)));
        Assert.Equal("1 current staff member, 0 qualified.", StaffService.SummaryText(Centre(Provinces.Ontario, StaffQualification.None)));
        Assert.Equal("4 current staff: 1 at Level 3, 0 at Level 2, 2 at Level 1.",
            StaffService.SummaryText(Centre(Provinces.Alberta, StaffQualification.None, StaffQualification.EarlyChildhoodEducatorLevel1,
                StaffQualification.EarlyChildhoodEducatorLevel1, StaffQualification.EarlyChildhoodEducatorLevel3)));
        Assert.Equal("1 current staff member: 0 at Level 3, 1 at Level 2, 0 at Level 1.",
            StaffService.SummaryText(Centre(Provinces.Alberta, StaffQualification.EarlyChildhoodEducatorLevel2)));
    }

    [Theory]
    [InlineData(StaffKind.Employee, true)]
    [InlineData(StaffKind.Supervisor, true)]
    [InlineData(StaffKind.StudentEmployee, true)]
    [InlineData(StaffKind.DutyParent, true)]
    [InlineData(StaffKind.StudentOrVolunteer, false)]
    [InlineData(StaffKind.ResourceConsultant, false)]
    [InlineData(StaffKind.Other, false)]
    public void WhoCountsTowardRatios_FollowsTheRatioSpecification(StaffKind kind, bool counts)
    {
        // Ratio specification R3: employees, students who are employees and duty parents count;
        // volunteers, students who aren't employees (s. 11) and resource consultants (s. 10) don't.
        Assert.Equal(counts, StaffService.CountsTowardRatios(kind));
    }

    [Fact]
    public void IsCurrent_UntilTheEndOfTheirLastDay()
    {
        var member = new StaffMember { FullName = "Liam", EndDate = new DateOnly(2026, 12, 4) };

        Assert.True(member.IsCurrent(new DateOnly(2026, 12, 4)));
        Assert.False(member.IsCurrent(new DateOnly(2026, 12, 5)));
        Assert.True(new StaffMember { FullName = "Grace" }.IsCurrent(new DateOnly(2030, 1, 1)));
    }

    [Fact]
    public void AddedStaffMember_IsDescribedInWords()
    {
        var changes = """{"FullName":{"new":"Grace Mensah"},"Kind":{"new":"Supervisor"},"Qualification":{"new":"RegisteredEarlyChildhoodEducator"},"QualificationReference":{"new":"12345"}}""";

        var (summary, details) = AuditWords.Describe("StaffMember", AuditAction.Added, changes, currentName: null);

        Assert.Equal("Added staff member Grace Mensah", summary);
        Assert.Equal(["Kind: Supervisor", "Qualification: Registered early childhood educator (RECE)", "Registration number or reference: 12345"], details);
    }

    [Fact]
    public void DemoStaff_HaveDistinctIds_AndThreeAreQualified()
    {
        Assert.Equal(DemoData.Staff.Count, DemoData.Staff.Select(s => s.Id).Distinct().Count());
        Assert.Equal(3, DemoData.Staff.Count(s => s.Qualification != StaffQualification.None));
    }

    private static StaffInput Input(Guid centreId) =>
        new(centreId, "Liam Fraser", null, null, StaffKind.Employee, StaffQualification.RegisteredEarlyChildhoodEducator, null, null, null);

    private static StaffService Service(ClaimsPrincipal user)
    {
        var currentUser = new CurrentUser { User = user };
        var noDatabase = new NoDatabase();
        return new(noDatabase, currentUser, new ChildrenService(noDatabase, currentUser, TimeProvider.System, TestPhotos.Links(), new TestPhotos.MemoryStore()), TimeProvider.System);
    }

    private sealed class NoDatabase : IDbContextFactory<AlagaDbContext>
    {
        public AlagaDbContext CreateDbContext() =>
            throw new InvalidOperationException("The service opened the database before refusing.");
    }
}
