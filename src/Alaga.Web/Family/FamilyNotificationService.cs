using System.Security.Cryptography;
using System.Text;
using Alaga.Data;
using Alaga.Data.Auditing;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Ratios;
using Alaga.Ratios.Localization;
using Alaga.Web.Identity;
using Alaga.Web.Localization;
using Alaga.Web.Push;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Web.Family;

/// <summary>A phone or browser on which the signed-in parent gets notifications.</summary>
/// <param name="Since">The day they turned them on, at their child's centre.</param>
/// <param name="IsThisOne">It is the one they are looking at now.</param>
public sealed record MyDevice(Guid Id, string Name, DateOnly Since, bool IsThisOne);

/// <summary>What a browser gave the page when its owner allowed notifications.</summary>
/// <param name="UserAgent">What the browser says it is, for the name in the list.</param>
/// <param name="Touch">The screen takes several fingers (<see cref="DeviceNames.From"/>).</param>
/// <param name="Site">Where the browser has Alaga open.</param>
/// <param name="ExtraHost">A push service that is fine besides the known ones: development's own stand-in.</param>
public sealed record BrowserPush(string? Address, string? PublicKey, string? Secret, string? UserAgent, bool Touch, string Site, string? ExtraHost = null);

/// <summary>What came of turning notifications on.</summary>
/// <param name="Key">What the browser keeps, to know itself in the list; null when it didn't work.</param>
/// <param name="First">What became of the first notification, which shows that they arrive.</param>
public sealed record TurnedOn(string? Problem, string? Key, PushOutcome First);

