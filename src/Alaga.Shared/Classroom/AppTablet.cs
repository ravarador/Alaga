using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Alaga.Data.Entities;
using Alaga.Ratios;
using Alaga.Ratios.Localization;
using Microsoft.AspNetCore.Identity;

namespace Alaga.Shared.Classroom;

/// <summary>Checks a PIN against a hash the server made.</summary>
public interface IPinVerifier
{
    bool Verify(string pinHash, string pin);
}

/// <summary>
/// Identity's <see cref="PasswordHasher{TUser}"/>, which the server hashes PINs with
/// (<c>TabletService</c>). The hasher reads the hash's settings from the hash itself, so a PIN set
/// under other settings still checks (a unit test holds this).
/// </summary>
public sealed class IdentityPinVerifier : IPinVerifier
{
    private static readonly PasswordHasher<KeptPin> Hasher = new();
    private static readonly KeptPin Nobody = new(Guid.Empty, "", "", []);

    public bool Verify(string pinHash, string pin) =>
        Hasher.VerifyHashedPassword(Nobody, pinHash, pin) != PasswordVerificationResult.Failed;
}

public enum OfflineUnlockOutcome
{
    Unlocked,
    WrongPin,
    LockedOut,
    UnknownStaff,
    Expired,
}

/// <summary>What an offline PIN check found, and the try to record, if any.</summary>
public sealed record OfflineCheck(OfflineUnlockOutcome Outcome, string? Message, LocalTry? Try);

/// <summary>
/// Unlocking a tablet with no connection (Milestone 1.7, task 5; docs/design/phase-1-spike.md,
/// section 5, points 3 and 4): the PIN is checked against the hash kept on the tablet, with the same
/// lockout as online, counting the tries the server knew of and those made since on the tablet.
/// What is kept expires 24 hours after the server gave it.
/// </summary>
public static class OfflineUnlock
{
    /// <summary>How long the tablet's PINs (and so its day) can be used with no connection: the spike's 24 hours.</summary>
    public static readonly TimeSpan KeptFor = TimeSpan.FromHours(24);

    /// <summary>How far the tablet's clock may be behind the time the server gave the PINs.</summary>
    public static readonly TimeSpan ClockAllowance = TimeSpan.FromMinutes(5);

    public const string WrongPin = "That PIN isn't right. Try again.";

    public const string ChooseYourName = "Choose your name from the list.";

    public static string LockedOut =>
        Words.Of("Too many wrong PINs. You can't unlock this tablet for {0:0} minutes.", PinRules.LockoutLength.TotalMinutes);

    public const string Expired =
        "This tablet has had no connection for more than 24 hours, so it can't be unlocked offline. Connect it to the internet.";

    /// <summary>
    /// Whether the kept PINs can no longer be used: more than <see cref="KeptFor"/> old, or given
    /// "later" than the tablet's clock says it is now, which means the clock was moved back.
    /// </summary>
    public static bool HasExpired(KeptPins pins, DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(pins);
        return nowUtc - pins.IssuedAtUtc > KeptFor || pins.IssuedAtUtc - nowUtc > ClockAllowance;
    }

    /// <summary>One person's tries as the lockout counts them on the tablet.</summary>
    public static IEnumerable<PinTry> TriesOf(KeptPin pin, IEnumerable<LocalTry> unsent)
    {
        ArgumentNullException.ThrowIfNull(pin);
        ArgumentNullException.ThrowIfNull(unsent);
        return pin.Tries.Concat(unsent.Where(t => t.StaffMemberId == pin.Id).Select(t => new PinTry(t.Outcome, t.OccurredAtUtc, Offline: true)));
    }

