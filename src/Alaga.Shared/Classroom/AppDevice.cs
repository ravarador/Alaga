using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Alaga.Ratios.Localization;

namespace Alaga.Shared.Classroom;

/// <summary>
/// Secrets kept on the device: in the Android app, MAUI's <c>SecureStorage</c> (docs/design/app-sign-in.md,
/// step 3). A value that can't be read any more (for example after the device's keys changed) reads as missing.
/// </summary>
public interface IDeviceSecrets
{
    Task<string?> GetAsync(string key);

    Task SetAsync(string key, string value);

    Task RemoveAsync(string key);
}

/// <summary>A centre a director may register the tablet for.</summary>
public sealed record SetupCentre(Guid Id, string Name);

/// <summary>An answer from the website during setup: the value, or the sentence to show.</summary>
public sealed record SetupAnswer<T>(T? Value, string? Message)
    where T : class
{
    public static SetupAnswer<T> Ok(T value) => new(value, null);

    public static SetupAnswer<T> Refused(string message) => new(null, message);
}

/// <summary>
/// A director setting up the app's tablet (Milestone 1.7, task 3; docs/design/app-sign-in.md, steps 1 to 3):
/// sign in with email and password, choose the centre, register the tablet. The director's token is
/// used for these calls only and never kept.
/// </summary>
public sealed class TabletSetup(HttpClient http)
{
    public const string NoConnection =
        "The website couldn't be reached. Check its address and this tablet's connection, then try again.";

    public const string AddressNeeded = "Enter the website's address, starting with https://.";

    public const string NotAlaga = "That address answered, but it isn't an Alaga website. Check the address.";

    private sealed record SignInRequest(string? Email, string? Password);

    private sealed record TokenAnswer(string AccessToken);

    private sealed record CentreAnswer(Guid Id, string Name);

    private sealed record RegisterRequest(Guid CentreId, string? Name);

    private sealed record RegisterAnswer(string Credential, Guid TabletId);

    private sealed record Problem(string? Message);

    /// <summary>
    /// The website's address as a director types it: https only, since the director's password and
    /// the tablet's credential travel to it. A bare host name gets https:// in front.
    /// </summary>
    public static Uri? ParseSite(string? text)
    {
        var trimmed = text?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return null;
        }
        if (!trimmed.Contains("://", StringComparison.Ordinal))
        {
            trimmed = "https://" + trimmed;
        }
        return Uri.TryCreate(trimmed, UriKind.Absolute, out var site)
            && site.Scheme == Uri.UriSchemeHttps
            && !string.IsNullOrEmpty(site.Host)
            && string.IsNullOrEmpty(site.UserInfo)
            && string.IsNullOrEmpty(site.Query)
            && string.IsNullOrEmpty(site.Fragment)
                ? new Uri(site.GetLeftPart(UriPartial.Authority) + "/")
                : null;
    }

    /// <summary>Step 1: the director's email and password; their token for steps 2 and 3.</summary>
    public async Task<SetupAnswer<string>> SignInAsync(string? email, string? password, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrEmpty(password))
        {
            return SetupAnswer<string>.Refused(Words.Of("Enter your email and password."));
        }
        var answer = await CallAsync<TokenAnswer>(HttpMethod.Post, "/signin", new SignInRequest(email.Trim(), password), null, cancellationToken);
        return answer.Value is { } token ? SetupAnswer<string>.Ok(token.AccessToken) : SetupAnswer<string>.Refused(answer.Message!);
    }

    /// <summary>Step 2: the centres where the director may register tablets.</summary>
    public async Task<SetupAnswer<IReadOnlyList<SetupCentre>>> CentresAsync(string token, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(token);
        var answer = await CallAsync<List<CentreAnswer>>(HttpMethod.Get, "/centres", null, token, cancellationToken);
        return answer.Value is { } centres
            ? SetupAnswer<IReadOnlyList<SetupCentre>>.Ok(centres.Select(c => new SetupCentre(c.Id, c.Name)).ToList())
            : SetupAnswer<IReadOnlyList<SetupCentre>>.Refused(answer.Message!);
    }

    /// <summary>Step 3: registers the tablet; the device credential to keep.</summary>
    public async Task<SetupAnswer<string>> RegisterAsync(string token, Guid centreId, string? name, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(token);
        var answer = await CallAsync<RegisterAnswer>(HttpMethod.Post, "/tablets", new RegisterRequest(centreId, name?.Trim()), token, cancellationToken);
        return answer.Value is { } registered ? SetupAnswer<string>.Ok(registered.Credential) : SetupAnswer<string>.Refused(answer.Message!);
    }

    private async Task<SetupAnswer<T>> CallAsync<T>(HttpMethod method, string path, object? body, string? token, CancellationToken cancellationToken)
        where T : class
    {
        try
        {
            using var request = new HttpRequestMessage(method, ApiClassroomStore.Prefix + path);
            request.Headers.Add(ApiClassroomStore.LanguageHeader, ApiClassroomStore.Language);
            if (token is not null)
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            }
            if (body is not null)
            {
                request.Content = JsonContent.Create(body, body.GetType());
            }
            using var response = await http.SendAsync(request, cancellationToken);
            if (response.IsSuccessStatusCode)
            {
                return SetupAnswer<T>.Ok((await response.Content.ReadFromJsonAsync<T>(cancellationToken))!);
            }
            if (response.Content.Headers.ContentType?.MediaType == "application/json"
                && (await response.Content.ReadFromJsonAsync<Problem>(cancellationToken))?.Message is { Length: > 0 } message)
            {
                return SetupAnswer<T>.Refused(message);
            }
            return SetupAnswer<T>.Refused(response.StatusCode == HttpStatusCode.NotFound
                ? Words.Of(NotAlaga)
                : Words.Of("The website couldn't do that just now (error {0}). Try again.", (int)response.StatusCode));
        }
        catch (Exception e) when (e is HttpRequestException || (e is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return SetupAnswer<T>.Refused(Words.Of(NoConnection));
        }
        catch (System.Text.Json.JsonException)
        {
            return SetupAnswer<T>.Refused(Words.Of(NotAlaga));
        }
    }
}

