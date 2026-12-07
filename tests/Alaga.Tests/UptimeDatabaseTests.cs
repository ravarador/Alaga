using System.Net.Http.Json;
using Alaga.Data.Entities;
using Alaga.Data.Platform;
using Alaga.Data.Tenancy;
using Alaga.Shared.Status;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Tests;

/// <summary>
/// Milestone 4.5, task 2, against SQL Server: the running website records each minute it is up,
/// once per minute, forgets minutes older than 90 days, and the API reports the uptime the status
/// page shows.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class UptimeDatabaseTests(AspireAppFixture fixture)
{
    [Fact]
    public async Task TheRunningWebsite_RecordsThatItIsUp()
    {
        // It records a minute as it starts, then each minute: one from the last two minutes is there.
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.None);
        var recent = UptimeRules.Minute(DateTimeOffset.UtcNow).AddMinutes(-2);
        var deadline = DateTimeOffset.UtcNow.AddSeconds(90);
        while (!await db.UptimeBeats.AnyAsync(b => b.MinuteUtc >= recent) && DateTimeOffset.UtcNow < deadline)
        {
            await Task.Delay(TimeSpan.FromSeconds(2));
        }
        Assert.True(await db.UptimeBeats.AnyAsync(b => b.MinuteUtc >= recent), "No uptime recorded in the last two minutes.");

        var summary = await UptimeRules.ReadAsync(db, DateTimeOffset.UtcNow);
        Assert.NotNull(summary.MeasuredSinceUtc);
        Assert.True(summary.LastBeatUtc >= recent);
    }

    [Fact]
    public async Task AMinute_IsRecordedOnce_AndMinutesOlderThan90DaysAreForgotten()
    {
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.None);
        var now = DateTimeOffset.UtcNow;
        var old = UptimeRules.Minute(now).AddDays(-91);
        db.UptimeBeats.Add(new UptimeBeat { MinuteUtc = old });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        await UptimeRules.RecordAsync(db, now);
        await UptimeRules.RecordAsync(db, now.AddSeconds(1));

        var minute = UptimeRules.Minute(now);
        Assert.Equal(1, await db.UptimeBeats.CountAsync(b => b.MinuteUtc == minute));
        Assert.False(await db.UptimeBeats.AnyAsync(b => b.MinuteUtc == old));
    }

    [Fact]
    public async Task TheApi_ReportsTheUptime()
    {
        using var http = fixture.App.CreateHttpClient("api");
        var status = await http.GetFromJsonAsync<PlatformStatus>("/api/status");

        Assert.NotNull(status?.Uptime);
        Assert.NotNull(status.Uptime.MeasuredSinceUtc);
        Assert.InRange(status.Uptime.LastBeatUtc!.Value, DateTimeOffset.UtcNow.AddMinutes(-3), DateTimeOffset.UtcNow);
        // The minute running now isn't counted until it is over, so in the first minute there is nothing to show.
        if (status.Uptime.Last24Hours is { } day)
        {
            Assert.InRange(day, 0, 100);
            Assert.InRange(status.Uptime.Last30Days!.Value, 0, 100);
        }
    }
}