    public static OfflineCheck Check(
        KeptPins pins, IReadOnlyList<LocalTry> unsent, Guid staffMemberId, string? pin, DateTimeOffset nowUtc, IPinVerifier verifier)
    {
        ArgumentNullException.ThrowIfNull(pins);
        ArgumentNullException.ThrowIfNull(unsent);
        ArgumentNullException.ThrowIfNull(verifier);
        if (HasExpired(pins, nowUtc))
        {
            return new(OfflineUnlockOutcome.Expired, Words.Of(Expired), null);
        }
        if (pins.Staff.FirstOrDefault(s => s.Id == staffMemberId) is not { } kept)
        {
            return new(OfflineUnlockOutcome.UnknownStaff, Words.Of(ChooseYourName), null);
        }
        LocalTry Try(TabletUnlockOutcome outcome) => new(Guid.NewGuid(), staffMemberId, outcome, nowUtc);

        // The tablet checked any unlock it made itself, so here an offline unlock ends a run.
        var tries = TriesOf(kept, unsent).ToList();
        if (PinRules.LockedUntil(tries, nowUtc, offlineUnlocksCount: true) is not null)
        {
            return new(OfflineUnlockOutcome.LockedOut, LockedOut, Try(TabletUnlockOutcome.WhileLockedOut));
        }
        if (pin is not null && PinRules.CheckPin(pin) is null && verifier.Verify(kept.PinHash, pin))
        {
            return new(OfflineUnlockOutcome.Unlocked, null, Try(TabletUnlockOutcome.Unlocked));
        }
        var wrong = Try(TabletUnlockOutcome.WrongPin);
        var nowLocked = PinRules.LockedUntil([.. tries, new PinTry(wrong.Outcome, nowUtc, Offline: true)], nowUtc, offlineUnlocksCount: true) is not null;
        return new(nowLocked ? OfflineUnlockOutcome.LockedOut : OfflineUnlockOutcome.WrongPin, nowLocked ? LockedOut : Words.Of(WrongPin), wrong);
    }
}

public enum LockScreenState
{
    /// <summary>The server answered: everyone who can unlock the tablet now.</summary>
    Online,

    /// <summary>No connection: the people whose PINs the tablet kept, checked on the tablet.</summary>
    Offline,

    /// <summary>No connection, and nothing kept that can be used.</summary>
    Unavailable,

    /// <summary>The server doesn't know the tablet, or it was revoked: what it kept is forgotten.</summary>
    Gone,
}

public sealed record LockScreenPerson(Guid Id, string Name);

/// <summary>What the app's lock screen shows.</summary>
/// <param name="ParentsCheckIn">Whether the centre's parents check their children in and out themselves, with a code on this tablet (gaps in the plan, task 3).</param>
public sealed record LockScreen(
    LockScreenState State, string? CentreName, string? TabletName, IReadOnlyList<LockScreenPerson> Staff, string? Message, bool ParentsCheckIn = false);

/// <summary>The answer to a PIN.</summary>
/// <param name="Offline">Checked on the tablet with no connection.</param>
/// <param name="Gone">The server doesn't know the tablet any more: it needs registering again.</param>
public sealed record UnlockAnswer(bool Unlocked, bool Offline, string? Message, bool Gone = false);

/// <summary>
/// The app's classroom tablet (Milestone 1.7, tasks 4 and 5; docs/design/app-sign-in.md): its lock
/// screen, its PIN unlock and the session the classroom calls use. Online, it asks the website;
/// with no connection, it unlocks against the PINs kept on the tablet, keeps each try, and sends the
/// tries when the connection returns. An offline session has no token: the PIN is held in memory
/// only, and the first call that needs the server unlocks online with it. Every refresh while
/// online keeps a fresh copy of the PINs; a tablet the server no longer knows forgets them.
/// </summary>
public sealed class AppTablet : ApiClassroomStore.ISession
{
    /// <summary>How old the kept PINs may get while online before a loaded day refreshes them.</summary>
    public static readonly TimeSpan RefreshPinsEvery = TimeSpan.FromMinutes(10);

    public const string NothingKept =
        "No connection, and this tablet has no PINs kept for unlocking offline. Connect it to the internet.";

    public const string OfflineNotice = "No connection: your PIN is checked on this tablet.";

    private readonly HttpClient http;
    private readonly string deviceCredential;
    private readonly IClassroomDeviceCopy copy;
    private readonly TimeProvider time;
    private readonly IPinVerifier verifier;
    private readonly SemaphoreSlim keeping = new(1, 1);
    private (string? Centre, string? Tablet) names;
    private Guid? staffMemberId;
    private string? token;
    private string? offlinePin;