/// <summary>
/// The app's tablet as the device knows it (Milestone 1.7, task 3): the website's address and the
/// device credential, kept in <see cref="IDeviceSecrets"/>, and the <see cref="AppTablet"/> made from
/// them. It is the classroom store's session, so the room screen works for whoever unlocked it.
/// </summary>
public sealed class AppDevice : ApiClassroomStore.ISession
{
    public const string SiteKey = "alaga-site";

    public const string CredentialKey = "alaga-device-credential";

    /// <summary>The push ID Firebase gave this install (task 6). It belongs to the install, so it stays when the tablet is registered again.</summary>
    public const string PushIdKey = "alaga-push-id";

    public const string NotRegistered = "This tablet isn't registered yet. A director needs to set it up.";

    /// <summary>How long a call waits for the website, before the app goes on as without a connection.</summary>
    private static readonly TimeSpan AnswerWithin = TimeSpan.FromSeconds(30);

    private readonly IDeviceSecrets secrets;
    private readonly IClassroomDeviceCopy copy;
    private readonly TimeProvider time;
    private readonly Func<HttpMessageHandler> connection;
    private readonly IPinVerifier? verifier;
    private readonly Action<bool>? keepScreenOn;
    private readonly SemaphoreSlim starting = new(1, 1);
    private bool started;

    /// <param name="connection">Makes the device's connection to the website, which every call goes through.</param>
    /// <param name="defaultSite">The address the setup screen offers before one is saved.</param>
    /// <param name="keepScreenOn">Keeps the device's screen on, or lets it go off again.</param>
    public AppDevice(
        IDeviceSecrets secrets, IClassroomDeviceCopy copy, TimeProvider time, Func<HttpMessageHandler> connection,
        Uri? defaultSite = null, IPinVerifier? verifier = null, Action<bool>? keepScreenOn = null)
    {
        ArgumentNullException.ThrowIfNull(secrets);
        ArgumentNullException.ThrowIfNull(copy);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(connection);
        this.secrets = secrets;
        this.copy = copy;
        this.time = time;
        this.connection = connection;
        this.verifier = verifier;
        this.keepScreenOn = keepScreenOn;
        Site = defaultSite;
    }

    /// <summary>While the code for parents is on the screen (gaps in the plan, task 3), the screen stays on.</summary>
    public void KeepScreenOn(bool on) => keepScreenOn?.Invoke(on);

