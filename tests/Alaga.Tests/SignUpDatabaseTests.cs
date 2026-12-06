using Alaga.Data.Auditing;
using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Web.Email;
using Alaga.Web.SignUp;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Alaga.Tests;

/// <summary>
/// Milestone 4.1, task 1: public sign-up against SQL Server. A sign-up keeps only the request and
/// emails a link that repeats nothing typed; the link creates the organisation once, with a new
/// account or on the account the email already has, written in the new organisation as its owner;
/// a robot, a closed site, a second request within ten minutes and a link past its time create
/// nothing; and the new organisation and the demo's see none of each other's data.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class SignUpDatabaseTests(AspireAppFixture fixture) : IAsyncLifetime
{
    private const string BaseUri = "https://alaga.example/";

    private const string Password = "Sign-Up-Test-2026";

    private ServiceProvider identity = null!;

    public async Task InitializeAsync() => identity = await TestAccounts.ServicesAsync(fixture);

    public async Task DisposeAsync() => await identity.DisposeAsync();

    private sealed class SettableTime(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;

        public override DateTimeOffset GetUtcNow() => Now;
    }

    private UserManager<AlagaUser> Users() => identity.CreateScope().ServiceProvider.GetRequiredService<UserManager<AlagaUser>>();

    private async Task<SignUpService> ServiceAsync(
        IEmailSender? email = null, TimeProvider? time = null, bool open = true, SignUpLimiter? limiter = null) =>
        new(await fixture.DatabaseOptionsAsync(), Users(), time ?? TimeProvider.System, email ?? new DevelopmentOutbox(),
            limiter ?? new SignUpLimiter(), Options.Create(new SignUpOptions { Open = open }), NullLogger<SignUpService>.Instance);

    private static string NewEmail() => $"owner-{Guid.NewGuid():N}@signup.example";

    private static SignUpInput Input(string email, string organisation = "Maple Grove Child Care") =>
        new($"  {organisation} ", " Priya Shah ", $" {email} ");

    /// <summary>The token in the newest sign-up email to <paramref name="email"/>.</summary>
    private static string TokenFor(DevelopmentOutbox outbox, string email)
    {
        var link = outbox.Newest().First(m => m.To == email).Link!;
        return link[(BaseUri + "sign-up/").Length..];
    }

    [Fact]
    public async Task ALink_CreatesTheOrganisation_WithANewOwner_Once()
    {
        var email = NewEmail();
        var outbox = new DevelopmentOutbox();
        var service = await ServiceAsync(outbox);

        Assert.True((await service.SubmitAsync(Input(email, "Visit https://spam.example"), "203.0.113.10", BaseUri)).Sent);

        // Only the request is kept, and the email repeats nothing typed.
        var message = Assert.Single(outbox.Newest(), m => m.To == email);
        Assert.Equal("Finish creating your organisation on Alaga", message.Subject);
        Assert.DoesNotContain("spam.example", message.Body, StringComparison.Ordinal);
        Assert.DoesNotContain("Priya", message.Body, StringComparison.Ordinal);
        Assert.Contains("choose a password", message.Body, StringComparison.Ordinal);
        Assert.Null(await Users().FindByEmailAsync(email));
        var token = TokenFor(outbox, email);
        Assert.Equal(new SignUpLink(SignUpLinkState.Ready, "Visit https://spam.example", email, HasAccount: false), await service.OpenAsync(token));

        var done = await service.FinishWithPasswordAsync(token, Password);

        Assert.Empty(done.Problems);
        var organisationId = done.OrganisationId!.Value;
        var owner = await Users().FindByEmailAsync(email);
        Assert.NotNull(owner);
        Assert.True(owner.EmailConfirmed);
        Assert.Equal("Priya Shah", owner.DisplayName);
        Assert.True(await Users().CheckPasswordAsync(owner, Password));

        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(organisationId)))
        {
            Assert.Equal("Visit https://spam.example", (await db.Organisations.SingleAsync()).Name);
            var role = await db.RoleAssignments.SingleAsync();
            Assert.Equal((owner.Id, Role.Owner, (Guid?)null), (role.UserId, role.Role, role.CentreId));
            Assert.Empty(await db.Centres.ToListAsync());
            var audit = await db.AuditLog.OrderBy(e => e.EntityType).ToListAsync();
            Assert.Equal(["Organisation", "RoleAssignment"], audit.Select(e => e.EntityType));
            Assert.All(audit, e => Assert.Equal((AuditAction.Added, (Guid?)owner.Id, "Priya Shah"), (e.Action, e.ActorUserId, e.ActorName)));
        }
        await using (var system = await fixture.OpenDatabaseAsync(TenantScope.System))
        {
            var request = await system.SignUpRequests.SingleAsync(r => r.Email == email);
            Assert.Equal(organisationId, request.CreatedOrganisationId);
            Assert.NotNull(request.UsedAtUtc);
        }

        // The link works once.
        Assert.Equal(SignUpLinkState.Used, (await service.OpenAsync(token)).State);
        var again = await service.FinishWithPasswordAsync(token, Password);
        Assert.Equal([SignUpService.LinkProblem], again.Problems);
        await using (var system = await fixture.OpenDatabaseAsync(TenantScope.System))
        {
            Assert.Equal(1, await system.RoleAssignments.CountAsync(r => r.UserId == owner.Id));
        }
    }

    [Fact]
    public async Task AnEmailWithAnAccount_SignsIn_AndTheOrganisationIsAddedToIt()
    {
        var educator = await TestAccounts.CreateEducatorAsync(fixture, "signup");
        var user = (await Users().FindByEmailAsync(educator))!;
        var outbox = new DevelopmentOutbox();
        var service = await ServiceAsync(outbox);

        Assert.True((await service.SubmitAsync(Input(educator, "Second Org"), "203.0.113.11", BaseUri)).Sent);
        Assert.Contains("You already have an account", outbox.Newest().First(m => m.To == educator).Body, StringComparison.Ordinal);
        var token = TokenFor(outbox, educator);
        Assert.True((await service.OpenAsync(token)).HasAccount);

        // Choosing a password is for a new account, and another account can't use the link.
        var withPassword = await service.FinishWithPasswordAsync(token, Password);
        Assert.Contains("already has an account", Assert.Single(withPassword.Problems), StringComparison.Ordinal);
        var stranger = await TestAccounts.CreateEducatorAsync(fixture, "stranger");
        var wrong = await service.FinishForAccountAsync(token, (await Users().FindByEmailAsync(stranger))!.Id);
        Assert.Null(wrong.OrganisationId);
        Assert.Equal(SignUpLinkState.Ready, (await service.OpenAsync(token)).State);

        var done = await service.FinishForAccountAsync(token, user.Id);

        Assert.Empty(done.Problems);
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        var roles = (await db.RoleAssignments.Where(r => r.UserId == user.Id).ToListAsync()).OrderBy(r => r.Role).ToList();
        Assert.Equal(
            [(done.OrganisationId!.Value, Role.Owner), (DemoData.OrganisationId, Role.Educator)],
            roles.Select(r => (r.OrganisationId, r.Role)));
        Assert.True(await Users().CheckPasswordAsync((await Users().FindByEmailAsync(educator))!, DemoData.Password));
    }

    [Fact]
    public async Task ARobot_AClosedSite_ASecondRequest_AndProblems_SendNothing()
    {
        var outbox = new DevelopmentOutbox();
        var service = await ServiceAsync(outbox);
        var robotEmail = NewEmail();
        var closedEmail = NewEmail();
        var twiceEmail = NewEmail();

        var robot = await service.SubmitAsync(Input(robotEmail) with { Trap = "https://spam.example" }, "203.0.113.12", BaseUri);
        var closed = await (await ServiceAsync(outbox, open: false)).SubmitAsync(Input(closedEmail), "203.0.113.12", BaseUri);
        var missing = await service.SubmitAsync(new SignUpInput(" ", "", "not an email"), "203.0.113.12", BaseUri);
        var first = await service.SubmitAsync(Input(twiceEmail), "203.0.113.13", BaseUri);
        var second = await service.SubmitAsync(Input(twiceEmail, "Another name"), "203.0.113.13", BaseUri);

        Assert.True(robot.Sent); // It looks sent to the robot...
        Assert.Equal([SignUpService.Closed], closed.Problems);
        Assert.Equal(
            ["Enter your organisation's name.", "Enter your name.", "Enter your email address. We'll send the link to finish there."],
            missing.Problems);
        Assert.True(first.Sent);
        Assert.True(second.Sent); // ...and so does the second request, which sends nothing.
        Assert.Empty(outbox.Newest().Where(m => m.To == robotEmail || m.To == closedEmail));
        Assert.Single(outbox.Newest(), m => m.To == twiceEmail);
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        Assert.Equal(0, await db.SignUpRequests.CountAsync(r => r.Email == robotEmail || r.Email == closedEmail));
        Assert.Equal(1, await db.SignUpRequests.CountAsync(r => r.Email == twiceEmail));

        // A closed site's links don't work either.
        Assert.Equal(SignUpLinkState.NotFound, (await (await ServiceAsync(open: false)).OpenAsync(TokenFor(outbox, twiceEmail))).State);
    }

    [Fact]
    public async Task OneSender_IsTurnedAway_AfterFiveAnHour()
    {
        var service = await ServiceAsync(limiter: new SignUpLimiter());
        for (var i = 0; i < SignUpLimiter.PerHour; i++)
        {
            Assert.True((await service.SubmitAsync(Input(NewEmail()), "203.0.113.14", BaseUri)).Sent);
        }

        var refused = await service.SubmitAsync(Input(NewEmail()), "203.0.113.14", BaseUri);

        Assert.Equal([SignUpService.TooMany], refused.Problems);
        Assert.True((await service.SubmitAsync(Input(NewEmail()), "203.0.113.15", BaseUri)).Sent);
    }

    [Fact]
    public async Task ALinkPastItsTime_OrAWeakPassword_CreatesNothing_AndOldRequestsAreDeleted()
    {
        var start = DateTimeOffset.UtcNow;
        var time = new SettableTime(start);
        var outbox = new DevelopmentOutbox();
        var service = await ServiceAsync(outbox, time);
        var lateEmail = NewEmail();
        var weakEmail = NewEmail();
        await service.SubmitAsync(Input(lateEmail), "203.0.113.16", BaseUri);
        await service.SubmitAsync(Input(weakEmail), "203.0.113.16", BaseUri);

        var weak = await service.FinishWithPasswordAsync(TokenFor(outbox, weakEmail), "short");
        Assert.NotEmpty(weak.Problems);
        Assert.Null(weak.OrganisationId);
        Assert.Null(await Users().FindByEmailAsync(weakEmail));
        Assert.Equal(SignUpLinkState.Ready, (await service.OpenAsync(TokenFor(outbox, weakEmail))).State); // Still works.

        time.Now = start + SignUpService.LinkLifespan;
        Assert.Equal(SignUpLinkState.Expired, (await service.OpenAsync(TokenFor(outbox, lateEmail))).State);
        Assert.Equal([SignUpService.LinkProblem], (await service.FinishWithPasswordAsync(TokenFor(outbox, lateEmail), Password)).Problems);
        Assert.Null(await Users().FindByEmailAsync(lateEmail));
        Assert.Equal(SignUpLinkState.NotFound, (await service.OpenAsync("not-a-token")).State);

        // A week on, the next sign-up deletes them.
        time.Now = start + SignUpService.KeptFor + TimeSpan.FromMinutes(1);
        await service.SubmitAsync(Input(NewEmail()), "203.0.113.17", BaseUri);
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        Assert.Equal(0, await db.SignUpRequests.CountAsync(r => r.Email == lateEmail || r.Email == weakEmail));
    }

    [Fact]
    public async Task TheNewOrganisation_AndTheDemos_SeeNoneOfEachOther()
    {
        var email = NewEmail();
        var outbox = new DevelopmentOutbox();
        var service = await ServiceAsync(outbox);
        await service.SubmitAsync(Input(email, "Isolated Org"), "203.0.113.18", BaseUri);
        var organisationId = (await service.FinishWithPasswordAsync(TokenFor(outbox, email), Password)).OrganisationId!.Value;

        await using (var mine = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(organisationId)))
        {
            Assert.Equal([organisationId], await mine.Organisations.Select(o => o.Id).ToListAsync());
            Assert.Empty(await mine.Children.ToListAsync());
            Assert.Empty(await mine.Centres.ToListAsync());
            Assert.All(await mine.RoleAssignments.ToListAsync(), r => Assert.Equal(organisationId, r.OrganisationId));
        }
        await using var demo = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(DemoData.OrganisationId));
        Assert.False(await demo.Organisations.AnyAsync(o => o.Id == organisationId));
        Assert.False(await demo.RoleAssignments.AnyAsync(r => r.OrganisationId == organisationId));
        Assert.False(await demo.AuditLog.AnyAsync(e => e.OrganisationId == organisationId));
    }
}
