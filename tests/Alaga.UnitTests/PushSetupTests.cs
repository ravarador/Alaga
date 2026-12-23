using System.Security.Cryptography;
using System.Text.Json;
using Alaga.Web.Push;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Logging.Abstractions;

namespace Alaga.UnitTests;

/// <summary>
/// Milestone 1.7, task 6: how the website sends push notifications. With a Firebase service
/// account key file set, through Firebase in any environment; without one, development keeps them
/// at /dev/pushes.json and other environments skip them. Sending through Firebase for real needs
/// the project's key, which stays with Ravni ("Waiting on Ravni").
/// </summary>
public sealed class PushSetupTests
{
    private static ServiceProvider Services(string environment, string? credentialsFile = null)
    {
        IConfiguration configuration = new ConfigurationBuilder().AddInMemoryCollection(credentialsFile is null
            ? []
            : [new(PushSetup.CredentialsFileSetting, credentialsFile)]).Build();
        return new ServiceCollection().AddLogging().AddSingleton(TimeProvider.System).AddSingleton(configuration) // As the site registers them.
            .AddAlagaPush(configuration, new HostingEnvironment { EnvironmentName = environment })
            .BuildServiceProvider();
    }

    /// <summary>A service account key file in the Firebase console's format, with a key made for the test.</summary>
    private static string FakeKeyFile()
    {
        using var rsa = RSA.Create(2048);
        var path = Path.Combine(Path.GetTempPath(), $"alaga-push-key-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, JsonSerializer.Serialize(new Dictionary<string, string>
        {
            ["type"] = "service_account",
            ["project_id"] = "alaga-test",
            ["private_key_id"] = "0123456789abcdef",
            ["private_key"] = rsa.ExportPkcs8PrivateKeyPem(),
            ["client_email"] = "firebase-adminsdk@alaga-test.iam.gserviceaccount.com",
            ["client_id"] = "1234567890",
            ["token_uri"] = "https://oauth2.googleapis.com/token",
        }));
        return path;
    }

    [Theory]
    [InlineData("Development", typeof(DevelopmentPushOutbox))]
    [InlineData("Staging", typeof(PushNotConfigured))]
    [InlineData("Production", typeof(PushNotConfigured))]
    public void WithoutAKeyFile_DevelopmentKeepsPushes_AndOtherEnvironmentsSkipThem(string environment, Type expected)
    {
        using var services = Services(environment);

        Assert.IsType(expected, services.GetRequiredService<IPushSender>());
        Assert.NotNull(services.GetRequiredService<TabletPushQueue>());
        Assert.Contains(services.GetServices<IHostedService>(), s => s is TabletPushSender);
        // Those to families' phones need no key file, so they go out everywhere.
        Assert.Contains(services.GetServices<IHostedService>(), s => s is FamilyPushSender);
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Production")]
    public void WithAKeyFile_PushesGoThroughFirebase(string environment)
    {
        var file = FakeKeyFile();
        try
        {
            using var services = Services(environment, file);

            Assert.IsType<FirebasePushSender>(services.GetRequiredService<IPushSender>());
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public void AKeyFileThatIsntThere_StopsTheSiteStarting()
    {
        var missing = Path.Combine(Path.GetTempPath(), $"no-such-key-{Guid.NewGuid():N}.json");

        var failure = Assert.Throws<InvalidOperationException>(() => Services(Environments.Production, missing));

        Assert.Contains(PushSetup.CredentialsFileSetting, failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WithoutAKeyFile_OutsideDevelopment_NothingIsSent()
    {
        var sender = new PushNotConfigured(NullLogger<PushNotConfigured>.Instance);

        Assert.Equal(PushOutcome.NotSent, await sender.SendAsync("some-id", TabletPushing.FamilyMessage));
    }

    [Fact]
    public async Task TheDevelopmentOutbox_KeepsTheNewestFirst_UpToItsCapacity_AndAnswersGoneForUninstalledApps()
    {
        var outbox = new DevelopmentPushOutbox();
        outbox.GoneIds["uninstalled"] = true;

        for (var i = 0; i < DevelopmentPushOutbox.Capacity + 5; i++)
        {
            Assert.Equal(PushOutcome.Sent, await outbox.SendAsync($"id-{i}", TabletPushing.FamilyMessage));
        }
        Assert.Equal(PushOutcome.Gone, await outbox.SendAsync("uninstalled", TabletPushing.FamilyMessage));

        var kept = outbox.Newest();
        Assert.Equal(DevelopmentPushOutbox.Capacity, kept.Count);
        Assert.Equal($"id-{DevelopmentPushOutbox.Capacity + 4}", kept[0].PushId);
        Assert.DoesNotContain(kept, p => p.PushId == "uninstalled");
    }

    [Fact]
    public void TheQueue_KeepsTheNewestWhenFull()
    {
        var queue = new TabletPushQueue();
        var centre = Guid.NewGuid();
        for (var i = 0; i < 1005; i++)
        {
            queue.Enqueue(new CentrePush(Guid.NewGuid(), centre, new PushNote($"{i}", "", "message")));
        }

        Assert.True(queue.Reader.TryRead(out var oldest));
        Assert.Equal("5", oldest.Note.Title);
    }
}
