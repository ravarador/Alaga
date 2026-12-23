using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using Alaga.Shared.Classroom;
using Microsoft.Extensions.DependencyInjection;

namespace Alaga.UnitTests;

/// <summary>
/// The Android app takes the time from the tablet, so a tablet whose clock is wrong would show the wrong ratio and
/// give check-ins the wrong time without a word. Each answer from the website shows it. Against the real website it is
/// in Alaga.Tests (AppShellTests).
/// </summary>
public sealed class DeviceClockTests : BunitContext
{
    private static readonly DateTimeOffset Now = new(2026, 12, 23, 20, 57, 0, TimeSpan.Zero);

    private sealed class SetTime(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;

        public override DateTimeOffset GetUtcNow() => Now;
    }

    /// <summary>The website: its lock screen, with its own time in the answer.</summary>
    private sealed class FakeSite : HttpMessageHandler
    {
        public DateTimeOffset? Time { get; set; } = DeviceClockTests.Now;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var answer = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new { centreName = "Prairie Sky Calgary", tabletName = "Foxes tablet", staff = new[] { new { id = Guid.NewGuid(), name = "Caleb Ross" } } }),
            };
            answer.Headers.Date = Time;
            return Task.FromResult(answer);
        }
    }

    private static DeviceClock Compared(TimeSpan tabletIsAhead, TimeSpan? answerTook = null)
    {
        var clock = new DeviceClock();
        var asked = Now + tabletIsAhead;
        // The website writes its time when it answers: here at the last moment, after the whole wait.
        clock.Compare(Now + (answerTook ?? TimeSpan.Zero), asked, asked + (answerTook ?? TimeSpan.Zero));
        return clock;
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-120)]
    [InlineData(120)]
    [InlineData(-45)]
    public void AClockThatAgrees_OrNearlyDoes_SaysNothing(int seconds)
    {
        var clock = Compared(TimeSpan.FromSeconds(seconds));
        Assert.Null(clock.Off);
        Assert.Null(clock.Warning);
    }

    [Theory]
    [InlineData(-121, "2 minutes slow")]
    [InlineData(-(59 * 60 + 59), "1 h 0 min slow")]
    [InlineData(-66 * 60, "1 h 6 min slow")]
    [InlineData(-3 * 24 * 60 * 60, "3 days slow")]
    [InlineData(10 * 60 + 29, "10 minutes fast")]
    [InlineData(47 * 60 * 60, "47 h 0 min fast")]
    [InlineData(48 * 60 * 60, "2 days fast")]
    public void AWrongClock_SaysByHowMuch(int seconds, string how)
    {
        var clock = Compared(TimeSpan.FromSeconds(seconds));
        Assert.Equal(TimeSpan.FromSeconds(seconds), clock.Off);
        Assert.StartsWith($"This tablet's clock is {how}. Set it right in the tablet's settings", clock.Warning, StringComparison.Ordinal);
    }

    [Fact]
    public void ASlowConnection_IsntAWrongClock_WhereverInTheWaitTheWebsiteAnswered()
    {
        var clock = new DeviceClock();
        for (var at = 0; at <= 10; at++)
        {
            clock.Compare(Now.AddMinutes(at), Now, Now.AddMinutes(10));
            Assert.Null(clock.Warning);
        }
        // The clock can still be told to be wrong through it, by as much as is certain.
        clock.Compare(Now.AddMinutes(70), Now, Now.AddMinutes(10));
        Assert.Equal(TimeSpan.FromMinutes(-60), clock.Off);
    }

    [Fact]
    public void TheScreenHearsOfIt_OnlyWhenTheWarningChanges()
    {
        var clock = new DeviceClock();
        var heard = 0;
        clock.Changed += () => heard++;
        void Slow(double minutes) => clock.Compare(Now, Now.AddMinutes(-minutes), Now.AddMinutes(-minutes));

        Slow(0);
        Assert.Equal(0, heard);
        Slow(66);
        Slow(66.4);
        Assert.Equal(1, heard);
        Slow(67);
        Assert.Equal(2, heard);
        Slow(0);
        Assert.Equal(3, heard);
    }

    [Fact]
    public async Task AnAnswerWithoutATime_ChangesNothing()
    {
        var site = new FakeSite();
        var clock = new DeviceClock();
        using var http = new HttpClient(new DeviceClock.Handler(clock, new SetTime(Now.AddHours(-1)), site)) { BaseAddress = new("https://staging.alaga.test/") };

        site.Time = null;
        await http.GetAsync("/");
        Assert.Null(clock.Off);
        site.Time = Now;
        await http.GetAsync("/");
        Assert.Equal(TimeSpan.FromHours(-1), clock.Off);
        site.Time = null;
        await http.GetAsync("/");
        Assert.Equal(TimeSpan.FromHours(-1), clock.Off);
    }

    [Fact]
    public void InFrench()
    {
        var before = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("fr-CA");
        try
        {
            Assert.Equal("L'horloge de cette tablette retarde de 1\u00a0h\u00a06\u00a0min. Réglez-la dans les paramètres de la tablette\u00a0: d'ici là, le ratio et l'heure des arrivées peuvent être faux.",
                Compared(TimeSpan.FromMinutes(-66)).Warning);
            Assert.Equal("L'horloge de cette tablette avance de 10 minutes. Réglez-la dans les paramètres de la tablette\u00a0: d'ici là, le ratio peut être faux, et des arrivées pourraient ne pas être enregistrées.",
                Compared(TimeSpan.FromMinutes(10)).Warning);
        }
        finally
        {
            CultureInfo.CurrentUICulture = before;
        }
    }

    [Fact]
    public void TheLockScreen_SaysSo_UntilTheClockIsSetRight()
    {
        var time = new SetTime(Now.AddMinutes(-66));
        var secrets = new MemorySecrets { Values = { [AppDevice.SiteKey] = "https://staging.alaga.test/", [AppDevice.CredentialKey] = "device-credential" } };
        var site = new FakeSite();
        Services.AddSingleton(new AppDevice(secrets, new MemoryDeviceCopy(), time, () => site));
        Services.AddSingleton<TimeProvider>(time);

        var app = Render<AppShell>();
        app.WaitForAssertion(() => Assert.StartsWith("This tablet's clock is 1 h 6 min slow.", app.Find("[data-testid=clock-warning]").TextContent, StringComparison.Ordinal));
        Assert.Equal(["warning"], app.Find("[data-testid=clock-warning]").ClassList);

        // Somebody sets the clock right: the next answer from the website shows it.
        time.Now = Now;
        var clock = Services.GetRequiredService<AppDevice>().Clock;
        clock.Compare(Now, Now, Now);
        app.WaitForAssertion(() => Assert.Empty(app.FindAll("[data-testid=clock-warning]")));
    }
}