    /// <summary>Whether this tablet's clock agrees with the website's.</summary>
    public DeviceClock Clock { get; } = new();

    /// <summary>The website: the saved one, or the default until a tablet is registered.</summary>
    public Uri? Site { get; private set; }

    /// <summary>The client for <see cref="Site"/>, once there is one.</summary>
    public HttpClient? Http { get; private set; }

    /// <summary>The registered tablet, or null until a director sets it up.</summary>
    public AppTablet? Tablet { get; private set; }

    /// <summary>Reads what the device keeps. Safe to call again.</summary>
    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        await starting.WaitAsync(cancellationToken);
        try
        {
            if (started)
            {
                return;
            }
            if (TabletSetup.ParseSite(await secrets.GetAsync(SiteKey)) is { } saved)
            {
                Site = saved;
            }
            var credential = await secrets.GetAsync(CredentialKey);
            if (Site is not null && !string.IsNullOrEmpty(credential))
            {
                Tablet = new AppTablet(ClientFor(Site), credential, copy, time, verifier);
            }
            started = true;
        }
        finally
        {
            starting.Release();
        }
    }

    /// <summary>The client for a website address, for setting up: the same one while the address stays.</summary>
    public HttpClient ClientFor(Uri site)
    {
        ArgumentNullException.ThrowIfNull(site);
        if (Http is null || Http.BaseAddress != site)
        {
            Http = new HttpClient(new DeviceClock.Handler(Clock, time, connection())) { BaseAddress = site, Timeout = AnswerWithin };
        }
        return Http;
    }

    /// <summary>
    /// Keeps a new registration. What the tablet kept from an earlier one (its day and PINs) is
    /// forgotten; entries not yet sent stay and go with the new credential.
    /// </summary>
    public async Task RegisterAsync(Uri site, string credential, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(site);
        ArgumentException.ThrowIfNullOrEmpty(credential);
        Tablet?.Lock();
        await copy.ForgetAsync(cancellationToken);
        await secrets.SetAsync(SiteKey, site.ToString());
        await secrets.SetAsync(CredentialKey, credential);
        Site = site;
        Tablet = new AppTablet(ClientFor(site), credential, copy, time, verifier);
        started = true;
        // The website knows a new registration only by its credential: give it the push ID again.
        await SendPushIdAsync(await secrets.GetAsync(PushIdKey), cancellationToken);
    }

    /// <summary>
    /// Firebase gave the app a push ID (task 6): at start-up, and whenever it changes. The ID is
    /// kept, and given to the website when the tablet is registered. With no connection it is
    /// given at the next start-up or registration. True when the website kept it.
    /// </summary>
    public async Task<bool> SetPushIdAsync(string pushId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pushId);
        if (await secrets.GetAsync(PushIdKey) != pushId)
        {
            await secrets.SetAsync(PushIdKey, pushId);
        }
        await StartAsync(cancellationToken);
        return await SendPushIdAsync(pushId, cancellationToken);
    }

    private async Task<bool> SendPushIdAsync(string? pushId, CancellationToken cancellationToken)
    {
        if (Tablet is not { } tablet || string.IsNullOrEmpty(pushId))
        {
            return false;
        }
        try
        {
            return await tablet.SendPushIdAsync(pushId, cancellationToken);
        }
        catch (Exception e) when (e is HttpRequestException || (e is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return false;
        }
    }

    /// <summary>The tablet was revoked or isn't known: forget its credential and what it kept. The address stays.</summary>
    public async Task ForgetAsync(CancellationToken cancellationToken = default)
    {
        Tablet?.Lock();
        Tablet = null;
        await secrets.RemoveAsync(CredentialKey);
        await copy.ForgetAsync(cancellationToken);
    }

    public Task<ApiClassroomStore.Credentials> CredentialsAsync(CancellationToken cancellationToken = default) =>
        Tablet is { } tablet ? tablet.CredentialsAsync(cancellationToken) : throw new ClassroomLockedException(Words.Of(NotRegistered));

    public Task DayLoadedAsync(CancellationToken cancellationToken = default) =>
        Tablet?.DayLoadedAsync(cancellationToken) ?? Task.CompletedTask;
}
