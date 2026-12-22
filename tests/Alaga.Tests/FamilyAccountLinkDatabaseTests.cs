using Alaga.Data;
using Alaga.Data.Auditing;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Web.Family;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Tests;

/// <summary>
/// QA BUG-003: a guardian the director added by hand is linked to the parent's sign-in with the
/// same email, so the parent sees the child on My children. Only a confirmed account with a Parent
/// role in the same organisation is linked, never across organisations. QA BUG-004: every guardian
/// with the email is linked, so a parent added by hand to two siblings sees both.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class FamilyAccountLinkDatabaseTests(AspireAppFixture fixture)
{
    [Fact]
    public async Task AGuardianWithTheParentsEmail_IsLinked_WhateverTheLetterCase_AndAudited()
    {
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, "LinkCase");
        var parentEmail = await TestAccounts.CreateAccountAsync(fixture, "link-parent", Role.Parent, organisation.Id, organisation.CentreId);
        var child = await AddChildAsync(organisation, "Lina");
        var contact = await AddGuardianAsync(organisation, child, "Rosa Link", parentEmail.ToUpperInvariant(), isGuardian: true);

        Assert.Equal(1, await LinkAsync(organisation.Id, [parentEmail]));

        Assert.Equal(await UserIdAsync(parentEmail), await ContactUserIdAsync(contact));
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        Assert.True(await db.AuditLog.AnyAsync(e => e.EntityType == nameof(Contact) && e.EntityId == contact.ToString()
            && e.Action == AuditAction.Modified && e.ActorName == "Test director"));

        // Running again changes nothing.
        Assert.Equal(0, await LinkAsync(organisation.Id, null));
    }

    [Fact]
    public async Task OnlyAConfirmedParentAccountOfThisOrganisation_IsLinked_ToAGuardian()
    {
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, "LinkRules");
        var elsewhere = await TestAccounts.CreateOrganisationAsync(fixture, "LinkElsewhere");
        var child = await AddChildAsync(organisation, "Rule");

        // A staff member, a parent of another organisation, an account that hasn't accepted its
        // invitation, and a parent whose contact here isn't a guardian.
        var educator = await TestAccounts.CreateAccountAsync(fixture, "link-educator", Role.Educator, organisation.Id, organisation.CentreId);
        var otherParent = await TestAccounts.CreateAccountAsync(fixture, "link-other", Role.Parent, elsewhere.Id, elsewhere.CentreId);
        var unconfirmed = await TestAccounts.CreateAccountAsync(fixture, "link-unconfirmed", Role.Parent, organisation.Id, organisation.CentreId);
        await TestAccounts.WithUserAsync(fixture, unconfirmed, async (users, user) =>
        {
            user.EmailConfirmed = false;
            return await users.UpdateAsync(user);
        });
        var grandparent = await TestAccounts.CreateAccountAsync(fixture, "link-grandparent", Role.Parent, organisation.Id, organisation.CentreId);

        var contacts = new[]
        {
            await AddGuardianAsync(organisation, child, "Staff Parent", educator, isGuardian: true),
            await AddGuardianAsync(organisation, child, "Other Parent", otherParent, isGuardian: true),
            await AddGuardianAsync(organisation, child, "Not Yet", unconfirmed, isGuardian: true),
            await AddGuardianAsync(organisation, child, "Grand Parent", grandparent, isGuardian: false),
        };

        Assert.Equal(0, await LinkAsync(organisation.Id, null));
        foreach (var contact in contacts)
        {
            Assert.Null(await ContactUserIdAsync(contact));
        }

        // The other organisation's parent is linked there, not here.
        var theirChild = await AddChildAsync(elsewhere, "There");
        var theirs = await AddGuardianAsync(elsewhere, theirChild, "Other Parent", otherParent, isGuardian: true);
        Assert.Equal(1, await LinkAsync(elsewhere.Id, [otherParent]));
        Assert.Equal(await UserIdAsync(otherParent), await ContactUserIdAsync(theirs));
        Assert.Null(await ContactUserIdAsync(contacts[1]));
    }

    [Fact]
    public async Task TwoGuardiansWithOneEmail_AreBothLinked_AndOneAddedLaterIsLinkedToo()
    {
        // QA BUG-004: a director added the same parent by hand to two siblings.
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, "LinkOne");
        var parentEmail = await TestAccounts.CreateAccountAsync(fixture, "link-one", Role.Parent, organisation.Id, organisation.CentreId);
        var first = await AddChildAsync(organisation, "First");
        var second = await AddChildAsync(organisation, "Second");
        var older = await AddGuardianAsync(organisation, first, "Rosa One", parentEmail, isGuardian: true);
        var newer = await AddGuardianAsync(organisation, second, "Rosa One", parentEmail.ToUpperInvariant(), isGuardian: true);

        Assert.Equal(2, await LinkAsync(organisation.Id, [parentEmail]));
        var userId = await UserIdAsync(parentEmail);
        Assert.Equal(userId, await ContactUserIdAsync(older));
        Assert.Equal(userId, await ContactUserIdAsync(newer));
        Assert.Equal(0, await LinkAsync(organisation.Id, [parentEmail]));

        // A third child added by hand later, while the account already has two contacts here.
        var third = await AddGuardianAsync(organisation, await AddChildAsync(organisation, "Third"), "Rosa One", parentEmail, isGuardian: true);
        Assert.Equal(1, await LinkAsync(organisation.Id, null));
        Assert.Equal(userId, await ContactUserIdAsync(third));
    }

    [Fact]
    public async Task AcceptingAnInvitation_LinksTheParentInEachOrganisationWhereTheyAreAParent()
    {
        var one = await TestAccounts.CreateOrganisationAsync(fixture, "LinkAcceptOne");
        var two = await TestAccounts.CreateOrganisationAsync(fixture, "LinkAcceptTwo");
        var parentEmail = await TestAccounts.CreateAccountAsync(fixture, "link-accept", Role.Parent, one.Id, one.CentreId);
        await TestAccounts.AddRoleAsync(fixture, parentEmail, Role.Parent, two.Id, two.CentreId);
        var inOne = await AddGuardianAsync(one, await AddChildAsync(one, "Uno"), "Rosa Accept", parentEmail, isGuardian: true);
        var inTwo = await AddGuardianAsync(two, await AddChildAsync(two, "Dos"), "Rosa Accept", parentEmail, isGuardian: true);

        var linked = await TestAccounts.WithUserAsync(fixture, parentEmail, async (_, user) =>
            await FamilyAccountLinker.LinkAcceptedAccountAsync(await fixture.DatabaseOptionsAsync(), TimeProvider.System, user, CancellationToken.None));

        Assert.Equal(2, linked);
        var userId = await UserIdAsync(parentEmail);
        Assert.Equal(userId, await ContactUserIdAsync(inOne));
        Assert.Equal(userId, await ContactUserIdAsync(inTwo));
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        Assert.True(await db.AuditLog.AnyAsync(e => e.EntityId == inTwo.ToString() && e.Action == AuditAction.Modified && e.ActorUserId == userId));
    }

    private async Task<int> LinkAsync(Guid organisationId, string[]? emails)
    {
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(organisationId), new FixedAuditActor(null, "Test director"));
        return await FamilyAccountLinker.LinkAsync(db, emails, CancellationToken.None);
    }

    private async Task<Guid> AddChildAsync(TestOrganisation organisation, string firstName)
    {
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        var child = new Child
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId,
            FirstName = firstName, LastName = "Link", DateOfBirth = DateOnly.FromDateTime(DateTime.Today.AddYears(-3)),
            CreatedAtUtc = DateTimeOffset.UtcNow,
        };
        db.Children.Add(child);
        await db.SaveChangesAsync();
        return child.Id;
    }

    private async Task<Guid> AddGuardianAsync(TestOrganisation organisation, Guid childId, string name, string email, bool isGuardian)
    {
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        var now = DateTimeOffset.UtcNow;
        var contact = new Contact { Id = Guid.NewGuid(), OrganisationId = organisation.Id, FullName = name, Email = email, CreatedAtUtc = now };
        db.Contacts.Add(contact);
        db.ChildContacts.Add(new ChildContact
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, ChildId = childId, ContactId = contact.Id,
            Relationship = isGuardian ? "Mother" : "Grandmother", IsGuardian = isGuardian, Pickup = PickupPermission.MayPickUp, CreatedAtUtc = now,
        });
        await db.SaveChangesAsync();
        // Creation times order the contacts: keep them apart.
        await Task.Delay(10);
        return contact.Id;
    }

    private async Task<Guid?> ContactUserIdAsync(Guid contactId)
    {
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        return await db.Contacts.Where(c => c.Id == contactId).Select(c => c.UserId).SingleAsync();
    }

    private Task<Guid> UserIdAsync(string email) =>
        TestAccounts.WithUserAsync(fixture, email, (_, user) => Task.FromResult(user.Id));
}
