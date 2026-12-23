using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading.Channels;
using Alaga.Data;
using Alaga.Data.Auditing;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Ratios.Localization;
using Alaga.Web.Email;
using Alaga.Web.Localization;
using Alaga.Web.Reports;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Web.Push;

/// <summary>What a notification says on a parent's phone or computer (gaps in the plan, task 4).</summary>
/// <param name="Title">Whom it is from: the centre.</param>
/// <param name="Text">What is new, and about whom. Never what somebody wrote in a message or a report: it shows on a locked phone.</param>
/// <param name="Path">The page it opens.</param>
/// <param name="Tag">A later one with the same tag takes the place of the one before, if it is still there.</param>
public sealed record FamilyNote(string Title, string Text, string Path, string Tag)
{
    private static readonly JsonSerializerOptions Plain = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>
    /// As the browser gets it: a "declarative push message" (W3C, Push API, section 3.3), which Safari shows
    /// by itself. The others hand it to push-worker.js, which shows the same.
    /// </summary>
    /// <param name="site">Where the browser has Alaga open.</param>
    public byte[] ToPushMessage(string site, string language)
    {
        var home = new Uri(site);
        return JsonSerializer.SerializeToUtf8Bytes(new
        {
            web_push = 8030,
            notification = new
            {
                title = Title,
                body = Text,
                navigate = new Uri(home, Path).AbsoluteUri,
                lang = language,
                tag = Tag,
                // One that takes another's place is news too.
                renotify = true,
                icon = new Uri(home, "icons/icon-192.png").AbsoluteUri,
                badge = new Uri(home, "icons/badge-96.png").AbsoluteUri,
            },
        }, Plain);
    }
}

/// <summary>Something new for a child's family, on its way to their phones.</summary>
/// <param name="ChildIds">Whose guardians hear of it: those the emails go to (<see cref="ReportSending"/>).</param>
/// <param name="ContactId">The one person it is for instead, when it isn't about a child's day: an invoice's payer, say.</param>
/// <param name="Note">What it says, put into words once for each language.</param>
public sealed record FamilyPush(Guid OrganisationId, FamilyNews Kind, IReadOnlyCollection<Guid> ChildIds, Guid? ContactId, Func<FamilyNote> Note)
{
    public static FamilyPush About(Guid organisationId, FamilyNews kind, Guid childId, Func<FamilyNote> note) =>
        new(organisationId, kind, [childId], null, note);

    public static FamilyPush About(Guid organisationId, FamilyNews kind, IReadOnlyCollection<Guid> childIds, Func<FamilyNote> note) =>
        new(organisationId, kind, childIds, null, note);

    public static FamilyPush For(Guid organisationId, FamilyNews kind, Guid contactId, Func<FamilyNote> note) =>
        new(organisationId, kind, [], contactId, note);
}

/// <summary>
/// The notifications waiting to go to families, sent by <see cref="FamilyPushSender"/> outside the request
/// that made them. They are kept in memory: what is new is on the family's page and in their email as well.
/// </summary>
public sealed class FamilyPushQueue
{
    /// <summary>A large organisation's reports at the end of a day, several times over.</summary>
    private const int Capacity = 10_000;

    private readonly Channel<FamilyPush> channel = Channel.CreateBounded<FamilyPush>(new BoundedChannelOptions(Capacity)
    {
        FullMode = BoundedChannelFullMode.DropOldest,
    });

    public void Enqueue(FamilyPush push) => channel.Writer.TryWrite(push);

    public ChannelReader<FamilyPush> Reader => channel.Reader;
}

/// <summary>
/// Notifications on families' phones and computers (gaps in the plan, task 4). They go where the parent
/// turned them on (<see cref="NotificationDevice"/>), in the parent's language, and each kind can be turned
/// off, apart from its email. What the centre needs the family to know always comes, as with emails.
/// </summary>
public static class FamilyPushing
{
    /// <summary>The name the audit log shows when a phone or browser that takes no more notifications comes off the list.</summary>
    public const string ActorName = "Notifications to families";

    /// <summary>How long a push service keeps one for a phone that is off: over a weekend.</summary>
    public static readonly TimeSpan KeepFor = TimeSpan.FromDays(3);

    /// <summary>How many go out side by side, so a centre's announcement takes seconds.</summary>
    private const int AtOnce = 8;

