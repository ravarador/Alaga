using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Alaga.Ratios;
using Alaga.Shared.Classroom;
using Alaga.Web.App;
using Alaga.Web.Attendance;

namespace Alaga.Tests;

/// <summary>
/// Milestone 1.7, task 4, server side: the Android app's classroom store (<see cref="ApiClassroomStore"/>)
/// against the running site and SQL Server. An unlocked app tablet loads the day; a check-in made
/// twenty minutes earlier, as one queued while offline, is stored with its original time, once
/// even when sent twice, and a second app tablet hears of it; a report entry is stored; the server's
/// refusals come back as on the web tablet; an observation is stored with its foundations; a revoked
/// tablet is locked out of every call.
/// </summary>
/// <remarks>
/// It uses Ethan Singh in Little Explorers at the real time, whom no other test checks in on the
/// real date, and checks him out at the end.
/// </remarks>
[Collection(AspireAppCollection.Name)]
public class AppClassroomTests(AspireAppFixture fixture)
{
    private sealed record Token(string AccessToken);

    private HttpClient Client() => new() { BaseAddress = fixture.App.GetEndpoint("web", "https") };

    /// <summary>A director registers an app tablet, and Liam unlocks it: its credentials.</summary>
    private static async Task<(ApiClassroomStore.Credentials Credentials, Guid TabletId)> UnlockedTabletAsync(HttpClient http)
    {
        var signIn = await http.PostAsJsonAsync(AppEndpoints.Prefix + "/signin", new AppEndpoints.SignInRequest("director@demo.alaga.test", DemoData.Password));
        var director = (await signIn.Content.ReadFromJsonAsync<Token>())!.AccessToken;
        var register = new HttpRequestMessage(HttpMethod.Post, AppEndpoints.Prefix + "/tablets")
        {
            Content = JsonContent.Create(new AppEndpoints.RegisterRequest(DemoData.CentreId, $"App classroom {Guid.NewGuid().ToString()[..6]}")),
        };
        register.Headers.Authorization = new AuthenticationHeaderValue("Bearer", director);
        var registered = (await (await http.SendAsync(register)).Content.ReadFromJsonAsync<AppEndpoints.RegisterAnswer>())!;

        var lockScreen = new HttpRequestMessage(HttpMethod.Get, AppEndpoints.Prefix + "/tablet");
        lockScreen.Headers.Add(AppEndpoints.DeviceHeader, registered.Credential);
        var liam = (await (await http.SendAsync(lockScreen)).Content.ReadFromJsonAsync<AppEndpoints.TabletAnswer>())!.Staff.Single(s => s.Name == "Liam Fraser");
        var unlock = new HttpRequestMessage(HttpMethod.Post, AppEndpoints.Prefix + "/unlock") { Content = JsonContent.Create(new AppEndpoints.UnlockRequest(liam.Id, "1357")) };
        unlock.Headers.Add(AppEndpoints.DeviceHeader, registered.Credential);
        var unlocked = await http.SendAsync(unlock);
        Assert.Equal(HttpStatusCode.OK, unlocked.StatusCode);
        var session = (await unlocked.Content.ReadFromJsonAsync<Token>())!.AccessToken;
        return (new ApiClassroomStore.Credentials(registered.Credential, session), registered.TabletId);
    }

    /// <summary>A clock whose timers ring when the test says so, rather than every fifteen seconds.</summary>
    private sealed class RungByHand : TimeProvider
    {
        private readonly List<Bell> bells = [];

        public void Ring() => bells.ToList().ForEach(b => b.Ring());

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var bell = new Bell(bells, () => callback(state));
            bells.Add(bell);
            return bell;
        }

        private sealed class Bell(List<Bell> bells, Action ring) : ITimer
        {
            public void Ring() => ring();

            public bool Change(TimeSpan dueTime, TimeSpan period) => true;

            public void Dispose() => bells.Remove(this);

