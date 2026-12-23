using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Alaga.Shared.Classroom;

namespace Alaga.UnitTests;

/// <summary>
/// Milestone 1.7, task 3: the app's setup calls and what the device keeps between runs. The calls
/// against the real site are in Alaga.Tests (AppShellTests).
/// </summary>
public sealed class AppDeviceTests
{
    private static readonly Uri Site = new("https://staging.alaga.test/");

    /// <summary>The website, answering each call with what the test sets, and remembering the calls.</summary>
    private sealed class FakeSite : HttpMessageHandler
    {
        public Func<HttpRequestMessage, HttpResponseMessage> Answer { get; set; } = _ => new HttpResponseMessage(HttpStatusCode.OK);

        public List<(HttpMethod Method, string Path, string? Bearer, string? Body)> Calls { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls.Add((request.Method, request.RequestUri!.AbsolutePath, request.Headers.Authorization?.Parameter,
                request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken)));
            return Answer(request);
        }
    }

    private static HttpResponseMessage Json(object body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = JsonContent.Create(body) };

    private static (TabletSetup Setup, FakeSite Fake) Setup()
    {
        var fake = new FakeSite();
        return (new TabletSetup(new HttpClient(fake) { BaseAddress = Site }), fake);
    }

    [Theory]
    [InlineData("https://staging.alaga.test", "https://staging.alaga.test/")]
    [InlineData("  https://staging.alaga.test/  ", "https://staging.alaga.test/")]
    [InlineData("staging.alaga.test", "https://staging.alaga.test/")]
    [InlineData("https://staging.alaga.test:8443/signin", "https://staging.alaga.test:8443/")]
    [InlineData("HTTPS://Staging.Alaga.Test", "https://staging.alaga.test/")]
    public void AWebsiteAddress_IsKeptAsItsHttpsRoot(string typed, string kept) =>
        Assert.Equal(new Uri(kept), TabletSetup.ParseSite(typed));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("http://staging.alaga.test")]
    [InlineData("ftp://staging.alaga.test")]
    [InlineData("https://")]
    [InlineData("https://user:secret@staging.alaga.test")]
    [InlineData("https://staging.alaga.test/?next=elsewhere")]
    [InlineData("not an address at all")]
    public void AnAddressThatIsntHttps_OrIsntOne_IsRefused(string? typed) =>
        Assert.Null(TabletSetup.ParseSite(typed));

    [Fact]
    public async Task SigningIn_ChoosingTheCentre_AndRegistering_CallTheWebsite_WithTheDirectorsToken()
    {
        var (setup, fake) = Setup();
        var centre = Guid.NewGuid();
        fake.Answer = request => request.RequestUri!.AbsolutePath switch
        {
            "/api/app/signin" => Json(new { tokenType = "Bearer", accessToken = "director-token", expiresIn = 3600 }),
            "/api/app/centres" => Json(new[] { new { id = centre, name = "Sunrise Main Street" } }),
            "/api/app/tablets" => Json(new { credential = "device-credential", tabletId = Guid.NewGuid() }),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound),
        };

        var token = await setup.SignInAsync(" director@demo.alaga.test ", "the password");
        var centres = await setup.CentresAsync(token.Value!);
        var credential = await setup.RegisterAsync(token.Value!, centre, " Busy Bees tablet ");

        Assert.Equal("director-token", token.Value);
        Assert.Equal([new SetupCentre(centre, "Sunrise Main Street")], centres.Value);
        Assert.Equal("device-credential", credential.Value);
        Assert.Equal(["/api/app/signin", "/api/app/centres", "/api/app/tablets"], fake.Calls.Select(c => c.Path));
        Assert.Null(fake.Calls[0].Bearer);
        Assert.All(fake.Calls.Skip(1), c => Assert.Equal("director-token", c.Bearer));
        using var signIn = JsonDocument.Parse(fake.Calls[0].Body!);
        Assert.Equal("director@demo.alaga.test", signIn.RootElement.GetProperty("email").GetString());
        using var register = JsonDocument.Parse(fake.Calls[2].Body!);
        Assert.Equal(centre, register.RootElement.GetProperty("centreId").GetGuid());
        Assert.Equal("Busy Bees tablet", register.RootElement.GetProperty("name").GetString());
    }

    [Fact]
    public async Task WhatTheWebsiteRefuses_IsShownInItsOwnWords()
    {
        var (setup, fake) = Setup();
        fake.Answer = _ => Json(new { message = "That email or password isn't right." }, HttpStatusCode.Unauthorized);

        var answer = await setup.SignInAsync("director@demo.alaga.test", "wrong");

        Assert.Null(answer.Value);
        Assert.Equal("That email or password isn't right.", answer.Message);
    }

    [Fact]
    public async Task AnEmptyEmailOrPassword_IsntSent()
    {
        var (setup, fake) = Setup();

        Assert.Equal("Enter your email and password.", (await setup.SignInAsync("", "password")).Message);
        Assert.Equal("Enter your email and password.", (await setup.SignInAsync("director@demo.alaga.test", "")).Message);
        Assert.Empty(fake.Calls);
    }

    [Fact]
    public async Task NoConnection_ATimeout_AndAnAddressThatIsntAlaga_EachSaySo()
    {
        var (setup, fake) = Setup();

        fake.Answer = _ => throw new HttpRequestException("No route to host");
        Assert.Equal(TabletSetup.NoConnection, (await setup.SignInAsync("a@b.c", "p")).Message);

        fake.Answer = _ => throw new TaskCanceledException("Timed out");
        Assert.Equal(TabletSetup.NoConnection, (await setup.SignInAsync("a@b.c", "p")).Message);

        fake.Answer = _ => new HttpResponseMessage(HttpStatusCode.NotFound);
        Assert.Contains("isn't an Alaga website", (await setup.SignInAsync("a@b.c", "p")).Message, StringComparison.Ordinal);

        fake.Answer = _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("<html>a router's page</html>", System.Text.Encoding.UTF8, "application/json") };
        Assert.Contains("isn't an Alaga website", (await setup.SignInAsync("a@b.c", "p")).Message, StringComparison.Ordinal);

        fake.Answer = _ => new HttpResponseMessage(HttpStatusCode.BadGateway);
        Assert.Equal("The website couldn't do that just now (error 502). Try again.", (await setup.SignInAsync("a@b.c", "p")).Message);
    }

    [Fact]
    public async Task InFrench_TheSetupSaysSoInFrench_AndAsksTheWebsiteForFrench()
    {
        var before = System.Globalization.CultureInfo.CurrentUICulture;
        System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo("fr-CA");
        try
        {
            var (setup, fake) = Setup();
            string? asked = null;
            fake.Answer = request =>
            {
                asked = request.Headers.TryGetValues(ApiClassroomStore.LanguageHeader, out var values) ? values.Single() : null;
                throw new HttpRequestException("No route to host");
            };
            Assert.Equal(
                "Le site Web n'a pas pu être joint. Vérifiez son adresse et la connexion de cette tablette, puis réessayez.",
                (await setup.SignInAsync("a@b.c", "p")).Message);
            Assert.Equal("fr", asked);

            fake.Answer = _ => new HttpResponseMessage(HttpStatusCode.BadGateway);
            Assert.Equal("Le site Web n'a pas pu le faire pour l'instant (erreur 502). Réessayez.", (await setup.SignInAsync("a@b.c", "p")).Message);
            Assert.Equal("Entrez votre courriel et votre mot de passe.", (await setup.SignInAsync("", "")).Message);
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentUICulture = before;
        }
    }

    private static AppDevice Device(MemorySecrets secrets, MemoryDeviceCopy copy, List<FakeSite>? connected = null, Uri? defaultSite = null) =>
        new(secrets, copy, TimeProvider.System, () =>
        {
            var site = new FakeSite();
            connected?.Add(site);
            return site;
        }, defaultSite);

    [Fact]
    public async Task ANewDevice_HasNoTablet_AndOffersTheBuildsWebsite()
    {
        var device = Device(new MemorySecrets(), new MemoryDeviceCopy(), defaultSite: Site);

        await device.StartAsync();

        Assert.Null(device.Tablet);
        Assert.Equal(Site, device.Site);
        var locked = await Assert.ThrowsAsync<ClassroomLockedException>(() => device.CredentialsAsync());
        Assert.Equal(AppDevice.NotRegistered, locked.Message);
        await device.DayLoadedAsync(); // Nothing to refresh.
    }

    [Fact]
    public async Task Registering_KeepsTheAddressAndCredentialInSecureStorage_ForgetsTheOldCopy_AndTheNextRunHasTheTablet()
    {
        var secrets = new MemorySecrets();
        var copy = new MemoryDeviceCopy { Pins = new KeptPins(DateTimeOffset.UtcNow, [], "Old centre", "Old tablet") };
        var device = Device(secrets, copy);
        await device.StartAsync();

        await device.RegisterAsync(Site, "device-credential");

        Assert.NotNull(device.Tablet);
        Assert.Equal(Site, device.Http!.BaseAddress);
        Assert.Equal(Site.ToString(), secrets.Values[AppDevice.SiteKey]);
        Assert.Equal("device-credential", secrets.Values[AppDevice.CredentialKey]);
        Assert.Equal(1, copy.Forgotten);

        var nextRun = Device(secrets, copy);
        await nextRun.StartAsync();
        Assert.NotNull(nextRun.Tablet);
        Assert.Equal(Site, nextRun.Site);
        // Unlocked by nobody yet: a classroom call is refused until someone unlocks it.
        await Assert.ThrowsAsync<ClassroomLockedException>(() => nextRun.CredentialsAsync());
    }

    [Fact]
    public async Task Forgetting_DropsTheCredentialAndTheCopy_ButKeepsTheAddress()
    {
        var secrets = new MemorySecrets();
        var copy = new MemoryDeviceCopy();
        var device = Device(secrets, copy);
        await device.RegisterAsync(Site, "device-credential");

        await device.ForgetAsync();

        Assert.Null(device.Tablet);
        Assert.False(secrets.Values.ContainsKey(AppDevice.CredentialKey));
        Assert.Equal(Site.ToString(), secrets.Values[AppDevice.SiteKey]);
        Assert.Equal(2, copy.Forgotten);
        var nextRun = Device(secrets, copy);
        await nextRun.StartAsync();
        Assert.Null(nextRun.Tablet);
        Assert.Equal(Site, nextRun.Site);
    }

    [Fact]
    public void TheClient_IsMadeOncePerAddress()
    {
        var connected = new List<FakeSite>();
        var device = Device(new MemorySecrets(), new MemoryDeviceCopy(), connected);
        var other = new Uri("https://other.alaga.test/");

        var first = device.ClientFor(Site);
        Assert.Same(first, device.ClientFor(Site));
        var second = device.ClientFor(other);

        Assert.NotSame(first, second);
        Assert.Equal([Site, other], [first.BaseAddress, second.BaseAddress]);
        Assert.Equal(2, connected.Count);
    }

    [Fact]
    public async Task AStartedDevice_DoesntReadAgain()
    {
        var secrets = new MemorySecrets();
        var device = Device(secrets, new MemoryDeviceCopy());
        await device.StartAsync();
        secrets.Values[AppDevice.SiteKey] = Site.ToString();
        secrets.Values[AppDevice.CredentialKey] = "device-credential";

        await device.StartAsync();

        Assert.Null(device.Tablet);
    }
}
