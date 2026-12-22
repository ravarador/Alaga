using Aspire.Hosting;
using Microsoft.Extensions.Logging;

namespace Alaga.Tests;

/// <summary>
/// Starts the whole platform once (SQL Server in Docker, migrations, API, web) and shares it
/// between the tests in the "Aspire app" collection. The database starts empty each run.
/// </summary>
public sealed class AspireAppFixture : IAsyncLifetime
{
    public static readonly TimeSpan StartTimeout = TimeSpan.FromMinutes(4);

    public DistributedApplication App { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        // Alberta is offered here before the real sites offer it (Alberta plan, task 6), so its rules are tested first.
        App = await StartAsync(["--Database:UseDataVolume=false", "--Provinces:Offered=ON,AB"]);
    }

    public async Task DisposeAsync()
    {
        if (App is not null)
        {
            await App.DisposeAsync();
        }
    }

    /// <summary>Builds and starts the Aspire host, then waits until the web app is healthy.</summary>
    public static async Task<DistributedApplication> StartAsync(string[] args)
    {
        using var cts = new CancellationTokenSource(StartTimeout);
        var appHost = await DistributedApplicationTestingBuilder.CreateAsync<Projects.Alaga_AppHost>(args, cts.Token);
        appHost.Services.AddLogging(logging =>
        {
            logging.SetMinimumLevel(LogLevel.Information);
            logging.AddFilter("Aspire.", LogLevel.Warning);
        });
        appHost.Services.ConfigureHttpClientDefaults(clientBuilder => clientBuilder.AddStandardResilienceHandler());

        var app = await appHost.BuildAsync(cts.Token);
        try
        {
            await app.StartAsync(cts.Token);
            await app.ResourceNotifications.WaitForResourceHealthyAsync("web", cts.Token);
            return app;
        }
        catch
        {
            await app.DisposeAsync();
            throw;
        }
    }
}

[CollectionDefinition(Name)]
public sealed class AspireAppCollection : ICollectionFixture<AspireAppFixture>
{
    public const string Name = "Aspire app";
}