            public ValueTask DisposeAsync()
            {
                Dispose();
                return ValueTask.CompletedTask;
            }
        }
    }

    private static DateTimeOffset ToTheSecond(DateTimeOffset at) => at.AddTicks(-(at.Ticks % TimeSpan.TicksPerSecond));

    [Fact]
    public async Task TheAppsStore_LoadsTheDay_StoresQueuedEntriesWithTheirOriginalTimes_AndPassesOnRefusals()
    {
        using var http = Client();
        var (credentials, tabletId) = await UnlockedTabletAsync(http);
        var store = new ApiClassroomStore(http, credentials);

        var day = await store.LoadDayAsync();
        Assert.Equal(DemoData.CentreId, day.CentreId);
        var explorers = day.Rooms.Single(r => r.Name == "Little Explorers");
        var ethan = day.Children.Single(c => c.Name == "Ethan Singh");
        Assert.Equal(explorers.Id, ethan.RoomId);

        // Another app tablet at the centre has the day open too.
        var time = new RungByHand();
        var next = new ApiClassroomStore(http, (await UnlockedTabletAsync(http)).Credentials, time);
        await next.LoadDayAsync();
        var heard = new TaskCompletionSource();
        using var open = next.WatchChanges(() =>
        {
            heard.TrySetResult();
            return Task.CompletedTask;
        });

        // Made twenty minutes ago while offline (earlier today, just after midnight), and sent twice
        // when the connection came back.
        var checkIn = new ClassroomEntry(Guid.NewGuid(), AttendanceKind.ChildCheckedIn, ToTheSecond(RecentTimes.MinutesAgo(20)), ChildId: ethan.Id, RoomId: explorers.Id);
        Assert.Equal(ClassroomSaveResult.Ok, await store.SaveAsync(checkIn));
        Assert.Equal(ClassroomSaveResult.Ok, await store.SaveAsync(checkIn));
        // The other tablet hears of it the next time it asks, and finds the check-in in the day.
        time.Ring();
        await heard.Task.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Contains((await next.LoadDayAsync()).Events, e => e.Id == checkIn.Id);

        var note = new ReportEntryRecord(Guid.NewGuid(), ethan.Id, ReportEntryKind.Note, ToTheSecond(RecentTimes.MinutesAgo(15)), default, Text: "Built a tall tower");
        Assert.Equal(ClassroomSaveResult.Ok, await store.SaveReportAsync(note));

        var after = await store.LoadDayAsync();
        var stored = Assert.Single(after.Events, e => e.Id == checkIn.Id);
        Assert.Equal(checkIn.OccurredAtUtc, stored.OccurredAtUtc);
        Assert.Equal(note.Text, Assert.Single(after.ReportEntries, e => e.Id == note.Id).Text);
        var state = new ClassroomState(after);
        Assert.True(state.ReportIsOpen(ethan.Id));

        // The day as the site sends it is kept on the device and read back whole (task 4).
        var folder = Path.Combine(Path.GetTempPath(), "alaga-app-copy-" + Guid.NewGuid().ToString("N"));
        try
        {
            await new FileClassroomDeviceCopy(folder).SaveDayAsync(after, DateTimeOffset.UtcNow);
            var kept = (await new FileClassroomDeviceCopy(folder).ReadAsync()).Day!;
            var web = new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web);
            Assert.Equal(System.Text.Json.JsonSerializer.Serialize(after, web), System.Text.Json.JsonSerializer.Serialize(kept, web));
            Assert.True(new ClassroomState(kept).ChildrenFor(explorers.Id).Single(r => r.Child.Id == ethan.Id).IsPresent);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }

        // The server's refusals come back as the web tablet gets them.
        var unknownChild = await store.SaveAsync(new ClassroomEntry(Guid.NewGuid(), AttendanceKind.ChildCheckedIn, DateTimeOffset.UtcNow, ChildId: Guid.NewGuid(), RoomId: explorers.Id));
        Assert.Equal(new ClassroomSaveResult(false, "That child isn't at this centre."), unknownChild);
        var dose = await store.SaveDoseAsync(new MedicationDoseRecord(Guid.NewGuid(), ethan.Id, Guid.NewGuid(), ToTheSecond(DateTimeOffset.UtcNow.AddMinutes(-1))));
        Assert.False(dose.Saved);
        Assert.StartsWith("No medication is authorized for Ethan", dose.Reason);
        Assert.NotNull(await store.LoadMessagesAsync(ethan.Id));
        var call = new AttendanceNoticeRecord(Guid.NewGuid(), Guid.NewGuid(), AttendanceNoticeKind.NoAnswer, day.Date, day.Date, new TimeOnly(9, 0));
        Assert.Equal(new ClassroomSaveResult(false, AttendanceNoticeService.NotFound), await store.SaveNoticeAsync(call));

        // Liam unlocked the tablet, and the demo has it that he read Maya's plan (gaps in the plan, task 6).
        // He can say so again. Under another name nothing is recorded.
        var plan = day.PlanOf(DemoData.Maya.Id)!;
        Assert.Contains(day.UnlockedBy!.Value, plan.ReadBy);
        Assert.Equal(ClassroomSaveResult.Ok, await store.ReadPlanAsync(plan.Id, day.UnlockedBy.Value));
        Assert.Equal(
            new ClassroomSaveResult(false, "Someone else unlocked this tablet. Check the name on the button, then press it again."),
            await store.ReadPlanAsync(plan.Id, day.Staff.First(s => s.Id != day.UnlockedBy).Id));
        Assert.Equal(plan.ReadBy.Order(), (await store.LoadDayAsync()).PlanOf(DemoData.Maya.Id)!.ReadBy.Order());

        // An observation (Milestone 3.1, task 2) goes through the same rules, its foundations intact.
        var observation = new ClassroomObservation(Guid.NewGuid(), ToTheSecond(DateTimeOffset.UtcNow.AddMinutes(-2)), explorers.Id, [ethan.Id],
            "Counted the blocks in his tower.", LearningFoundation.Engagement | LearningFoundation.Expression, SharedWithFamily: false);
        Assert.Equal(new ClassroomSaveResult(false, "Choose at least one foundation it shows."),
            await store.SaveObservationAsync(observation with { Id = Guid.NewGuid(), Foundations = LearningFoundation.None }));
        Assert.Equal(ClassroomSaveResult.Ok, await store.SaveObservationAsync(observation));
        await using (var db = await fixture.OpenDatabaseAsync(Alaga.Data.Tenancy.TenantScope.System))
        {
            var logged = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.SingleAsync(db.Observations, o => o.Id == observation.Id);
            Assert.Equal((LearningFoundation.Engagement | LearningFoundation.Expression, "Liam Fraser"), (logged.Foundations, logged.RecordedByName));
            // Taken out again, so the demo children's portfolios stay as the demo data makes them.
            db.ObservationChildren.RemoveRange(db.ObservationChildren.Where(l => l.ObservationId == observation.Id));
            db.Observations.Remove(logged);
            await db.SaveChangesAsync();
        }

        // Ethan goes home, as he came: the check-out is stored too.
        Assert.Equal(ClassroomSaveResult.Ok,
            await store.SaveAsync(new ClassroomEntry(Guid.NewGuid(), AttendanceKind.ChildCheckedOut, ToTheSecond(DateTimeOffset.UtcNow), ChildId: ethan.Id)));
        Assert.False(new ClassroomState(await store.LoadDayAsync()).ChildrenFor(explorers.Id).Single(r => r.Child.Id == ethan.Id).IsPresent);

        // A wrong or missing credential, or a revoked tablet, is locked out of every call.
        var wrongDevice = new ApiClassroomStore(http, credentials with { DeviceCredential = "not a credential" });
        await Assert.ThrowsAsync<ClassroomLockedException>(() => wrongDevice.LoadDayAsync());
        await using (var db = await fixture.OpenDatabaseAsync(Alaga.Data.Tenancy.TenantScope.System))
        {
            var tablet = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.SingleAsync(db.ClassroomTablets, t => t.Id == tabletId);
            tablet.RevokedAtUtc = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync();
        }
        var locked = await Assert.ThrowsAsync<ClassroomLockedException>(() => store.LoadDayAsync());
        Assert.Equal(AppEndpoints.UnknownTablet, locked.Message);
        await Assert.ThrowsAsync<ClassroomLockedException>(() => store.SaveAsync(checkIn));
        var question = new HttpRequestMessage(HttpMethod.Get, AppEndpoints.Prefix + "/changes");
        question.Headers.Authorization = new AuthenticationHeaderValue("Bearer", credentials.SessionToken);
        question.Headers.Add(AppEndpoints.DeviceHeader, credentials.DeviceCredential);
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.SendAsync(question)).StatusCode);
    }
}
