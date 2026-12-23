using System.Collections.Concurrent;
using System.Threading.Channels;
using Alaga.Data;
using Alaga.Data.Auditing;
using Alaga.Data.Tenancy;
using FirebaseAdmin;
using FirebaseAdmin.Messaging;
using Google.Apis.Auth.OAuth2;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Web.Push;

/// <summary>What a push notification says on the tablet.</summary>
public sealed record PushNote(string Title, string Body, string Kind);

public enum PushOutcome
{
    Sent,

    /// <summary>Firebase no longer knows the push ID: the tablet's is dropped until the app gives a new one.</summary>
    Gone,

    /// <summary>It didn't go this time; nothing to change.</summary>
    NotSent,
}

/// <summary>Sends one push notification to one app tablet (Milestone 1.7, task 6).</summary>
public interface IPushSender
{
    Task<PushOutcome> SendAsync(string pushId, PushNote note, CancellationToken cancellationToken = default);
}

/// <summary>A push the website would have sent, as development keeps it.</summary>
public sealed record SentPush(string PushId, PushNote Note)
{
    public DateTimeOffset SentAtUtc { get; init; } = DateTimeOffset.UtcNow;
}

/// <summary>
/// Development and test pushes: nothing leaves the machine. They are kept in memory and listed at
/// <c>/dev/pushes.json</c>, newest first, as emails are at <c>/dev/outbox</c>.
/// </summary>
public sealed class DevelopmentPushOutbox : IPushSender
{
    public const int Capacity = 200;

    public const string Path = "/dev/pushes.json";

    private readonly ConcurrentQueue<SentPush> pushes = new();

    /// <summary>Push IDs that answer as Firebase does for an app that was uninstalled.</summary>
    public ConcurrentDictionary<string, bool> GoneIds { get; } = new();

    public Task<PushOutcome> SendAsync(string pushId, PushNote note, CancellationToken cancellationToken = default)
    {
        if (GoneIds.ContainsKey(pushId))
        {
            return Task.FromResult(PushOutcome.Gone);
        }
        pushes.Enqueue(new SentPush(pushId, note));
        while (pushes.Count > Capacity && pushes.TryDequeue(out _))
        {
        }
        return Task.FromResult(PushOutcome.Sent);
    }

    public IReadOnlyList<SentPush> Newest() => pushes.Reverse().ToList();
}

/// <summary>Used when no Firebase credentials are set outside development: pushes are skipped, and the tablets still show messages when they load.</summary>
public sealed class PushNotConfigured(ILogger<PushNotConfigured> logger) : IPushSender
{
    private int warned;

    public Task<PushOutcome> SendAsync(string pushId, PushNote note, CancellationToken cancellationToken = default)
    {
        if (Interlocked.Exchange(ref warned, 1) == 0)
        {
            logger.LogWarning("Push notifications are off: {Setting} isn't set", PushSetup.CredentialsFileSetting);
        }
        return Task.FromResult(PushOutcome.NotSent);
    }
}

/// <summary>
/// Sends through Firebase Cloud Messaging with the Firebase Admin SDK, to the app's Firebase
/// installation ID, which Firebase's documentation recommends over registration tokens ("Send a
/// message", checked Dec 5, 2026). The service account key file is the one the Firebase console
/// makes under Settings, Service accounts; only a service account key is accepted.
/// </summary>
public sealed class FirebasePushSender : IPushSender
{
    private readonly FirebaseMessaging messaging;
    private readonly ILogger<FirebasePushSender> logger;

    public FirebasePushSender(string credentialsFile, ILogger<FirebasePushSender> logger)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(credentialsFile);
        this.logger = logger;
        var credential = CredentialFactory.FromFile<ServiceAccountCredential>(credentialsFile).ToGoogleCredential();
        var app = FirebaseApp.GetInstance(nameof(FirebasePushSender))
            ?? FirebaseApp.Create(new AppOptions { Credential = credential }, nameof(FirebasePushSender));
        messaging = FirebaseMessaging.GetMessaging(app);
    }

    public async Task<PushOutcome> SendAsync(string pushId, PushNote note, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(note);
        var message = new Message
        {
            Fid = pushId,
            Notification = new Notification { Title = note.Title, Body = note.Body },
            Data = new Dictionary<string, string> { ["kind"] = note.Kind },
            // High priority, so a tablet in a quiet classroom shows it now rather than in a later batch.
            Android = new AndroidConfig { Priority = Priority.High, TimeToLive = TimeSpan.FromHours(12) },
        };
        try
        {
            await messaging.SendAsync(message, cancellationToken);
            return PushOutcome.Sent;
        }
        catch (FirebaseMessagingException e) when (e.MessagingErrorCode is MessagingErrorCode.Unregistered or MessagingErrorCode.SenderIdMismatch)
        {
            return PushOutcome.Gone;
        }
        catch (FirebaseMessagingException e)
        {
            logger.LogWarning(e, "A push notification didn't go out ({Code})", e.MessagingErrorCode);
            return PushOutcome.NotSent;
        }
    }
}

/// <summary>A centre whose app tablets should hear something.</summary>
public sealed record CentrePush(Guid OrganisationId, Guid CentreId, PushNote Note);

/// <summary>The pushes waiting to go, sent by <see cref="TabletPushSender"/> outside the request that made them.</summary>
public sealed class TabletPushQueue
{
    private readonly Channel<CentrePush> channel = Channel.CreateBounded<CentrePush>(new BoundedChannelOptions(1000)
    {
        FullMode = BoundedChannelFullMode.DropOldest,
        SingleReader = true,
    });

