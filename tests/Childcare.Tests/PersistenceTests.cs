using Aspire.Hosting;
using System.Diagnostics;
using System.Net.Http.Json;
using Childcare.Shared.Status;

namespace Childcare.Tests;

/// <summary>
/// Milestone 0.1 checklist: "Stop and restart everything; the data is still there".
/// Starts the platform with its own Docker volume, stops it, starts it again, and checks
/// the first run's data is still in the database. The volume is removed afterwards.
/// </summary>
public class PersistenceTests
{
    [Fact]
    public async Task DataSurvivesRestart()
    {
        var volume = $"childcare-test-{Guid.NewGuid():N}";
        // The password must stay the same between runs, as it does for developers via user secrets.
        string[] args =
        [
            $"--Database:DataVolumeName={volume}",
            $"--Parameters:sql-password=Test-{Guid.NewGuid():N}!Aa1",
        ];

        try
        {
            PlatformStatus first;
            await using (var app = await AspireAppFixture.StartAsync(args))
            {
                first = await GetStatusAsync(app);
            }

            Assert.True(first.Database.Connected, first.Database.Error);
            Assert.Equal(1, first.Database.StartCount);

            PlatformStatus second;
            await using (var app = await AspireAppFixture.StartAsync(args))
            {
                second = await GetStatusAsync(app);
            }

            Assert.True(second.Database.Connected, second.Database.Error);
            Assert.Equal(2, second.Database.StartCount);
            Assert.Equal(first.Database.FirstStartedAtUtc, second.Database.FirstStartedAtUtc);
            Assert.True(second.Database.LastStartedAtUtc > first.Database.LastStartedAtUtc);
        }
        finally
        {
            await RemoveVolumeAsync(volume);
        }
    }

    private static async Task<PlatformStatus> GetStatusAsync(DistributedApplication app)
    {
        using var http = app.CreateHttpClient("api");
        var status = await http.GetFromJsonAsync<PlatformStatus>("/api/status");
        Assert.NotNull(status);
        return status;
    }

    private static async Task RemoveVolumeAsync(string volume)
    {
        // The SQL Server container can take a moment to be removed after the app stops.
        for (var attempt = 0; attempt < 10; attempt++)
        {
            using var docker = Process.Start(new ProcessStartInfo("docker", ["volume", "rm", "--force", volume])
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            })!;
            await docker.WaitForExitAsync();
            if (docker.ExitCode == 0)
            {
                return;
            }

            await Task.Delay(TimeSpan.FromSeconds(2));
        }
    }
}
