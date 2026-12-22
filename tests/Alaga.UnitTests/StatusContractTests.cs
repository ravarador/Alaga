using System.Text.Json;
using Alaga.Api.Status;
using Alaga.Shared.Status;

namespace Alaga.UnitTests;

/// <summary>The API's response and the web app's copy of it must stay the same shape.</summary>
public class StatusContractTests
{
    [Fact]
    public void ApiResponse_ReadsBackAsSharedStatus()
    {
        var first = new DateTimeOffset(2026, 11, 3, 19, 4, 0, TimeSpan.Zero);
        var last = first.AddDays(1);
        var response = new PlatformStatusResponse(
            "0.1.0+abc",
            "Development",
            new DatabaseStatusResponse(true, 4, first, last, null),
            OldTimeZones: ["America/Edmonton"]);

        // Same JSON settings as ASP.NET Core minimal APIs and GetFromJsonAsync.
        var json = JsonSerializer.Serialize(response, JsonSerializerOptions.Web);
        var status = JsonSerializer.Deserialize<PlatformStatus>(json, JsonSerializerOptions.Web);

        Assert.NotNull(status);
        Assert.Equal("0.1.0+abc", status.ApiVersion);
        Assert.Equal("Development", status.Environment);
        Assert.Equal(new DatabaseStatus(true, 4, first, last, null), status.Database);
        Assert.Equal(["America/Edmonton"], status.OldTimeZones);
    }

    [Fact]
    public void SharedStatus_HasEveryApiField()
    {
        static string[] Names(Type t) => t.GetProperties().Select(p => p.Name).Order().ToArray();

        Assert.Equal(Names(typeof(PlatformStatusResponse)), Names(typeof(PlatformStatus)));
        Assert.Equal(Names(typeof(DatabaseStatusResponse)), Names(typeof(DatabaseStatus)));
    }
}
