using System.Security.Claims;
using Alaga.Data;
using Alaga.Data.Demo;
using Alaga.Data.Entities;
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

    [Fact]
    public void EveryKindAndQualification_HasItsOwnWords()
    {
        var kinds = Enum.GetValues<StaffKind>().Select(StaffService.KindText).ToList();
        var qualifications = Enum.GetValues<StaffQualification>().Select(StaffService.QualificationText).ToList();

        Assert.Equal(kinds.Count, kinds.Distinct().Count());
        Assert.Equal(qualifications.Count, qualifications.Distinct().Count());
        // None falls through to the enum's own name, which reads as code ("StudentOrVolunteer").
        Assert.All(Enum.GetValues<StaffKind>().Where(k => k is not (StaffKind.Employee or StaffKind.Supervisor)),
            k => Assert.NotEqual(k.ToString(), StaffService.KindText(k)));
        Assert.All(Enum.GetValues<StaffQualification>(), q => Assert.NotEqual(q.ToString(), StaffService.QualificationText(q)));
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