    public void Enqueue(CentrePush push) => channel.Writer.TryWrite(push);

    public ChannelReader<CentrePush> Reader => channel.Reader;
}

/// <summary>
/// Push notifications to a centre's app tablets (Milestone 1.7, task 6). A notification says only
/// that something arrived, never a child's name or what was written: it travels through Google's
/// servers and shows on a screen in the room. The tablet shows the details once unlocked.
/// </summary>
public static class TabletPushing
{
    /// <summary>The name the audit log shows when a tablet's push ID is dropped.</summary>
    public const string ActorName = "Push notifications";

    public static readonly PushNote FamilyMessage = new(
        "New message from a family", "Unlock the tablet to read it.", "message");

    /// <summary>A child is away or late today, or someone else picks them up (gaps in the plan, task 2).</summary>
    public static readonly PushNote FamilyNotice = new(
        "A family told you about today", "Unlock the tablet to see who is away, late or picked up by someone else.", "notice");

    /// <summary>
    /// Sends the note to every tablet at the centre that gave a push ID and isn't revoked. A push
    /// ID Firebase no longer knows is dropped. Returns how many were sent.
    /// </summary>
    public static async Task<int> SendAsync(
        DbContextOptions<AlagaDbContext> options, IPushSender sender, TimeProvider time, CentrePush push, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(sender);
        ArgumentNullException.ThrowIfNull(push);
        await using var db = new AlagaDbContext(
            options, new FixedTenantContext(TenantScope.ForOrganisation(push.OrganisationId)), new FixedAuditActor(null, ActorName), time);
        var tablets = await db.ClassroomTablets
            .Where(t => t.CentreId == push.CentreId && t.RevokedAtUtc == null && t.PushId != null)
            .ToListAsync(cancellationToken);
        var sent = 0;
        foreach (var tablet in tablets)
        {
            switch (await sender.SendAsync(tablet.PushId!, push.Note, cancellationToken))
            {
                case PushOutcome.Sent:
                    sent++;
                    break;
                case PushOutcome.Gone:
                    tablet.PushId = null;
                    tablet.PushIdUpdatedAtUtc = time.GetUtcNow();
                    break;
            }
        }
        await db.SaveChangesAsync(cancellationToken);
        return sent;
    }
}

/// <summary>Sends the queued pushes one at a time, outside the requests that made them.</summary>
public sealed class TabletPushSender(
    TabletPushQueue queue, IServiceScopeFactory scopes, TimeProvider time, ILogger<TabletPushSender> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await foreach (var push in queue.Reader.ReadAllAsync(stoppingToken))
            {
                try
                {
                    await using var scope = scopes.CreateAsyncScope();
                    await TabletPushing.SendAsync(
                        scope.ServiceProvider.GetRequiredService<DbContextOptions<AlagaDbContext>>(),
                        scope.ServiceProvider.GetRequiredService<IPushSender>(), time, push, stoppingToken);
                }
                catch (Exception e) when (!stoppingToken.IsCancellationRequested)
                {
                    logger.LogError(e, "Push notifications to centre {CentreId} couldn't be sent", push.CentreId);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }
}

public static class PushSetup
{
    /// <summary>The path to the Firebase service account key file on the server. Keep the file outside the site's folders.</summary>
    public const string CredentialsFileSetting = "Push:Firebase:CredentialsFile";

    /// <summary>
    /// Chooses how pushes go. With a key file set, through Firebase in any environment; without one,
    /// development keeps them at /dev/pushes.json and other environments skip them.
    /// </summary>
    public static IServiceCollection AddAlagaPush(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        services.AddSingleton<TabletPushQueue>();
        services.AddHostedService<TabletPushSender>();
        AddFamilyPush(services);
        var file = configuration[CredentialsFileSetting];
        if (!string.IsNullOrWhiteSpace(file))
        {
            if (!File.Exists(file))
            {
                throw new InvalidOperationException($"{CredentialsFileSetting} names a file that doesn't exist: {file}");
            }
            services.AddSingleton<IPushSender>(provider => new FirebasePushSender(file, provider.GetRequiredService<ILogger<FirebasePushSender>>()));
        }
        else if (environment.IsDevelopment())
        {
            services.AddSingleton<DevelopmentPushOutbox>();
            services.AddSingleton<IPushSender>(provider => provider.GetRequiredService<DevelopmentPushOutbox>());
        }
        else
        {
            services.AddSingleton<IPushSender, PushNotConfigured>();
        }
        return services;
    }

    /// <summary>
    /// Notifications to families need nothing set up: the site makes its own key, and each browser says where
    /// its own notifications go. So they really go out from development too, to browsers turned on there.
    /// </summary>
    private static void AddFamilyPush(IServiceCollection services)
    {
        services.AddSingleton<FamilyPushQueue>();
        services.AddHostedService<FamilyPushSender>();
        services.AddSingleton<WebPushKeys>();
        services.AddHttpClient<IWebPushSender, WebPushSender>()
            // The address came from a browser: only it is called, never where it might send us on to.
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false })
            // Nor does the log keep it: it stands for one person's phone.
            .RemoveAllLoggers();
    }

    /// <summary>Maps <c>/dev/pushes.json</c>. Call only in development.</summary>
    public static IEndpointRouteBuilder MapDevelopmentPushes(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet(DevelopmentPushOutbox.Path, (DevelopmentPushOutbox outbox) => TypedResults.Ok(outbox.Newest()));
        return endpoints;
    }
}
