using System.Buffers.Text;
using System.Collections.Concurrent;
using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Alaga.Data;
using Alaga.Data.Auditing;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Ratios;
using Alaga.Ratios.Localization;
using Alaga.Web.Auditing;
using Alaga.Web.Children;
using Alaga.Web.Email;
using Alaga.Web.Family;
using Alaga.Web.Identity;
using Alaga.Web.Localization;
using Alaga.Web.Photos;
using Alaga.Web.Push;
using Alaga.Web.Reports;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace Alaga.Tests;

/// <summary>
/// Gaps in the plan, task 4, against SQL Server: who hears of what on their phone, and in which language; a
/// phone that takes no more notifications comes off the list; a parent turns them on and off themselves, and
/// a browser belongs to whoever did so there last; and the site makes its own key. No push service is
/// called: a stand-in keeps what each phone was sent.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class FamilyNotificationDatabaseTests(AspireAppFixture fixture)
{
    private const string Site = "https://alaga.example/";

    private static readonly FamilyNewsChoices All = new(true, true, true, true);

    private static readonly FamilyNewsChoices Nothing = new(false, false, false, false);

    /// <summary>The browsers' push services: what they got, by the name at the end of the phone's address.</summary>
    private sealed class PushServices : IWebPushSender
    {
        private readonly ConcurrentQueue<WebPush> sent = new();

        /// <summary>The phones that take no more.</summary>
        public HashSet<string> Gone { get; } = [];

        public Task<PushOutcome> SendAsync(WebPush push, CancellationToken cancellationToken = default)
        {
            if (Gone.Contains(NameOf(push)))
            {
                return Task.FromResult(PushOutcome.Gone);
            }
            sent.Enqueue(push);
            return Task.FromResult(PushOutcome.Sent);
        }

        private static string NameOf(WebPush push) => push.Target.Address.Segments[^1];

        /// <summary>What came since the last time.</summary>
        public List<WebPush> Take()
        {
            var all = new List<WebPush>();
            while (sent.TryDequeue(out var push))
            {
                all.Add(push);
            }
            return all;
        }

        /// <summary>The same as "phone: what it says", by name.</summary>
        public string[] TakeTexts() => [.. Take().Select(p => $"{NameOf(p)}: {Shown(p).GetProperty("body")}").Order(StringComparer.Ordinal)];

        public static JsonElement Shown(WebPush push) => JsonSerializer.Deserialize<JsonElement>(push.Text).GetProperty("notification");
    }

    private sealed record Place(Guid OrganisationId, Guid Centre, string CentreName, Guid Maya, Guid Leo, Dictionary<string, (Guid User, Guid Contact)> People)
    {
        public PushServices Services { get; } = new();

        public DevelopmentOutbox Outbox { get; } = new();

        /// <summary>One of the parents, signed in here.</summary>
        public ClaimsPrincipal this[string name]
        {
            get
            {
                var person = SignedInDatabase.Person(OrganisationId, Role.Parent, centreId: null, name);
                var identity = (ClaimsIdentity)person.Identity!;
                identity.RemoveClaim(identity.FindFirst(ClaimTypes.NameIdentifier));
                identity.AddClaim(new Claim(ClaimTypes.NameIdentifier, People[name].User.ToString()));
                return person;
            }
        }
    }

    /// <summary>
    /// Maya's guardians are Ana, Omar, who reads French, Daniel, who may never have her, and Rosa, who is a
    /// parent on Alaga at another organisation only. Nana picks Maya up and isn't a guardian. Leo is Omar's too.
    /// </summary>
    /// <param name="ana">Ana's account, when she has one already.</param>
    private async Task<Place> SavedPlaceAsync(string name, Guid? ana = null)
    {
        var (now, id) = (DateTimeOffset.UtcNow, Guid.NewGuid());
        var centre = new Centre { Id = Guid.NewGuid(), OrganisationId = id, Name = $"{name} centre", CreatedAtUtc = now };
        var room = new Room { Id = Guid.NewGuid(), OrganisationId = id, CentreId = centre.Id, Name = "Foxes", AgeGroup = AgeGroup.Toddler, LicensedCapacity = 15, CreatedAtUtc = now };
        Child Child(string first) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = id, CentreId = centre.Id, RoomId = room.Id, FirstName = first, LastName = "Santos", DateOfBirth = new(2024, 11, 1), CreatedAtUtc = now,
        };
        var (maya, leo) = (Child("Maya"), Child("Leo"));
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        db.AddRange(new Organisation { Id = id, Name = name, CreatedAtUtc = now }, centre, room, maya, leo);

        var people = new Dictionary<string, (Guid, Guid)>();
        void Person(string first, string language, bool guardian, PickupPermission pickup, bool isParentHere, params Child[] children)
        {
            var user = new AlagaUser
            {
                Id = Guid.NewGuid(), UserName = $"{Guid.NewGuid():N}@push.test", Email = $"{first.ToLowerInvariant()}@push.test", DisplayName = $"{first} Santos", Language = language, CreatedAtUtc = now,
            };
            var userId = user.Id;
            if (first == "Ana" && ana is { } known)
            {
                userId = known;
            }
            else
            {
                db.Add(user);
            }
            var contact = new Contact { Id = Guid.NewGuid(), OrganisationId = id, FullName = $"{first} Santos", UserId = userId, CreatedAtUtc = now };
            db.Add(contact);
            db.AddRange(children.Select(c => new ChildContact
            {
                Id = Guid.NewGuid(), OrganisationId = id, ChildId = c.Id, ContactId = contact.Id, Relationship = "Family", IsGuardian = guardian, Pickup = pickup, CreatedAtUtc = now,
            }));
            var other = new Organisation { Id = Guid.NewGuid(), Name = $"{name} elsewhere", CreatedAtUtc = now };
            if (!isParentHere)
            {
                db.Add(other);
            }
            db.Add(new RoleAssignment { UserId = userId, Role = Role.Parent, OrganisationId = isParentHere ? id : other.Id, CreatedAtUtc = now });
            people[first] = (userId, contact.Id);
        }
        Person("Ana", Languages.English, guardian: true, PickupPermission.MayPickUp, isParentHere: true, maya);
        Person("Omar", Languages.French, guardian: true, PickupPermission.MayPickUp, isParentHere: true, maya, leo);
        Person("Daniel", Languages.English, guardian: true, PickupPermission.MayNotPickUp, isParentHere: true, maya);
        Person("Nana", Languages.English, guardian: false, PickupPermission.MayPickUp, isParentHere: true, maya);
        Person("Rosa", Languages.English, guardian: true, PickupPermission.MayPickUp, isParentHere: false, maya);
        await db.SaveChangesAsync();
        return new(id, centre.Id, centre.Name, maya.Id, leo.Id, people);
    }

    private FamilyService Family(ClaimsPrincipal user)
    {
        var (database, person) = (new SignedInDatabase(fixture, user), new CurrentUser { User = user });
        var links = new PhotoLinks(new EphemeralDataProtectionProvider(), TimeProvider.System);
        return new(database, person, new ChildrenService(database, person, TimeProvider.System, links, new FileSystemPhotoStore(Path.GetTempPath())), links, TimeProvider.System);
    }

    private FamilyEmailSettingsService Settings(ClaimsPrincipal user) => new(new SignedInDatabase(fixture, user), new CurrentUser { User = user }, Family(user));

    /// <summary>The site's key as a server with these data protection keys keeps it.</summary>
    private async Task<WebPushKeys> KeysAsync(IDataProtectionProvider? protection = null)
    {
        var options = await fixture.DatabaseOptionsAsync();
        var services = new ServiceCollection().AddSingleton(options).BuildServiceProvider();
        return new(services.GetRequiredService<IServiceScopeFactory>(), protection ?? new EphemeralDataProtectionProvider(), new ConfigurationBuilder().Build(), NullLogger<WebPushKeys>.Instance);
    }

    private async Task<FamilyNotificationService> NotificationsAsync(Place place, ClaimsPrincipal user) => new(
        new SignedInDatabase(fixture, user), await fixture.DatabaseOptionsAsync(), new CurrentUser { User = user }, Family(user), await KeysAsync(), place.Services, TimeProvider.System);

    /// <summary>Where a phone or browser of this name takes its notifications.</summary>
    private static string Address(Place place, string name) => $"https://fcm.googleapis.com/fcm/send/{place.OrganisationId:N}/{name}";

    private static BrowserPush Browser(string? address)
    {
        using var browser = new TestBrowser(address ?? "");
        return new(address, browser.PublicKey, browser.Secret, "Mozilla/5.0 (iPhone; CPU iPhone OS 18_7 like Mac OS X)", Touch: true, Site);
    }

    /// <summary>Somebody has turned notifications on already, on a phone or browser of this name.</summary>
    private async Task HasPhoneAsync(Place place, string person, string name)
    {
        var target = WebPushTarget.Read(Address(place, name), Browser("").PublicKey, Browser("").Secret)!;
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        db.Add(new NotificationDevice
        {
            Id = Guid.NewGuid(), OrganisationId = place.OrganisationId, UserId = place.People[person].User, Name = "iPhone", Site = Site,
            Address = Encoding.ASCII.GetBytes(target.Address.AbsoluteUri), PublicKey = target.PublicKey, Secret = target.Secret, TurnedOnAtUtc = target.SinceUtc,
        });
        await db.SaveChangesAsync();
    }

    /// <summary>Everybody's phone, and Ana's laptop.</summary>
    private async Task HavePhonesAsync(Place place)
    {
        foreach (var person in place.People.Keys)
        {
            await HasPhoneAsync(place, person, $"{person.ToLowerInvariant()}-phone");
        }
        await HasPhoneAsync(place, "Ana", "ana-laptop");
    }

    private async Task<int> SendAsync(Place place, FamilyPush push) => await FamilyPushing.SendAsync(
        await fixture.DatabaseOptionsAsync(), place.Services, place.Outbox, Site, TimeProvider.System, NullLogger.Instance, push);

    /// <summary>The phones and browsers on the list, by the name at the end of their address.</summary>
    private async Task<string[]> OnTheListAsync(Place place, string? person = null)
    {
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.OrganisationId));
        var user = person is null ? (Guid?)null : place.People[person].User;
        var addresses = await db.NotificationDevices.Where(d => user == null || d.UserId == user).OrderBy(d => d.TurnedOnAtUtc).Select(d => d.Address).ToListAsync();
        return [.. addresses.Select(a => new Uri(Encoding.ASCII.GetString(a)).Segments[^1])];
    }

    private async Task<List<string>> LogAsync(Place place)
    {
        var owner = SignedInDatabase.Person(place.OrganisationId, Role.Owner, null);
        var (lines, _) = await new AuditLogReader(new SignedInDatabase(fixture, owner), new CurrentUser { User = owner }).PageAsync(null);
        return [.. lines.Select(l => $"{l.Who}: {l.Summary}")];
    }

    [Fact]
    public async Task WhatIsNew_ReachesTheGuardiansWhoWantToKnow_OnAllTheirPhones_InTheirLanguage()
    {
        var place = await SavedPlaceAsync("Push kinds");
        await HavePhonesAsync(place);
        FamilyPush About(FamilyNews kind, params Guid[] children) =>
            FamilyPush.About(place.OrganisationId, kind, children, () => new FamilyNote(place.CentreName, Words.Of("New message about {0}", "Maya"), $"/app/family/{place.Maya}", "tag"));
        string[] anas = ["ana-laptop: New message about Maya", "ana-phone: New message about Maya"];
        const string omars = "omar-phone: Nouveau message au sujet de Maya";

        // Each kind can be turned off by itself. Omar, who has two of the children in it, gets one of each.
        var kinds = new Dictionary<FamilyNews, FamilyNewsChoices>
        {
            [FamilyNews.DailyReport] = All with { DailyReports = false }, [FamilyNews.Message] = All with { Messages = false },
            [FamilyNews.Announcement] = All with { Announcements = false }, [FamilyNews.Photos] = All with { Photos = false },
        };
        foreach (var (off, choices) in kinds)
        {
            Assert.Null(await Settings(place["Ana"]).SaveAsync(All, choices));
            foreach (var kind in kinds.Keys)
            {
                var expected = kind == off ? 1 : 3;
                Assert.Equal((kind, expected), (kind, await SendAsync(place, About(kind, place.Maya, place.Leo))));
                Assert.Equal(kind == off ? [omars] : [.. anas, omars], place.Services.TakeTexts());
            }
        }

        // What they have to act on always comes, and at once. The emails are a choice of their own.
        Assert.Null(await Settings(place["Ana"]).SaveAsync(All, Nothing));
        foreach (var (kind, urgency) in new[] { (FamilyNews.Incident, WebPushUrgency.High), (FamilyNews.SupplyAlert, WebPushUrgency.High) })
        {
            Assert.Equal(3, await SendAsync(place, About(kind, place.Maya)));
            Assert.All(place.Services.Take(), p => Assert.Equal((urgency, TimeSpan.FromDays(3)), (p.Urgency, p.KeepFor)));
        }
        Assert.Equal((Nothing, All), ((await Settings(place["Ana"]).LoadAsync())!.Notifications, (await Settings(place["Ana"]).LoadAsync())!.Choices));
        Assert.Null(await Settings(place["Ana"]).SaveAsync(Nothing));
        Assert.Equal((Nothing, Nothing), ((await Settings(place["Ana"]).LoadAsync())!.Notifications, (await Settings(place["Ana"]).LoadAsync())!.Choices));

        // What is one person's goes to them alone: also to a father who pays and may not pick up.
        FamilyPush For(FamilyNews kind, string person) =>
            FamilyPush.For(place.OrganisationId, kind, place.People[person].Contact, () => new FamilyNote(place.CentreName, "Yours", "/app/family", "tag"));
        Assert.Equal(1, await SendAsync(place, For(FamilyNews.Invoice, "Daniel")));
        var invoice = Assert.Single(place.Services.Take());
        Assert.Equal((WebPushUrgency.Normal, place.CentreName, $"{Site}app/family", "en"),
            (invoice.Urgency, PushServices.Shown(invoice).GetProperty("title").GetString(), PushServices.Shown(invoice).GetProperty("navigate").GetString(), PushServices.Shown(invoice).GetProperty("lang").GetString()));
        Assert.Equal(2, await SendAsync(place, For(FamilyNews.Pickup, "Ana")));
        Assert.Equal(["ana-laptop: Yours", "ana-phone: Yours"], place.Services.TakeTexts());

        // Leo is Omar's alone.
        Assert.Equal(1, await SendAsync(place, About(FamilyNews.DailyReport, place.Leo)));
        Assert.Equal([omars], place.Services.TakeTexts());
        Assert.Empty(place.Outbox.Newest());
    }

    [Fact]
    public async Task APhoneThatTakesNoMore_ComesOffTheList_AndAnEmailSaysSoOnlyToWhoWouldHearNothing()
    {
        var place = await SavedPlaceAsync("Push gone");
        await HavePhonesAsync(place);
        FamilyPush report = FamilyPush.About(place.OrganisationId, FamilyNews.DailyReport, place.Maya, () => new FamilyNote(place.CentreName, "Report", "/app/family", "tag"));
        // Ana gets her daily reports and photos only on her phone and laptop; Omar gets every email as well.
        Assert.Null(await Settings(place["Ana"]).SaveAsync(All with { DailyReports = false, Photos = false }));

        place.Services.Gone.Add("ana-phone");
        place.Services.Gone.Add("omar-phone");
        Assert.Equal(1, await SendAsync(place, report));
        Assert.Equal(["ana-laptop"], await OnTheListAsync(place, "Ana"));
        Assert.Empty(await OnTheListAsync(place, "Omar"));
        Assert.Empty(place.Outbox.Newest());

        place.Services.Gone.Add("ana-laptop");
        Assert.Equal(0, await SendAsync(place, report));
        Assert.Empty(await OnTheListAsync(place, "Ana"));
        var email = Assert.Single(place.Outbox.Newest());
        Assert.Equal(("ana@push.test", "Alaga's notifications stopped: iPhone", $"{Site}app/family/email"), (email.To, email.Subject, email.Link));
        Assert.Contains("daily reports, new photos.", email.Body, StringComparison.Ordinal);

        Assert.Equal(0, await SendAsync(place, report));
        Assert.Single(place.Outbox.Newest());
        Assert.Equal(3, (await LogAsync(place)).Count(l => l == "Notifications to families: Notifications turned off: iPhone"));
    }

    [Fact]
    public async Task AParent_TurnsThemOnInEachBrowser_AndABrowserIsWhoseeverDidSoLast()
    {
        var place = await SavedPlaceAsync("Push turned on");
        var ana = await NotificationsAsync(place, place["Ana"]);

        var phone = await ana.TurnOnAsync(Browser(Address(place, "phone")), before: null);
        Assert.Equal((null, PushOutcome.Sent), (phone.Problem, phone.First));
        Assert.Equal(["phone: This is how Alaga tells you that there is something new from your child's centre."], place.Services.TakeTexts());
        var laptop = await ana.TurnOnAsync(Browser(Address(place, "laptop")) with { UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/143.0.0.0 Safari/537.36" }, before: null);
        Assert.Equal([("iPhone", true), ("Chrome on Windows", false)], (await ana.MineAsync(phone.Key)).Select(d => (d.Name, d.IsThisOne)));
        Assert.Equal([false, false], (await ana.MineAsync(null)).Select(d => d.IsThisOne));
        Assert.Equal(CentreTime.DayAt(DateTimeOffset.UtcNow, "America/Toronto"), (await ana.MineAsync(null))[0].Since);

        // Pressed again it stays one, with the keys the browser gave last; with a new address, that takes the old one's place.
        var again = Browser(Address(place, "phone"));
        Assert.Equal(phone.Key, (await ana.TurnOnAsync(again, phone.Key)).Key);
        Assert.Equal(["laptop", "phone"], await OnTheListAsync(place));
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.OrganisationId)))
        {
            var addressed = Encoding.ASCII.GetBytes(Address(place, "phone"));
            var stored = await db.NotificationDevices.AsNoTracking().SingleAsync(d => d.Address == addressed);
            Assert.Equal((again.PublicKey, again.Secret, Site), (Base64Url.EncodeToString(stored.PublicKey), Base64Url.EncodeToString(stored.Secret), stored.Site));
        }
        Assert.Equal(
            ["Ana: Notifications turned on again: iPhone", "Ana: Notifications turned on: Chrome on Windows", "Ana: Notifications turned on: iPhone"],
            (await LogAsync(place)).Take(3));
        var renewed = await ana.TurnOnAsync(Browser(Address(place, "phone-renewed")), phone.Key);
        Assert.NotEqual(phone.Key, renewed.Key);
        Assert.Equal(["laptop", "phone-renewed"], await OnTheListAsync(place));

        // Omar signs in on the laptop: it is his now. He can't turn off Ana's phone.
        var omar = await NotificationsAsync(place, place["Omar"]);
        Assert.Equal(PushOutcome.Sent, (await omar.TurnOnAsync(Browser(Address(place, "laptop")), laptop.Key)).First);
        Assert.Equal(["phone-renewed"], await OnTheListAsync(place, "Ana"));
        Assert.Equal(["laptop"], await OnTheListAsync(place, "Omar"));
        var hers = Assert.Single(await ana.MineAsync(renewed.Key));
        await omar.TurnOffAsync(hers.Id);
        Assert.Equal(["phone-renewed"], await OnTheListAsync(place, "Ana"));
        await ana.TurnOffAsync(hers.Id);
        await ana.TurnOffAsync(hers.Id);
        Assert.Equal(["laptop"], await OnTheListAsync(place));

        // One that its push service has dropped already has to be made anew.
        place.Services.Gone.Add("old");
        Assert.Equal(PushOutcome.Gone, (await ana.TurnOnAsync(Browser(Address(place, "old")), null)).First);
        Assert.Empty(await OnTheListAsync(place, "Ana"));

        // Ten, and then the oldest gives way.
        for (var i = 1; i <= NotificationDevice.MaxPerPerson + 2; i++)
        {
            Assert.Null((await ana.TurnOnAsync(Browser(Address(place, $"no-{i}")), null)).Problem);
        }
        Assert.Equal(Enumerable.Range(3, NotificationDevice.MaxPerPerson).Select(i => $"no-{i}"), await OnTheListAsync(place, "Ana"));

        var log = await LogAsync(place);
        Assert.Contains("Ana: Notifications turned off: iPhone", log);
        Assert.Contains("Omar: Notifications turned off: Chrome on Windows", log);
    }

    [Fact]
    public async Task NothingIsSentToAnAddressThatIsNoPushServices_NorTurnedOnForAnyoneElse()
    {
        var place = await SavedPlaceAsync("Push refused");
        var ana = await NotificationsAsync(place, place["Ana"]);
        foreach (var address in new[] { "https://localhost/a", "https://example.com/a", "http://fcm.googleapis.com/a", null })
        {
            Assert.Equal(new TurnedOn("Alaga can't send notifications to this browser. Try another one.", null, PushOutcome.NotSent), await ana.TurnOnAsync(Browser(address), null));
        }
        foreach (var role in new[] { Role.Owner, Role.Director, Role.Educator })
        {
            var staff = await NotificationsAsync(place, SignedInDatabase.Person(place.OrganisationId, role, role == Role.Owner ? null : place.Centre));
            Assert.Equal(new TurnedOn(FamilyEmailSettingsService.NotAGuardian, null, PushOutcome.NotSent), await staff.TurnOnAsync(Browser(Address(place, "staff")), null));
            Assert.Empty(await staff.MineAsync(null));
        }
        Assert.Empty(await OnTheListAsync(place));
        Assert.Empty(place.Services.Take());
    }

    [Fact]
    public async Task SigningOut_StopsThemInThatBrowser_InEachOrganisation()
    {
        var first = await SavedPlaceAsync("Push first");
        var second = await SavedPlaceAsync("Push second", first.People["Ana"].User);
        // Ana has children at two organisations, and one phone.
        var (here, there) = (await NotificationsAsync(first, first["Ana"]), await NotificationsAsync(second, second["Ana"]));
        var shared = Address(first, "phone");
        var phone = await here.TurnOnAsync(Browser(shared), null);
        Assert.Equal(phone.Key, (await there.TurnOnAsync(Browser(shared), phone.Key)).Key);
        await here.TurnOnAsync(Browser(Address(first, "laptop")), null);

        await there.SignedOutAsync(phone.Key!);
        Assert.Equal(["laptop"], await OnTheListAsync(first));
        Assert.Empty(await OnTheListAsync(second));
        Assert.Contains("Ana: Notifications turned off: iPhone", await LogAsync(first));

        // Somebody else who turns them on there takes it from her, also in an organisation of which they are no part.
        await here.TurnOnAsync(Browser(shared), null);
        var omar = await NotificationsAsync(second, second["Omar"]);
        await omar.TurnOnAsync(Browser(shared), phone.Key);
        Assert.Equal(["laptop"], await OnTheListAsync(first));
        Assert.Equal(["phone"], await OnTheListAsync(second));
        Assert.Contains("Notifications to families: Notifications turned off: iPhone", await LogAsync(first));
        Assert.DoesNotContain(await LogAsync(first), l => l.StartsWith("Omar", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AnotherOrganisation_SeesAndWritesNoneOfThePhones()
    {
        var (place, other) = (await SavedPlaceAsync("Push mine"), await SavedPlaceAsync("Push theirs"));
        await HavePhonesAsync(place);

        // Something of theirs, about our child or for our contact, reaches nobody here.
        Assert.Equal(0, await SendAsync(place, FamilyPush.About(other.OrganisationId, FamilyNews.Incident, place.Maya, () => new FamilyNote("", "", "/", ""))));
        Assert.Equal(0, await SendAsync(place, FamilyPush.For(other.OrganisationId, FamilyNews.Invoice, place.People["Ana"].Contact, () => new FamilyNote("", "", "/", ""))));

        await using var theirs = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(other.OrganisationId));
        Assert.Equal(0, await theirs.NotificationDevices.IgnoreQueryFilters().CountAsync(d => d.OrganisationId == place.OrganisationId));
        theirs.Add(new NotificationDevice
        {
            Id = Guid.NewGuid(), OrganisationId = place.OrganisationId, UserId = other.People["Ana"].User, Name = "iPhone", Site = Site,
            Address = Encoding.ASCII.GetBytes(Address(other, "phone")), PublicKey = new byte[65], Secret = new byte[16], TurnedOnAtUtc = DateTimeOffset.UtcNow,
        });
        await Assert.ThrowsAsync<TenantViolationException>(() => theirs.SaveChangesAsync());
    }

    [Fact]
    public async Task TheSite_MakesItsKeyOnce_SendsWithIt_AndMakesANewOneWhenItCantReadIt()
    {
        // The web app under test has read its own key already, or reads what stands here again at the end.
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        var before = await db.WebPushKeys.AsNoTracking().SingleOrDefaultAsync();
        try
        {
            await db.WebPushKeys.ExecuteDeleteAsync();
            var server = new EphemeralDataProtectionProvider();
            using var keys = await KeysAsync(server);
            var key = await keys.IdentityAsync();
            // After a restart, and on two servers that start at the same moment, it is the same.
            using var again = await KeysAsync(server);
            using var beside = await KeysAsync(server);
            Assert.All(await Task.WhenAll(again.IdentityAsync(), beside.IdentityAsync()), k => Assert.Equal((key.PublicKey, key.MadeAtUtc), (k.PublicKey, k.MadeAtUtc)));
            var stored = await db.WebPushKeys.AsNoTracking().SingleAsync();
            // The database doesn't hold it in the open.
            Assert.ThrowsAny<CryptographicException>(() => { using var open = ECDsa.Create(); open.ImportPkcs8PrivateKey(stored.ProtectedPrivateKey, out _); });

            // What a push service gets: who sends, how long to keep it, how much it hurries, and what only the browser reads.
            using var browser = new TestBrowser("https://web.push.apple.com/phone");
            var target = WebPushTarget.Read(browser.Address, browser.PublicKey, browser.Secret)!;
            var service = new PushService();
            using var http = new HttpClient(service);
            var sender = new WebPushSender(http, keys, NullLogger<WebPushSender>.Instance);
            var push = new WebPush(target, new FamilyNote("Centre", "Zoé is here", "/app/family", "tag").ToPushMessage(Site, "en"), WebPushUrgency.High, TimeSpan.FromDays(3));
            Assert.Equal(PushOutcome.Sent, await sender.SendAsync(push));
            var (address, headers, body) = Assert.Single(service.Received);
            Assert.Equal((browser.Address, "259200", "high", "aes128gcm", "application/octet-stream"),
                (address, headers["TTL"], headers["Urgency"], headers["Content-Encoding"], headers["Content-Type"]));
            Assert.Equal(key.AuthorizationFor(target.Address, DateTimeOffset.UtcNow), headers["Authorization"]);
            Assert.Equal("Zoé is here", browser.Read(body).GetProperty("notification").GetProperty("body").GetString());
            foreach (var (answer, outcome) in new (HttpStatusCode?, PushOutcome)[]
            {
                (HttpStatusCode.OK, PushOutcome.Sent), (HttpStatusCode.NotFound, PushOutcome.Gone), (HttpStatusCode.Gone, PushOutcome.Gone),
                (HttpStatusCode.Forbidden, PushOutcome.NotSent), (HttpStatusCode.RequestEntityTooLarge, PushOutcome.NotSent), (HttpStatusCode.Redirect, PushOutcome.NotSent), (null, PushOutcome.NotSent),
            })
            {
                service.Answer = answer;
                Assert.Equal((answer, outcome), (answer, await sender.SendAsync(push)));
            }

            // A copy of the database on another machine makes its own key: for it, what was turned on with this one is gone.
            using var elsewhere = await KeysAsync();
            Assert.NotEqual(key.PublicKey, (await elsewhere.IdentityAsync()).PublicKey);
            service.Received.Clear();
            Assert.Equal(PushOutcome.Gone, await new WebPushSender(http, elsewhere, NullLogger<WebPushSender>.Instance).SendAsync(push));
            Assert.Empty(service.Received);
        }
        finally
        {
            await db.WebPushKeys.ExecuteDeleteAsync();
            if (before is not null)
            {
                db.WebPushKeys.Add(before);
                await db.SaveChangesAsync();
            }
        }
    }

    /// <summary>A push service on the web: keeps what it gets, and answers as it is told to; with nothing, it can't be reached.</summary>
    private sealed class PushService : HttpMessageHandler
    {
        public HttpStatusCode? Answer { get; set; } = HttpStatusCode.Created;

        public List<(string Address, Dictionary<string, string> Headers, byte[] Body)> Received { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var headers = request.Headers.Concat(request.Content!.Headers).ToDictionary(h => h.Key, h => string.Join(",", h.Value));
            Received.Add((request.RequestUri!.OriginalString, headers, await request.Content.ReadAsByteArrayAsync(cancellationToken)));
            return new HttpResponseMessage(Answer ?? throw new HttpRequestException("No connection"));
        }
    }
}
