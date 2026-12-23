using System.Net;
using System.Net.Http.Json;
using Alaga.Data.Rules;
using Alaga.Ratios;
using Alaga.Shared.Classroom;

namespace Alaga.UnitTests;

/// <summary>
/// The open Android app hears of a change at the centre within seconds, as the web tablet does: it asks
/// the website for the centre's mark, and tells the room screen when it isn't the loaded day's any more.
/// Against the real website it is in Alaga.Tests (AppClassroomTests).
/// </summary>
public sealed class AppChangesTests : IDisposable
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    /// <summary>The website: a day with the centre's mark, and the mark alone.</summary>
    private sealed class FakeSite : HttpMessageHandler
    {
        /// <summary>The centre's mark now, or null for a website from before the marks.</summary>
        public string? Mark { get; set; } = "run-0-0";

        /// <summary>What goes wrong at the next questions, if anything.</summary>
        public Exception? Trouble { get; set; }

        public bool Locked { get; set; }

        /// <summary>The app asks, or loads the day, without a connection or with a revoked tablet.</summary>
        private Task<HttpResponseMessage>? Refused =>
            Trouble is { } trouble ? Task.FromException<HttpResponseMessage>(trouble)
            : Locked ? Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized))
            : null;

        /// <summary>Released each time the app asks for the mark.</summary>
        public SemaphoreSlim Asked { get; } = new(0);

        public List<(string Path, string? Device, string? Bearer)> Calls { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            Calls.Add((path, request.Headers.GetValues(ApiClassroomStore.DeviceHeader).Single(), request.Headers.Authorization?.Parameter));
            if (path == "/api/app/changes")
            {
                Asked.Release();
                return Refused ?? Task.FromResult(Json(new { mark = Mark }));
            }
            if (Refused is { } refused)
            {
                return refused;
            }
            var day = Json(new ClassroomDay(
                Guid.NewGuid(), "Bow Valley", new DateOnly(2026, 12, 23), "America/Edmonton", new ProgramDay(new TimeOnly(7, 0), new TimeOnly(18, 0)),
                [], [], [], GuardRuleBook.ToGuardRules(OntarioRules.Pack2015, OntarioRules.Ratios2015), null, []));
            if (Mark is { } mark)
            {
                day.Headers.Add(ApiClassroomStore.ChangesHeader, mark);
            }
            return Task.FromResult(day);
        }

        private static HttpResponseMessage Json(object body) => new(HttpStatusCode.OK) { Content = JsonContent.Create(body) };
    }

    /// <summary>A clock whose timers ring when the test says so.</summary>
    private sealed class ManualTime : TimeProvider
    {
        private readonly List<Ringing> timers = [];

        public int Timers => timers.Count;

        public TimeSpan Every { get; private set; }

        public void Ring() => timers.ToList().ForEach(t => t.Ring());

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            Every = period;
            var timer = new Ringing(timers, () => callback(state));
            timers.Add(timer);
            return timer;
        }

        private sealed class Ringing(List<Ringing> timers, Action ring) : ITimer
        {
            public void Ring() => ring();

            public bool Change(TimeSpan dueTime, TimeSpan period) => true;

            public void Dispose() => timers.Remove(this);

            public ValueTask DisposeAsync()
            {
                Dispose();
                return ValueTask.CompletedTask;
            }
        }
    }

    private readonly FakeSite site = new();
    private readonly ManualTime time = new();
    private readonly HttpClient http;
    private readonly ApiClassroomStore store;
    private readonly SemaphoreSlim heard = new(0);

    public AppChangesTests()
    {
        http = new HttpClient(site) { BaseAddress = new Uri("https://staging.alaga.test/") };
        store = new ApiClassroomStore(http, new ApiClassroomStore.Credentials("device-credential", "session-token"), time);
    }

    public void Dispose()
    {
        http.Dispose();
        heard.Dispose();
    }

    /// <summary>The room screen: it loads the day again whenever it is called, which can fail.</summary>
    private IDisposable OpenRoom() => store.WatchChanges(async () =>
    {
        try
        {
            await store.LoadDayAsync();
        }
        finally
        {
            heard.Release();
        }
    });

    private async Task HearsAsync(string otherwise) => Assert.True(await heard.WaitAsync(Wait), otherwise);

    /// <summary>The next time to ask comes. What the app did after the one before is over by then.</summary>
    private async Task AskAsync()
    {
        time.Ring();
        Assert.True(await site.Asked.WaitAsync(Wait), "The app didn't ask the website.");
    }

    [Fact]
    public async Task AChangeAtTheCentre_IsHeardAtTheNextQuestion_AndOnlyOnce()
    {
        await store.LoadDayAsync();
        using var room = OpenRoom();
        Assert.Equal(ApiClassroomStore.AskEvery, time.Every);
        await AskAsync();
        await AskAsync();
        Assert.Equal(0, heard.CurrentCount);

        site.Mark = "run-0-1";
        await AskAsync();
        await HearsAsync("The room screen didn't hear of the change.");

        // The day it then loaded came with the new mark, so nothing more is said until the next change.
        await AskAsync();
        await AskAsync();
        Assert.Equal(0, heard.CurrentCount);
        Assert.All(site.Calls, call => Assert.Equal(("device-credential", "session-token"), (call.Device, call.Bearer)));
    }

    [Fact]
    public async Task WithoutAnAnswer_TheRoomScreenHears_SoThatItSaysThereIsNoConnection()
    {
        await store.LoadDayAsync();
        using var room = OpenRoom();

        site.Trouble = new HttpRequestException("No connection");
        await AskAsync();
        await HearsAsync("The room screen didn't hear that the connection is gone.");
        site.Trouble = new TaskCanceledException("The website took longer than 30 seconds to answer.");
        await AskAsync();
        await HearsAsync("The room screen didn't hear that the website takes too long.");

        // The connection is back, and something changed meanwhile.
        (site.Trouble, site.Mark) = (null, "run-0-1");
        await AskAsync();
        await HearsAsync("The room screen didn't hear of the change.");
        await AskAsync();
        await AskAsync();
        Assert.Equal(0, heard.CurrentCount);
    }

    [Fact]
    public async Task ATabletThatADirectorRevoked_TellsTheRoomScreen_WhichThenLocks()
    {
        await store.LoadDayAsync();
        using var room = OpenRoom();
        site.Locked = true;

        await AskAsync();

        await HearsAsync("The room screen didn't hear that the tablet is locked.");
    }

    [Fact]
    public async Task WithAWebsiteFromBeforeTheMarks_ItDoesntAsk()
    {
        site.Mark = null;
        await store.LoadDayAsync();
        using var room = OpenRoom();

        time.Ring();

        Assert.False(await site.Asked.WaitAsync(TimeSpan.FromMilliseconds(200)));
        Assert.Equal(0, heard.CurrentCount);
    }

    [Fact]
    public async Task OnceTheRoomScreenCloses_ItStopsAsking()
    {
        await store.LoadDayAsync();
        var room = OpenRoom();
        await AskAsync();
        Assert.Equal(1, time.Timers);

        room.Dispose();

        Assert.True(SpinWait.SpinUntil(() => time.Timers == 0, Wait), "The timer is still there.");
    }
}
