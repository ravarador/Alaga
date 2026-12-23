using System.Security.Claims;
using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Ratios;
using Alaga.Shared.Classroom;
using Alaga.Web.Attendance;
using Alaga.Web.Children;
using Alaga.Web.Family;
using Alaga.Web.Identity;
using Alaga.Web.Photos;
using Bunit;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Tests;

/// <summary>
/// Milestone 1.7, task 3: the Android app's screens (<see cref="AppShell"/>), run in bUnit with the
/// app's own device state, encrypted device copy and store, against the running site and SQL Server.
/// What only a device can show (the WebView, SecureStorage, the camera) is in "Waiting on Ravni".
/// </summary>
[Collection(AspireAppCollection.Name)]
public sealed class AppShellTests(AspireAppFixture fixture) : BunitContext
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    private readonly string folder = Path.Combine(Path.GetTempPath(), "alaga-app-shell-" + Guid.NewGuid().ToString("N"));

    /// <summary>The device's connection, which a test turns off.</summary>
    private sealed class Connection() : DelegatingHandler(new HttpClientHandler())
    {
        public bool Off { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Off ? throw new HttpRequestException("No connection") : base.SendAsync(request, cancellationToken);
    }

    /// <summary>The device's clock, which a test sets wrong.</summary>
    private sealed class DeviceTime : TimeProvider
    {
        public TimeSpan Off { get; set; }

        public override DateTimeOffset GetUtcNow() => base.GetUtcNow() + Off;
    }

    /// <summary>The device's secure storage, in memory: kept across "runs" of the app in a test.</summary>
    private sealed class Secrets : IDeviceSecrets
    {
        public Dictionary<string, string> Values { get; } = [];

        public Task<string?> GetAsync(string key) => Task.FromResult(Values.GetValueOrDefault(key));

        public Task SetAsync(string key, string value)
        {
            Values[key] = value;
            return Task.CompletedTask;
        }

        public Task RemoveAsync(string key)
        {
            Values.Remove(key);
            return Task.CompletedTask;
        }
    }

    private Uri Site => fixture.App.GetEndpoint("web", "https");

    private readonly DeviceTime time = new();
    private AppDevice? device;
    private FileClassroomDeviceCopy? copy;

    /// <summary>The services as MauiProgram registers them, over the device state of the app's current run.</summary>
    private void Register()
    {
        Services.AddTransient(_ => device!);
        Services.AddTransient<IClassroomDeviceCopy>(_ => copy!);
        Services.AddSingleton<TimeProvider>(time);
        Services.AddTransient<IClassroomStore>(_ => new ApiClassroomStore(device!.Http!, device));
    }

    /// <summary>Starts the app again: a new device state over what the device keeps.</summary>
    private async Task<IRenderedComponent<AppShell>> StartAppAsync(Secrets secrets, Connection connection)
    {
        if (device is null)
        {
            Register();
        }
        else
        {
            await DisposeComponentsAsync();
        }
        copy = new FileClassroomDeviceCopy(folder, _ => DeviceCopyKey.GetOrCreateAsync(secrets));
        device = new AppDevice(secrets, copy, time, () => connection, Site);
        return Render<AppShell>();
    }

    private static void Type(IRenderedComponent<AppShell> app, string selector, string value) => app.Find(selector).Change(value);

    private static void Choose(IRenderedComponent<AppShell> app, string label) =>
        app.FindAll("label.choice").Single(l => l.TextContent.Trim() == label).QuerySelector("input")!.Change(true);

    private static void Press(IRenderedComponent<AppShell> app, string text) =>
        app.FindAll("button").Single(b => b.TextContent.Trim() == text).Click();

    private string SetUp(IRenderedComponent<AppShell> app, string email = "director@demo.alaga.test", string centre = DemoData.CentreName)
    {
        var name = $"App shell {Guid.NewGuid().ToString()[..6]}";
        app.WaitForAssertion(() => Assert.Equal("Set up this tablet", app.Find("h1").TextContent), Patience);
        Assert.Equal(Site.ToString(), app.Find("#site").GetAttribute("value"));
        Type(app, "#email", email);
        Type(app, "#password", DemoData.Password);
        app.Find("form").Submit();
        app.WaitForAssertion(() => Assert.Equal("Register this tablet", app.Find("h1").TextContent), Patience);
        Choose(app, centre);
        Type(app, "#tablet-name", name);
        app.Find("form").Submit();
        app.WaitForAssertion(() => Assert.Equal(name, app.Find("[data-testid=tablet-name]").TextContent), Patience);
        return name;
    }

    private static void Unlock(IRenderedComponent<AppShell> app, string person, string pin)
    {
        app.WaitForAssertion(() => Assert.NotEmpty(app.FindAll("label.choice")), Patience);
        Choose(app, person);
        Type(app, "#pin", pin);
        app.Find("form").Submit();
    }

    [Fact]
    public async Task ADirectorSetsUpTheTablet_StaffUnlockIt_OnlineAndOffline_AndLockIt()
    {
        var secrets = new Secrets();
        var connection = new Connection();
        try
        {
            var app = await StartAppAsync(secrets, connection);

            // A wrong password says so, and nothing is kept.
            app.WaitForAssertion(() => Assert.Equal("Set up this tablet", app.Find("h1").TextContent), Patience);
            Type(app, "#email", "director@demo.alaga.test");
            Type(app, "#password", "not the password");
            app.Find("form").Submit();
            app.WaitForAssertion(() => Assert.Equal(Alaga.Web.App.AppEndpoints.WrongPassword, app.Find("[data-testid=setup-error]").TextContent), Patience);
            Assert.False(secrets.Values.ContainsKey(AppDevice.CredentialKey));

            // The director registers the tablet; the app keeps the credential, never the director's token.
            var name = SetUp(app);
            // Here only staff check children in and out, so there is no code for parents.
            Assert.Empty(app.FindAll("[data-testid=open-door]"));
            Assert.Equal(DemoData.CentreName, app.Find("[data-testid=tablet-centre]").TextContent);
            Assert.Contains("registered", app.Find("[data-testid=lock-notice]").TextContent, StringComparison.Ordinal);
            Assert.Equal("notice", app.Find("[data-testid=lock-notice]").ClassName);
            Assert.Equal(Site.ToString(), secrets.Values[AppDevice.SiteKey]);
            Assert.False(string.IsNullOrEmpty(secrets.Values[AppDevice.CredentialKey]));
            Assert.All(secrets.Values.Keys, k => Assert.Contains(k, new[] { AppDevice.SiteKey, AppDevice.CredentialKey, DeviceCopyKey.SecretKey }));
            await using (var db = await fixture.OpenDatabaseAsync(TenantScope.System))
            {
                var registered = await db.ClassroomTablets.SingleAsync(t => t.Name == name);
                Assert.Equal(DemoData.CentreId, registered.CentreId);
                Assert.Null(registered.RevokedAtUtc);
            }

            // A wrong PIN, then Liam's.
            Unlock(app, "Liam Fraser", "0000");
            app.WaitForAssertion(() => Assert.Equal("That PIN isn't right. Try again.", app.Find("[data-testid=unlock-error]").TextContent), Patience);
            Unlock(app, "Liam Fraser", "1357");
            app.WaitForAssertion(() => Assert.Equal("Liam Fraser", app.Find("[data-testid=unlocked-as]").TextContent), Patience);
            Assert.Contains(name, app.Find("[data-testid=unlocked-on]").TextContent, StringComparison.Ordinal);
            app.WaitForAssertion(() => Assert.Contains(app.FindAll("[data-testid=room-tab]"), t => t.TextContent.Contains("Busy Bees", StringComparison.Ordinal)), Patience);

            // Lock: back to the lock screen.
            Press(app, "Lock");
            app.WaitForAssertion(() => Assert.Equal("Locked.", app.Find("[data-testid=lock-notice]").TextContent), Patience);
            Assert.Equal("notice", app.Find("[data-testid=lock-notice]").ClassName);
            Assert.Empty(app.FindAll("[data-testid=room-tab]"));

            // The app closed and opened again: straight to the lock screen, no setup.
            app = await StartAppAsync(secrets, connection);
            app.WaitForAssertion(() => Assert.Equal(name, app.Find("[data-testid=tablet-name]").TextContent), Patience);

            // No connection: the lock screen checks PINs on the tablet, and the room shows from the tablet's copy.
            connection.Off = true;
            app = await StartAppAsync(secrets, connection);
            app.WaitForAssertion(() => Assert.Equal(AppTablet.OfflineNotice, app.Find("[data-testid=lock-offline]").TextContent), Patience);
            Assert.Equal(name, app.Find("[data-testid=tablet-name]").TextContent);
            Unlock(app, "Liam Fraser", "1358");
            app.WaitForAssertion(() => Assert.Equal(OfflineUnlock.WrongPin, app.Find("[data-testid=unlock-error]").TextContent), Patience);
            Unlock(app, "Liam Fraser", "1357");
            app.WaitForAssertion(() => Assert.Equal("Liam Fraser", app.Find("[data-testid=unlocked-as]").TextContent), Patience);
            app.WaitForAssertion(() => Assert.Contains("ratio based on this tablet only", app.Find("[data-testid=ratio-offline]").TextContent, StringComparison.Ordinal), Patience);

            // The kept files are encrypted.
            Assert.All(Directory.GetFiles(folder), f => Assert.DoesNotContain("Liam Fraser", File.ReadAllText(f), StringComparison.Ordinal));

            // The connection is back: the offline tries reach the server, marked offline.
            connection.Off = false;
            Press(app, "Lock");
            app.WaitForAssertion(() => Assert.Null(app.FindAll("[data-testid=lock-offline]").SingleOrDefault()), Patience);
            await using (var db = await fixture.OpenDatabaseAsync(TenantScope.System))
            {
                var tabletId = (await db.ClassroomTablets.SingleAsync(t => t.Name == name)).Id;
                var offline = await db.TabletUnlocks.Where(u => u.TabletId == tabletId && u.Offline).OrderBy(u => u.OccurredAtUtc).Select(u => u.Outcome).ToListAsync();
                Assert.Equal([Alaga.Data.Entities.TabletUnlockOutcome.WrongPin, Alaga.Data.Entities.TabletUnlockOutcome.Unlocked], offline);
            }
        }
        finally
        {
            await DisposeComponentsAsync();
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
    }

    [Fact]
    public async Task ATabletWhoseClockIsWrong_SaysSo_OnTheLockScreenAndOverTheRoom_UntilItIsSetRight()
    {
        const string wrong = "This tablet's clock is 1 h 5 min slow. Set it right in the tablet's settings: until then, the ratio and the times of check-ins can be wrong.";
        try
        {
            time.Off = -TimeSpan.FromMinutes(65);
            var app = await StartAppAsync(new Secrets(), new Connection());
            SetUp(app);
            app.WaitForAssertion(() => Assert.Equal(wrong, app.Find("[data-testid=clock-warning]").TextContent), Patience);

            Unlock(app, "Liam Fraser", "1357");
            app.WaitForAssertion(() => Assert.Equal("Liam Fraser", app.Find("[data-testid=unlocked-as]").TextContent), Patience);
            Assert.Equal(wrong, app.Find("[data-testid=clock-warning]").TextContent);

            // Somebody sets it right: gone with the website's next answer.
            time.Off = TimeSpan.Zero;
            Press(app, "Lock");
            app.WaitForAssertion(() => Assert.Equal("Locked.", app.Find("[data-testid=lock-notice]").TextContent), Patience);
            app.WaitForAssertion(() => Assert.Empty(app.FindAll("[data-testid=clock-warning]")), Patience);
        }
        finally
        {
            await DisposeComponentsAsync();
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
    }

    [Fact]
    public async Task AnAlbertaCentresEmergencyRecords_OpenInTheApp_WithNoConnection()
    {
        // Alberta plan, task 8: the app keeps them with the day, for an evacuation without power or Wi-Fi.
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, "Emergencyapp");
        await AddMayaInCalgaryAsync(organisation);
        var secrets = new Secrets();
        var connection = new Connection();
        try
        {
            var app = await StartAppAsync(secrets, connection);
            SetUp(app, organisation.OwnerEmail, organisation.CentreName);
            Unlock(app, "Grace Mensah", "2468");
            app.WaitForAssertion(() => Assert.NotEmpty(app.FindAll("[data-testid=emergency-button]")), Patience);

            // The app is closed, the connection goes, and the app is opened again.
            connection.Off = true;
            app = await StartAppAsync(secrets, connection);
            app.WaitForAssertion(() => Assert.Equal(AppTablet.OfflineNotice, app.Find("[data-testid=lock-offline]").TextContent), Patience);
            Unlock(app, "Grace Mensah", "2468");
            app.WaitForAssertion(() => Assert.NotEmpty(app.FindAll("[data-testid=emergency-button]")), Patience);
            app.Find("[data-testid=emergency-button]").Click();
            // The screen's own timer can be drawing when the button is pressed: the panel comes right after.
            app.WaitForAssertion(() => Assert.NotEmpty(app.FindAll("[data-testid=emergency-record]")), Patience);

            var record = app.Find("[data-testid=emergency-record]").TextContent;
            foreach (var expected in new[] { "Maya Santos", "Born September 14, 2024", "Ana Santos (Mother)", "403-555-0101", "Ben Tran (Neighbour)", "587-555-0102", "Allergy: Peanuts (severe)", "EpiPen in the red bag" })
            {
                Assert.Contains(expected, record, StringComparison.Ordinal);
            }
            Assert.Equal(["911", "1-800-332-1414"], app.FindAll("[data-testid=emergency-numbers] strong").Select(n => n.TextContent));

            // What the device keeps of them is encrypted.
            Assert.All(Directory.GetFiles(folder), f => Assert.DoesNotContain("403-555-0101", File.ReadAllText(f), StringComparison.Ordinal));
        }
        finally
        {
            await DisposeComponentsAsync();
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
    }

    [Fact]
    public async Task TheCodeForParents_ShowsInTheApp_OpensTheirPage_AndLocksTheTablet()
    {
        // Gaps in the plan, task 3. The demo centre in Calgary has it on; the one in Ontario leaves it to staff.
        var secrets = new Secrets();
        var connection = new Connection();
        try
        {
            var app = await StartAppAsync(secrets, connection);
            SetUp(app, "director@calgary.alaga.test", CalgaryDemoData.CentreName);
            Unlock(app, CalgaryDemoData.Hannah.FullName, CalgaryDemoData.Hannah.Pin!);
            app.WaitForAssertion(() => Assert.NotEmpty(app.FindAll("[data-testid=room-tab]")), Patience);

            // From the open room: the code, and nothing of the room any more.
            app.Find("[data-testid=open-door]").Click();
            app.WaitForAssertion(() => Assert.NotEmpty(app.FindAll("[data-testid=door-scan]")), Patience);
            Assert.Empty(app.FindAll("[data-testid=room-tab]"));
            Assert.Equal($"{Site.Authority}/door", app.Find("[data-testid=door-address]").TextContent);
            await Assert.ThrowsAsync<ClassroomLockedException>(() => device!.CredentialsAsync());

            // It is the code that opens the parents' page, for a parent of that centre alone.
            var code = app.Find("[data-testid=door-typed]").TextContent;
            Assert.Equal([CalgaryDemoData.Poppy.Id], (await OpenAsync("parent@calgary.alaga.test", code))!.Children.Select(c => c.Id));
            Assert.Null(await OpenAsync("parent@demo.alaga.test", code));

            app.Find("[data-testid=door-close]").Click();
            app.WaitForAssertion(() => Assert.NotEmpty(app.FindAll("#pin")), Patience);
            Assert.NotEmpty(app.FindAll("[data-testid=open-door]"));
        }
        finally
        {
            await DisposeComponentsAsync();
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
    }

    /// <summary>What a code opens for a parent, signed in to their own account.</summary>
    private async Task<DoorVisit?> OpenAsync(string email, string code)
    {
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        var role = await db.RoleAssignments.SingleAsync(r => db.Users.Any(u => u.Id == r.UserId && u.Email == email));
        var parent = SignedInDatabase.Person(role.OrganisationId, Role.Parent, centreId: null);
        var identity = (ClaimsIdentity)parent.Identity!;
        identity.RemoveClaim(identity.FindFirst(ClaimTypes.NameIdentifier));
        identity.AddClaim(new Claim(ClaimTypes.NameIdentifier, role.UserId.ToString()));

        var (database, person) = (new SignedInDatabase(fixture, parent), new CurrentUser { User = parent });
        var photos = new PhotoLinks(new EphemeralDataProtectionProvider(), TimeProvider.System);
        var family = new FamilyService(database, person, new ChildrenService(database, person, TimeProvider.System, photos, new FileSystemPhotoStore(folder)), photos, TimeProvider.System);
        return await new DoorService(database, family, new AttendanceService(database, person, TimeProvider.System), TimeProvider.System).OpenAsync(code, DoorCodes.OpensFor);
    }

    /// <summary>Moves the organisation's centre to Calgary, with one room, a child with everything on file, and an educator with a PIN.</summary>
    private async Task AddMayaInCalgaryAsync(TestOrganisation organisation)
    {
        var made = DateTimeOffset.UtcNow;
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        var centre = await db.Centres.SingleAsync(c => c.Id == organisation.CentreId);
        centre.Province = Provinces.Alberta;
        centre.TimeZoneId = "America/Edmonton";
        var poplar = new Room
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, Name = "Poplar", AgeGroup = AgeGroup.DayCare19MonthsTo2Years, LicensedCapacity = 12, CreatedAtUtc = made,
        };
        var maya = new Child
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, RoomId = poplar.Id, FirstName = "Maya", LastName = "Santos", DateOfBirth = new DateOnly(2024, 9, 14), CreatedAtUtc = made,
        };
        var grace = new StaffMember { Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, FullName = "Grace Mensah", Kind = StaffKind.Employee, CreatedAtUtc = made };
        grace.PinHash = new PasswordHasher<StaffMember>().HashPassword(grace, "2468");
        db.AddRange(poplar, maya, grace, new HealthAlert
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, ChildId = maya.Id, Kind = HealthAlertKind.Allergy, Name = "Peanuts", IsSevere = true, Instructions = "EpiPen in the red bag", CreatedAtUtc = made,
        });
        foreach (var (name, phone, relationship, isGuardian) in new[] { ("Ana Santos", "403-555-0101", "Mother", true), ("Ben Tran", "587-555-0102", "Neighbour", false) })
        {
            var contact = new Contact { Id = Guid.NewGuid(), OrganisationId = organisation.Id, FullName = name, Phone = phone, CreatedAtUtc = made };
            db.AddRange(contact, new ChildContact
            {
                Id = Guid.NewGuid(), OrganisationId = organisation.Id, ChildId = maya.Id, ContactId = contact.Id, Relationship = relationship, IsGuardian = isGuardian, IsEmergencyContact = !isGuardian, CreatedAtUtc = made,
            });
        }
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task ARevokedTablet_GoesBackToSetup_SayingWhy_AndForgetsItsCredential()
    {
        var secrets = new Secrets();
        var connection = new Connection();
        try
        {
            var app = await StartAppAsync(secrets, connection);
            var name = SetUp(app);
            Unlock(app, "Liam Fraser", "1357");
            app.WaitForAssertion(() => Assert.NotEmpty(app.FindAll("[data-testid=room-tab]")), Patience);

            await using (var db = await fixture.OpenDatabaseAsync(TenantScope.System))
            {
                (await db.ClassroomTablets.SingleAsync(t => t.Name == name)).RevokedAtUtc = DateTimeOffset.UtcNow;
                await db.SaveChangesAsync();
            }
            // Locking asks the website for the lock screen, which finds the tablet revoked. (The room
            // screen's own way back, when a call finds it revoked, is in RoomScreenTests.)
            Press(app, "Lock");

            app.WaitForAssertion(() => Assert.Equal("Set up this tablet", app.Find("h1").TextContent), Patience);
            Assert.Equal(ApiClassroomStore.UnknownTablet, app.Find("[data-testid=setup-notice]").TextContent);
            // Amber, not green: a director has something to do.
            Assert.Equal("warning", app.Find("[data-testid=setup-notice]").ClassName);
            Assert.False(secrets.Values.ContainsKey(AppDevice.CredentialKey));
            Assert.True(secrets.Values.ContainsKey(AppDevice.SiteKey));
            Assert.DoesNotContain(Directory.GetFiles(folder), f => Path.GetFileName(f) is FileClassroomDeviceCopy.DayFile or FileClassroomDeviceCopy.PinsFile);
        }
        finally
        {
            await DisposeComponentsAsync();
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
    }

    [Fact]
    public async Task APersonWhosePinIsTakenAway_IsBackAtTheLockScreen_WhichSaysWhyInAmber()
    {
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, "Pinaway");
        await AddMayaInCalgaryAsync(organisation);
        var secrets = new Secrets();
        var connection = new Connection();
        try
        {
            var app = await StartAppAsync(secrets, connection);
            var name = SetUp(app, organisation.OwnerEmail, organisation.CentreName);
            Unlock(app, "Grace Mensah", "2468");
            app.WaitForAssertion(() => Assert.NotEmpty(app.FindAll("button[aria-label='Check in Maya Santos']")), Patience);

            await using (var db = await fixture.OpenDatabaseAsync(TenantScope.System))
            {
                (await db.Staff.SingleAsync(s => s.OrganisationId == organisation.Id)).PinHash = null;
                await db.SaveChangesAsync();
            }
            app.Find("button[aria-label='Check in Maya Santos']").Click();

            // The tablet itself is still registered, so nobody is told to register it again.
            app.WaitForAssertion(() => Assert.Equal("This tablet was locked or is no longer registered.", app.Find("[data-testid=lock-notice]").TextContent), Patience);
            Assert.Equal("warning", app.Find("[data-testid=lock-notice]").ClassName);
            Assert.Equal(name, app.Find("[data-testid=tablet-name]").TextContent);
            Assert.True(secrets.Values.ContainsKey(AppDevice.CredentialKey));
        }
        finally
        {
            await DisposeComponentsAsync();
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
    }
}