    /// <summary>Sends one to everyone it is for. Returns how many phones and browsers it went to.</summary>
    /// <param name="linkBase">The app's address for the link in an email, or null to leave the link out.</param>
    public static async Task<int> SendAsync(
        DbContextOptions<AlagaDbContext> options, IWebPushSender sender, IEmailSender email, string? linkBase, TimeProvider time,
        ILogger logger, FamilyPush push, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(sender);
        ArgumentNullException.ThrowIfNull(push);
        await using var db = new AlagaDbContext(
            options, new FixedTenantContext(TenantScope.ForOrganisation(push.OrganisationId)), new FixedAuditActor(null, ActorName), time);
        var people = WhoHears(db.Contacts, push);
        var devices = await db.NotificationDevices.Include(d => d.User)
            .Where(d => people.Any(c => c.UserId == d.UserId)
                && db.RoleAssignments.Any(r => r.UserId == d.UserId && r.Role == Role.Parent))
            .ToListAsync(cancellationToken);
        if (devices.Count == 0)
        {
            return 0;
        }

        var notes = devices.Select(d => Languages.Normalize(d.User.Language)).Distinct().ToDictionary(l => l, l => Languages.In(l, push.Note));
        var urgency = UrgencyOf(push.Kind);
        var outcomes = new PushOutcome[devices.Count];
        await Parallel.ForEachAsync(
            Enumerable.Range(0, devices.Count),
            new ParallelOptions { MaxDegreeOfParallelism = AtOnce, CancellationToken = cancellationToken },
            async (i, token) =>
            {
                var language = Languages.Normalize(devices[i].User.Language);
                outcomes[i] = await sender.SendAsync(
                    new WebPush(TargetOf(devices[i]), notes[language].ToPushMessage(devices[i].Site, language), urgency, KeepFor), token);
            });

        foreach (var gone in devices.Where((_, i) => outcomes[i] == PushOutcome.Gone))
        {
            await DropAsync(db, gone, email, linkBase, logger, cancellationToken);
        }
        return outcomes.Count(o => o == PushOutcome.Sent);
    }

    /// <summary>
    /// The contacts it is for: a guardian of the child who may see the child's records on their own page
    /// (not marked "may not pick up"), as with emails, and who didn't turn off notifications of this kind.
    /// </summary>
    private static IQueryable<Contact> WhoHears(IQueryable<Contact> contacts, FamilyPush push)
    {
        contacts = push.ContactId is { } contactId
            ? contacts.Where(c => c.Id == contactId)
            : contacts.Where(c => c.Children.Any(l => push.ChildIds.Contains(l.ChildId) && l.IsGuardian && l.Pickup != PickupPermission.MayNotPickUp));
        return push.Kind switch
        {
            FamilyNews.DailyReport => contacts.Where(c => !c.ReportNotificationsOff),
            FamilyNews.Message => contacts.Where(c => !c.MessageNotificationsOff),
            FamilyNews.Announcement => contacts.Where(c => !c.AnnouncementNotificationsOff),
            FamilyNews.Photos => contacts.Where(c => !c.PhotoNotificationsOff),
            _ => contacts,
        };
    }

    /// <summary>What somebody waits for, or has to act on, wakes a phone that saves its battery. The rest may come when it wakes by itself.</summary>
    private static WebPushUrgency UrgencyOf(FamilyNews kind) => kind switch
    {
        FamilyNews.Message or FamilyNews.Incident or FamilyNews.SupplyAlert or FamilyNews.Pickup or FamilyNews.Outing
            or FamilyNews.IndividualPlan or FamilyNews.Closing or FamilyNews.Concern => WebPushUrgency.High,
        _ => WebPushUrgency.Normal,
    };

    public static WebPushTarget TargetOf(NotificationDevice device)
    {
        ArgumentNullException.ThrowIfNull(device);
        return new WebPushTarget(new Uri(Encoding.ASCII.GetString(device.Address)), device.PublicKey, device.Secret) { SinceUtc = device.TurnedOnAtUtc };
    }