    public AppTablet(HttpClient http, string deviceCredential, IClassroomDeviceCopy copy, TimeProvider time, IPinVerifier? verifier = null)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentException.ThrowIfNullOrEmpty(deviceCredential);
        ArgumentNullException.ThrowIfNull(copy);
        ArgumentNullException.ThrowIfNull(time);
        this.http = http;
        this.deviceCredential = deviceCredential;
        this.copy = copy;
        this.time = time;
        this.verifier = verifier ?? new IdentityPinVerifier();
    }

    /// <summary>Who unlocked the tablet, or null when it is locked.</summary>
    public Guid? UnlockedBy => staffMemberId;

    /// <summary>Unlocked with no connection, and not yet unlocked online since.</summary>
    public bool IsOfflineSession => staffMemberId is not null && token is null;

    private sealed record TabletAnswer(string CentreName, string TabletName, IReadOnlyList<StaffAnswer> Staff, bool ParentsCheckIn = false);

    private sealed record StaffAnswer(Guid Id, string Name);

    private sealed record UnlockRequest(Guid StaffMemberId, string? Pin);

    private sealed record TokenAnswer(string AccessToken);

    private sealed record PinsAnswer(DateTimeOffset IssuedAtUtc, IReadOnlyList<KeptPin> Staff);

    private sealed record Problem(string Message);

    public async Task<LockScreen> LockScreenAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            using var response = await SendAsync(HttpMethod.Get, "/tablet", null, null, cancellationToken);
            if (response.StatusCode == HttpStatusCode.Unauthorized)
            {
                return await GoneAsync(await MessageOfAsync(response, cancellationToken), cancellationToken);
            }
            response.EnsureSuccessStatusCode();
            var answer = (await response.Content.ReadFromJsonAsync<TabletAnswer>(cancellationToken))!;
            names = (answer.CentreName, answer.TabletName);
            // Online: a good moment to send tries made offline.
            await QuietlyAsync(() => SendTriesAsync(cancellationToken));
            return new LockScreen(LockScreenState.Online, answer.CentreName, answer.TabletName,
                answer.Staff.Select(s => new LockScreenPerson(s.Id, s.Name)).ToList(), null, answer.ParentsCheckIn);
        }
        catch (Exception e) when (IsConnectionProblem(e, cancellationToken))
        {
            var pins = (await copy.ReadAsync(cancellationToken)).Pins;
            if (pins is null)
            {
                return new LockScreen(LockScreenState.Unavailable, null, null, [], Words.Of(NothingKept));
            }
            if (OfflineUnlock.HasExpired(pins, time.GetUtcNow()))
            {
                await copy.ForgetAsync(cancellationToken);
                return new LockScreen(LockScreenState.Unavailable, pins.CentreName, pins.TabletName, [], Words.Of(OfflineUnlock.Expired));
            }
            return new LockScreen(LockScreenState.Offline, pins.CentreName, pins.TabletName,
                pins.Staff.Select(s => new LockScreenPerson(s.Id, s.FullName)).OrderBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase).ToList(),
                Words.Of(OfflineNotice));
        }
    }

    /// <summary>
    /// The code parents scan now (gaps in the plan, task 3), or null when the centre doesn't use one or
    /// doesn't know this tablet any more. It needs no unlocked session. Connection problems go to the caller.
    /// </summary>
    public async Task<DoorCode?> DoorAsync(CancellationToken cancellationToken = default)
    {
        using var response = await SendAsync(HttpMethod.Get, "/door", null, null, cancellationToken);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.NoContent)
        {
            return null;
        }
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<DoorCode>(cancellationToken);
    }

    /// <summary>A PIN: online when the server answers, otherwise against the PINs kept on the tablet.</summary>
    public async Task<UnlockAnswer> UnlockAsync(Guid staffMember, string? pin, CancellationToken cancellationToken = default)
    {
        Lock();
        try
        {
            using var response = await SendAsync(HttpMethod.Post, "/unlock", new UnlockRequest(staffMember, pin), null, cancellationToken);
            if (response.StatusCode == HttpStatusCode.Unauthorized)
            {
                var message = await MessageOfAsync(response, cancellationToken);
                if (ApiClassroomStore.IsUnknownTablet(message))
                {
                    await GoneAsync(message, cancellationToken);
                    return new UnlockAnswer(false, false, message, Gone: true);
                }
                return new UnlockAnswer(false, false, message);
            }
            response.EnsureSuccessStatusCode();
            token = (await response.Content.ReadFromJsonAsync<TokenAnswer>(cancellationToken))!.AccessToken;
            staffMemberId = staffMember;
            await QuietlyAsync(() => SyncAsync(cancellationToken));
            return new UnlockAnswer(true, false, null);
        }
        catch (Exception e) when (IsConnectionProblem(e, cancellationToken))
        {
            return await UnlockOfflineAsync(staffMember, pin, cancellationToken);
        }
    }

    private async Task<UnlockAnswer> UnlockOfflineAsync(Guid staffMember, string? pin, CancellationToken cancellationToken)
    {
        OfflineCheck check;
        await keeping.WaitAsync(cancellationToken);
        try
        {
            var saved = await copy.ReadAsync(cancellationToken);
            if (saved.Pins is null)
            {
                return new UnlockAnswer(false, true, Words.Of(NothingKept));
            }
            check = OfflineUnlock.Check(saved.Pins, saved.Tries, staffMember, pin, time.GetUtcNow(), verifier);
            if (check.Try is { } made)
            {
                await copy.SaveTriesAsync([.. saved.Tries, made], cancellationToken);
            }
            if (check.Outcome == OfflineUnlockOutcome.Expired)
            {
                await copy.ForgetAsync(cancellationToken);
            }
            if (check.Outcome == OfflineUnlockOutcome.Unlocked && saved is { Day: { } day, LoadedAtUtc: { } loadedAtUtc } && day.UnlockedBy != staffMember)
            {
                // The screen opens with the kept day, which still names whoever unlocked the tablet before.
                await copy.SaveDayAsync(day with { UnlockedBy = staffMember }, loadedAtUtc, cancellationToken);
            }
        }
        finally
        {
            keeping.Release();
        }
        if (check.Outcome != OfflineUnlockOutcome.Unlocked)
        {
            return new UnlockAnswer(false, true, check.Message);
        }
        staffMemberId = staffMember;
        offlinePin = pin;
        return new UnlockAnswer(true, true, null);
    }

    /// <summary>Locks the tablet: the session and any PIN held in memory are forgotten.</summary>
    public void Lock()
    {
        staffMemberId = null;
        token = null;
        offlinePin = null;
    }

    /// <summary>
    /// The credentials for a classroom call. After an offline unlock, the first call that reaches
    /// the server sends the offline tries, then unlocks online with the PIN held in memory; a PIN
    /// that no longer works there (changed, removed, locked out) ends the session.
    /// </summary>
    public async Task<ApiClassroomStore.Credentials> CredentialsAsync(CancellationToken cancellationToken = default)
    {
        if (staffMemberId is not { } member)
        {
            throw new ClassroomLockedException(Words.Of(Locked));
        }
        if (token is not null)
        {
            return new ApiClassroomStore.Credentials(deviceCredential, token);
        }
        // Connection problems go to the caller: the room screen keeps the entry and tries again.
        await SendTriesAsync(cancellationToken);
        using var response = await SendAsync(HttpMethod.Post, "/unlock", new UnlockRequest(member, offlinePin), null, cancellationToken);
        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            var message = await MessageOfAsync(response, cancellationToken);
            Lock();
            if (ApiClassroomStore.IsUnknownTablet(message))
            {
                await GoneAsync(message, cancellationToken);
            }
            throw new ClassroomLockedException(message);
        }
        response.EnsureSuccessStatusCode();
        token = (await response.Content.ReadFromJsonAsync<TokenAnswer>(cancellationToken))!.AccessToken;
        offlinePin = null;
        await QuietlyAsync(() => RefreshPinsAsync(cancellationToken));
        return new ApiClassroomStore.Credentials(deviceCredential, token);
    }

    /// <summary>A day loaded from the server: refresh the kept PINs when they are older than <see cref="RefreshPinsEvery"/>, and send any tries.</summary>
    public async Task DayLoadedAsync(CancellationToken cancellationToken = default)
    {
        var saved = await copy.ReadAsync(cancellationToken);
        if (saved.Tries.Count > 0 || saved.Pins is null || time.GetUtcNow() - saved.Pins.IssuedAtUtc >= RefreshPinsEvery)
        {
            await QuietlyAsync(() => SyncAsync(cancellationToken));
        }
    }

    /// <summary>Sends the offline tries, then keeps a fresh copy of the PINs.</summary>
    public async Task SyncAsync(CancellationToken cancellationToken = default)
    {
        await SendTriesAsync(cancellationToken);
        await RefreshPinsAsync(cancellationToken);
    }

    /// <summary>Sends the tries made offline, oldest first, at most 200 a call; each sent one moves to the kept PINs' tries.</summary>
    public async Task SendTriesAsync(CancellationToken cancellationToken = default)
    {
        while (true)
        {
            var batch = (await copy.ReadAsync(cancellationToken)).Tries.OrderBy(t => t.OccurredAtUtc).Take(200).ToList();
            if (batch.Count == 0)
            {
                return;
            }
            using var response = await SendAsync(HttpMethod.Post, "/unlocks", batch, null, cancellationToken);
            if (response.StatusCode == HttpStatusCode.Unauthorized)
            {
                await GoneAsync(await MessageOfAsync(response, cancellationToken), cancellationToken);
                return;
            }
            response.EnsureSuccessStatusCode();
            var sent = batch.Select(t => t.Id).ToHashSet();
            await keeping.WaitAsync(cancellationToken);
            try
            {
                // Read again: a try made while these were on their way stays.
                var saved = await copy.ReadAsync(cancellationToken);
                await copy.SaveTriesAsync(saved.Tries.Where(t => !sent.Contains(t.Id)).ToList(), cancellationToken);
                if (saved.Pins is { } pins)
                {
                    await copy.SavePinsAsync(pins with
                    {
                        Staff = pins.Staff.Select(p => p with
                        {
                            Tries = [.. p.Tries, .. batch.Where(t => t.StaffMemberId == p.Id).Select(t => new PinTry(t.Outcome, t.OccurredAtUtc, Offline: true))],
                        }).ToList(),
                    }, cancellationToken);
                }
            }
            finally
            {
                keeping.Release();
            }
        }
    }

    private sealed record PushIdRequest(string? PushId);

    /// <summary>
    /// Gives the website this tablet's push ID (task 6), so it can notify the tablet when a family
    /// writes. It needs no unlocked session: the device credential is enough. True when the website
    /// kept it; false when it refused (a tablet it doesn't know, or an ID that isn't Firebase's).
    /// Connection problems go to the caller.
    /// </summary>
    public async Task<bool> SendPushIdAsync(string? pushId, CancellationToken cancellationToken = default)
    {
        using var response = await SendAsync(HttpMethod.Put, "/push", new PushIdRequest(pushId), null, cancellationToken);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.BadRequest)
        {
            return false;
        }
        response.EnsureSuccessStatusCode();
        return true;
    }

    /// <summary>Keeps a fresh copy of the PINs, for an online session only.</summary>
    public async Task RefreshPinsAsync(CancellationToken cancellationToken = default)
    {
        if (token is null)
        {
            return;
        }
        using var response = await SendAsync(HttpMethod.Get, "/pins", null, token, cancellationToken);
        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            // The session ended; the next classroom call says so.
            return;
        }
        response.EnsureSuccessStatusCode();
        var answer = (await response.Content.ReadFromJsonAsync<PinsAnswer>(cancellationToken))!;
        await keeping.WaitAsync(cancellationToken);
        try
        {
            var saved = await copy.ReadAsync(cancellationToken);
            await copy.SavePinsAsync(new KeptPins(answer.IssuedAtUtc, answer.Staff,
                names.Centre ?? saved.Pins?.CentreName, names.Tablet ?? saved.Pins?.TabletName), cancellationToken);
        }
        finally
        {
            keeping.Release();
        }
    }

    private async Task<LockScreen> GoneAsync(string message, CancellationToken cancellationToken)
    {
        Lock();
        await copy.ForgetAsync(cancellationToken);
        return new LockScreen(LockScreenState.Gone, null, null, [], message);
    }

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, object? body, string? bearer, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(method, ApiClassroomStore.Prefix + path);
        request.Headers.Add(ApiClassroomStore.DeviceHeader, deviceCredential);
        request.Headers.Add(ApiClassroomStore.LanguageHeader, ApiClassroomStore.Language);
        if (bearer is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        }
        if (body is not null)
        {
            request.Content = JsonContent.Create(body, body.GetType());
        }
        return await http.SendAsync(request, cancellationToken);
    }

    private static async Task<string> MessageOfAsync(HttpResponseMessage response, CancellationToken cancellationToken) =>
        response.Content.Headers.ContentType?.MediaType == "application/json"
            ? (await response.Content.ReadFromJsonAsync<Problem>(cancellationToken))?.Message ?? Words.Of(Locked)
            : Words.Of(Locked);

    public const string Locked = "This tablet is locked.";

    /// <summary>No connection, a timeout, or a server error: anything that sending again later may fix.</summary>
    private static bool IsConnectionProblem(Exception e, CancellationToken cancellationToken) =>
        e is HttpRequestException || (e is TaskCanceledException && !cancellationToken.IsCancellationRequested);

    /// <summary>Work that can wait for the next chance when the connection fails.</summary>
    private static async Task QuietlyAsync(Func<Task> work)
    {
        try
        {
            await work();
        }
        catch (Exception e) when (IsConnectionProblem(e, CancellationToken.None))
        {
        }
    }
}