/// <summary>
/// Where a parent gets notifications (gaps in the plan, task 4): they turn them on in each browser or
/// phone themselves, in the organisation they are signed in to, and off again from any of them. Signing out
/// turns them off in that browser, because somebody else may use it next.
/// </summary>
public sealed class FamilyNotificationService(
    IDbContextFactory<AlagaDbContext> dbFactory, DbContextOptions<AlagaDbContext> options, CurrentUser currentUser, FamilyService family,
    WebPushKeys keys, IWebPushSender sender, TimeProvider time)
{
    public const string Path = "/app/family/email";

    /// <summary>How long turning them on waits for the first one to go out.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    /// <summary>The site's key, which the page gives the browser.</summary>
    public async Task<string> PublicKeyAsync(CancellationToken cancellationToken = default) =>
        (await keys.IdentityAsync(cancellationToken)).PublicKey;

    /// <summary>Which of a person's phones and browsers one is, for its cookie: a hash of its push address.</summary>
    public static string KeyOf(byte[] address) => Convert.ToHexStringLower(SHA256.HashData(address))[..32];

    /// <summary>The signed-in parent's phones and browsers in this organisation, the one they are looking at first.</summary>
    /// <param name="thisOne">What this browser kept (<see cref="KeyOf"/>), or null.</param>
    public async Task<IReadOnlyList<MyDevice>> MineAsync(string? thisOne, CancellationToken cancellationToken = default)
    {
        if (Me() is not { } me)
        {
            return [];
        }
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var devices = await db.NotificationDevices.AsNoTracking()
            .Where(d => d.UserId == me)
            .OrderByDescending(d => d.TurnedOnAtUtc)
            .ToListAsync(cancellationToken);
        if (devices.Count == 0)
        {
            return [];
        }
        var zone = await db.ChildContacts.Where(l => l.Contact.UserId == me).Select(l => l.Child.Centre.TimeZoneId).FirstOrDefaultAsync(cancellationToken);
        return devices
            .Select(d => new MyDevice(d.Id, d.Name, CentreTime.DayAt(d.TurnedOnAtUtc, zone ?? "America/Toronto"), KeyOf(d.Address) == thisOne))
            .OrderByDescending(d => d.IsThisOne)
            .ToList();
    }

    /// <summary>Turns notifications on in the browser that gave its address, and sends the first one there.</summary>
    /// <param name="before">What this browser kept from the last time, or null.</param>
    public async Task<TurnedOn> TurnOnAsync(BrowserPush browser, string? before, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(browser);
        if (Me() is not { } me || AlagaClaims.OrganisationIdOf(currentUser.User) is not { } organisationId)
        {
            return new TurnedOn(Words.Of(FamilyEmailSettingsService.NotAGuardian), null, PushOutcome.NotSent);
        }
        if (WebPushTarget.Read(browser.Address, browser.PublicKey, browser.Secret, browser.ExtraHost) is not { } target)
        {
            return new TurnedOn(Words.Of("Alaga can't send notifications to this browser. Try another one."), null, PushOutcome.NotSent);
        }

        var address = Encoding.ASCII.GetBytes(target.Address.AbsoluteUri);
        try
        {
            await StoreAsync(target, address, browser, before, me, organisationId, cancellationToken);
        }
        catch (DbUpdateException e) when (e is DbUpdateConcurrencyException || SqlErrors.NumberOf(e) is 2601 or 2627)
        {
            // One of the rows changed at the same moment: its push service said that it is gone, or this is a
            // second press. As things stand now, it works.
            await StoreAsync(target, address, browser, before, me, organisationId, cancellationToken);
        }
        await DropForOthersAsync(address, me, organisationId, cancellationToken);

        var first = await SendFirstAsync(target, browser.Site, cancellationToken);
        if (first == PushOutcome.Gone)
        {
            // The browser gave an address that its push service has dropped: it has to make a new one.
            await RemoveAsync(d => KeyOf(d.Address) == KeyOf(address), cancellationToken);
        }
        return new TurnedOn(null, KeyOf(address), first);
    }

    private async Task StoreAsync(
        WebPushTarget target, byte[] address, BrowserPush browser, string? before, Guid me, Guid organisationId, CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var known = await db.NotificationDevices.Where(d => d.UserId == me || d.Address == address).ToListAsync(cancellationToken);
        var device = known.SingleOrDefault(d => d.UserId == me && d.Address.AsSpan().SequenceEqual(address));
        // Whoever used this browser before gets nothing here any more, nor does the address it had before.
        var former = known.Where(d => d != device && (d.UserId != me || KeyOf(d.Address) == before)).ToList();
        var oldest = known.Except(former).Where(d => d != device).OrderByDescending(d => d.TurnedOnAtUtc).Skip(NotificationDevice.MaxPerPerson - 1);
        db.NotificationDevices.RemoveRange([.. former, .. oldest]);
        if (device is null)
        {
            device = new NotificationDevice
            {
                Id = Guid.NewGuid(), OrganisationId = organisationId, UserId = me, Name = "", Site = "", Address = address, PublicKey = [], Secret = [],
            };
            db.NotificationDevices.Add(device);
        }
        (device.Name, device.Site) = (DeviceNames.From(browser.UserAgent, browser.Touch), browser.Site);
        (device.PublicKey, device.Secret, device.TurnedOnAtUtc) = (target.PublicKey, target.Secret, target.SinceUtc);
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>Turns notifications off on one of the signed-in parent's phones or browsers.</summary>
    public Task TurnOffAsync(Guid deviceId, CancellationToken cancellationToken = default) => RemoveAsync(d => d.Id == deviceId, cancellationToken);

    private async Task RemoveAsync(Func<NotificationDevice, bool> which, CancellationToken cancellationToken)
    {
        if (Me() is not { } me)
        {
            return;
        }
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        db.NotificationDevices.RemoveRange((await db.NotificationDevices.Where(d => d.UserId == me).ToListAsync(cancellationToken)).Where(which));
        await SaveRemovalAsync(db, cancellationToken);
    }

    /// <summary>
    /// The person signs out in a browser: it gets no more notifications, in none of their organisations.
    /// </summary>
    /// <param name="thisOne">What this browser kept (<see cref="KeyOf"/>).</param>
    public async Task SignedOutAsync(string thisOne, CancellationToken cancellationToken = default)
    {
        if (AlagaClaims.UserIdOf(currentUser.User) is not { } me)
        {
            return;
        }
        List<NotificationDevice> theirs;
        await using (var system = Context(TenantScope.System, FixedAuditActor.System))
        {
            theirs = (await system.NotificationDevices.AsNoTracking().Where(d => d.UserId == me).ToListAsync(cancellationToken))
                .Where(d => KeyOf(d.Address) == thisOne)
                .ToList();
        }
        await RemoveInEachAsync(theirs, new SignedInAuditActor(currentUser), cancellationToken);
    }

    /// <summary>
    /// A browser belongs to whoever turned notifications on there last: somebody else who did so before,
    /// in another organisation, gets none there any more.
    /// </summary>
    private async Task DropForOthersAsync(byte[] address, Guid me, Guid organisationId, CancellationToken cancellationToken)
    {
        List<NotificationDevice> others;
        await using (var system = Context(TenantScope.System, FixedAuditActor.System))
        {
            others = await system.NotificationDevices.AsNoTracking()
                .Where(d => d.Address == address && d.UserId != me && d.OrganisationId != organisationId)
                .ToListAsync(cancellationToken);
        }
        // Not named as this parent: the other organisation doesn't know them.
        await RemoveInEachAsync(others, new FixedAuditActor(null, FamilyPushing.ActorName), cancellationToken);
    }

    private async Task RemoveInEachAsync(IReadOnlyCollection<NotificationDevice> devices, IAuditActor actor, CancellationToken cancellationToken)
    {
        foreach (var organisation in devices.GroupBy(d => d.OrganisationId))
        {
            var ids = organisation.Select(d => d.Id).ToList();
            await using var db = Context(TenantScope.ForOrganisation(organisation.Key), actor);
            db.NotificationDevices.RemoveRange(await db.NotificationDevices.Where(d => ids.Contains(d.Id)).ToListAsync(cancellationToken));
            await SaveRemovalAsync(db, cancellationToken);
        }
    }

    private static async Task SaveRemovalAsync(AlagaDbContext db, CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Gone already: a second tap, or its push service said so a moment ago.
        }
    }

    private async Task<PushOutcome> SendFirstAsync(WebPushTarget target, string site, CancellationToken cancellationToken)
    {
        var note = new FamilyNote(
            Words.Of("Notifications are on"), Words.Of("This is how Alaga tells you that there is something new from your child's centre."), Path, "first");
        using var patience = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        patience.CancelAfter(Patience);
        try
        {
            return await sender.SendAsync(
                new WebPush(target, note.ToPushMessage(site, Languages.Current), WebPushUrgency.High, TimeSpan.FromMinutes(5)), patience.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return PushOutcome.NotSent;
        }
    }

    /// <summary>The signed-in parent's account, or null for anyone else.</summary>
    private Guid? Me() => family.IsParent() ? AlagaClaims.UserIdOf(currentUser.User) : null;

    private AlagaDbContext Context(TenantScope scope, IAuditActor actor) => new(options, new FixedTenantContext(scope), actor, time);
}

/// <summary>
/// The cookie by which a browser knows itself in the list of a parent's phones and browsers. It holds no
/// secret, and nobody reaches another person's list with it: it only picks from the signed-in person's own.
/// </summary>
public static class NotificationCookie
{
    public const string Name = ".Alaga.Notifications";

    /// <summary>As long as browsers keep any cookie. My children, which a parent opens most, renews it.</summary>
    private static readonly TimeSpan Lasts = TimeSpan.FromDays(400);

    public static string? Read(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.Request.Cookies[Name] is { Length: 32 } key && key.All(char.IsAsciiHexDigitLower) ? key : null;
    }

    public static void Write(HttpContext context, string key)
    {
        ArgumentNullException.ThrowIfNull(context);
        context.Response.Cookies.Append(Name, key, new CookieOptions
        {
            HttpOnly = true, Secure = true, SameSite = SameSiteMode.Lax, IsEssential = true, MaxAge = Lasts,
        });
    }

    public static void Forget(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        context.Response.Cookies.Delete(Name);
    }
}
