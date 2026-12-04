using Alaga.Data.Entities;
using Alaga.Web.Classroom;
using Alaga.Web.Demo;
using Alaga.Web.Identity;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Tests;

/// <summary>
/// Milestone 1.2, task 8: the demo clock's setting is kept in the database, so a restarted web app
/// puts the clock back where it was; resetting removes it. Each test leaves the clock at the real
/// time, because the running web app shares this database.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class DemoClockDatabaseTests(AspireAppFixture fixture)
{
    private static readonly TimeZoneInfo Ontario = TimeZoneInfo.FindSystemTimeZoneById("America/Toronto");

    private DemoClockService ServiceFor(DemoClock clock, ClassroomChanges? changes = null)
    {
        var director = SignedInDatabase.Person(Guid.NewGuid(), Role.Director, Guid.NewGuid(), "Clock Director");
        return new DemoClockService(new SignedInDatabase(fixture, director), clock, new CurrentUser { User = director }, changes);
    }

    [Fact]
    public async Task SettingTheClock_IsKept_SoARestartedAppPutsItBack_AndResettingForgetsIt()
    {
        var clock = new DemoClock(TimeProvider.System);
        var changes = new ClassroomChanges();
        var screenReloaded = new TaskCompletionSource();
        using var screen = changes.Watch(Guid.NewGuid(), () => { screenReloaded.TrySetResult(); return Task.CompletedTask; });
        var service = ServiceFor(clock, changes);
        var tomorrow = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Ontario).DateTime).AddDays(1);
        try
        {
            Assert.Null(await service.SetAsync(tomorrow, new TimeOnly(7, 15)));

            var local = TimeZoneInfo.ConvertTime(clock.GetUtcNow(), Ontario);
            Assert.Equal((tomorrow, 7, 15), (DateOnly.FromDateTime(local.DateTime), local.Hour, local.Minute));
            await screenReloaded.Task.WaitAsync(TimeSpan.FromSeconds(5));

            await using (var db = await fixture.OpenDatabaseAsync(Alaga.Data.Tenancy.TenantScope.None))
            {
                var stored = await db.DemoClock.SingleAsync();
                Assert.Equal(DemoClockSetting.SingleId, stored.Id);
                Assert.Equal("Clock Director", stored.SetBy);
                Assert.Equal(clock.Offset.TotalSeconds, stored.Offset.TotalSeconds, precision: 0);
            }

            // A restart: a new clock at the real time, loaded from the database.
            var restarted = new DemoClock(TimeProvider.System);
            var setting = await ServiceFor(restarted).LoadAsync();
            Assert.NotNull(setting);
            Assert.InRange((restarted.GetUtcNow() - clock.GetUtcNow()).Duration(), TimeSpan.Zero, TimeSpan.FromSeconds(1));

            // Setting it again replaces the one row.
            Assert.Null(await service.SetAsync(tomorrow, new TimeOnly(17, 30)));
            await using (var db = await fixture.OpenDatabaseAsync(Alaga.Data.Tenancy.TenantScope.None))
            {
                Assert.Equal(1, await db.DemoClock.CountAsync());
            }
        }
        finally
        {
            await service.ResetAsync();
        }

        Assert.False(clock.IsMoved);
        var afterReset = new DemoClock(TimeProvider.System);
        Assert.Null(await ServiceFor(afterReset).LoadAsync());
        Assert.False(afterReset.IsMoved);
    }

    [Fact]
    public async Task ATimeTooFarAway_OrSkippedByTheClocksGoingForward_IsRefused_AndNothingIsKept()
    {
        var clock = new DemoClock(TimeProvider.System);
        var service = ServiceFor(clock);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        Assert.Equal("Choose a time within 366 days of today.", await service.SetAsync(today.AddYears(2), new TimeOnly(7, 15)));
        Assert.Equal(
            "2:30 AM doesn't happen on March 14: the clocks go forward then. Choose another time.",
            await service.SetAsync(new DateOnly(2027, 3, 14), new TimeOnly(2, 30)));

        Assert.False(clock.IsMoved);
        await using var db = await fixture.OpenDatabaseAsync(Alaga.Data.Tenancy.TenantScope.None);
        Assert.Equal(0, await db.DemoClock.CountAsync());
    }

    [Fact]
    public void DemoClockSetting_IsNotTenantData()
    {
        // The clock is the whole site's: it belongs to no organisation and has no row-level security.
        Assert.False(typeof(Alaga.Data.Tenancy.ITenantOwned).IsAssignableFrom(typeof(DemoClockSetting)));
    }
}