    /// <summary>
    /// Takes a phone or browser off the list that takes no more notifications. A parent who turned emails off
    /// because they get notifications would hear nothing any more, so they get an email that says so.
    /// </summary>
    private static async Task DropAsync(
        AlagaDbContext db, NotificationDevice gone, IEmailSender email, string? linkBase, ILogger logger, CancellationToken cancellationToken)
    {
        db.NotificationDevices.Remove(gone);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Turned off by the parent, or dropped by another notification, at the same moment.
            db.Entry(gone).State = EntityState.Detached;
            return;
        }
        if (string.IsNullOrWhiteSpace(gone.User.Email)
            || await db.NotificationDevices.AnyAsync(d => d.UserId == gone.UserId, cancellationToken))
        {
            return;
        }
        var missed = OnlyByNotification(await db.Contacts.AsNoTracking().Where(c => c.UserId == gone.UserId).ToListAsync(cancellationToken));
        if (missed.Count == 0)
        {
            return;
        }
        var link = string.IsNullOrWhiteSpace(linkBase) ? null : linkBase.TrimEnd('/') + Family.FamilyNotificationService.Path;
        try
        {
            await email.SendAsync(Languages.In(gone.User.Language, () => StoppedEmail(gone.User.Email, gone.Name, missed, link)), cancellationToken);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogWarning(e, "The email that notifications stopped didn't go out");
        }
    }

    /// <summary>What a parent hears about only by notification, because they turned the emails off.</summary>
    private static List<FamilyNews> OnlyByNotification(IReadOnlyCollection<Contact> contacts)
    {
        var kinds = new List<FamilyNews>();
        void Add(FamilyNews kind, Func<Contact, bool> onlyByNotification)
        {
            if (contacts.Any(onlyByNotification))
            {
                kinds.Add(kind);
            }
        }
        Add(FamilyNews.DailyReport, c => c.ReportEmailsOff && !c.ReportNotificationsOff);
        Add(FamilyNews.Message, c => c.MessageEmailsOff && !c.MessageNotificationsOff);
        Add(FamilyNews.Announcement, c => c.AnnouncementEmailsOff && !c.AnnouncementNotificationsOff);
        Add(FamilyNews.Photos, c => c.PhotoEmailsOff && !c.PhotoNotificationsOff);
        return kinds;
    }

    /// <summary>The email to a parent whose last phone or browser takes no more notifications.</summary>
    /// <param name="missed">What they don't hear about any more.</param>
    public static EmailMessage StoppedEmail(string to, string deviceName, IReadOnlyList<FamilyNews> missed, string? link)
    {
        var device = DeviceNames.InWords(deviceName);
        return new EmailMessage(to, Words.Of("Alaga's notifications stopped: {0}", device), string.Join("\n",
            Words.Of("Alaga's notifications don't reach you any more on this device: {0}. That happens when they are turned off in its settings, or when the app or the browser is removed.", device),
            "",
            Words.Of("You turned these emails off, so you don't hear about them any more: {0}.", string.Join(", ", missed.Select(InAList))),
            "",
            link is null
                ? Words.Of("To turn notifications or the emails on again, open Alaga and choose Emails and notifications under My children.")
                : Words.Of("Turn notifications or the emails on again in Alaga:")), link);
    }

    private static string InAList(FamilyNews kind) => kind switch
    {
        FamilyNews.DailyReport => Words.Of("[in a list] daily reports"),
        FamilyNews.Message => Words.Of("[in a list] replies from the centre"),
        FamilyNews.Announcement => Words.Of("[in a list] announcements"),
        _ => Words.Of("[in a list] new photos"),
    };
}

/// <summary>Sends the queued notifications outside the requests that made them, several side by side so that a slow one holds up no other.</summary>
public sealed class FamilyPushSender(
    FamilyPushQueue queue, IServiceScopeFactory scopes, TimeProvider time, IConfiguration configuration, ILogger<FamilyPushSender> logger) : BackgroundService
{
    private const int AtOnce = 8;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Parallel.ForEachAsync(
                queue.Reader.ReadAllAsync(stoppingToken),
                new ParallelOptions { MaxDegreeOfParallelism = AtOnce, CancellationToken = stoppingToken },
                async (push, token) =>
                {
                    try
                    {
                        await using var scope = scopes.CreateAsyncScope();
                        await FamilyPushing.SendAsync(
                            scope.ServiceProvider.GetRequiredService<DbContextOptions<AlagaDbContext>>(),
                            scope.ServiceProvider.GetRequiredService<IWebPushSender>(),
                            scope.ServiceProvider.GetRequiredService<IEmailSender>(),
                            configuration[ScheduledReportSender.PublicBaseUrlSetting], time, logger, push, token);
                    }
                    catch (Exception e) when (!token.IsCancellationRequested)
                    {
                        logger.LogError(e, "Notifications to families in organisation {OrganisationId} couldn't be sent", push.OrganisationId);
                    }
                });
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }
}
