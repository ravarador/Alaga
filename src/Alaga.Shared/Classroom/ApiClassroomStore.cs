using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Alaga.Ratios;

namespace Alaga.Shared.Classroom;

/// <summary>
/// The classroom screens' store in the Android app (Milestone 1.7, tasks 3 and 4): each operation
/// is a call to the website's <c>/api/app</c> endpoints, with the tablet's device credential and
/// the unlocked session's token (docs/design/app-sign-in.md). A session that ended, or a tablet that
/// was revoked, throws <see cref="ClassroomLockedException"/>, as the web tablet does; no connection
/// throws <see cref="HttpRequestException"/>, which the room screen treats as "not saved yet".
/// </summary>
public sealed class ApiClassroomStore : IClassroomStore
{
    public const string Prefix = "/api/app";

    /// <summary>The header that carries the tablet's device credential.</summary>
    public const string DeviceHeader = "Alaga-Device";

    /// <summary>
    /// The header a loaded day comes with: the centre's mark from just before the day was read. The
    /// next change at the centre gives another one (the website's <c>ClassroomChanges.MarkOf</c>).
    /// </summary>
    public const string ChangesHeader = "Alaga-Changes";

    /// <summary>How often an open room screen asks the website whether anything changed at the centre.</summary>
    public static readonly TimeSpan AskEvery = TimeSpan.FromSeconds(15);

    /// <summary>
    /// The header that carries the language the tablet shows (Milestone 4.4, task 5), so the
    /// server's messages come back in it. The website's own pages follow the language cookie.
    /// </summary>
    public const string LanguageHeader = "Alaga-Language";

    /// <summary>The language the tablet shows now: "fr" or "en", as the server's <c>Languages</c> keeps them.</summary>
    public static string Language => System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;

    /// <summary>Whether the server's message says the tablet was removed, in English or in the tablet's language.</summary>
    public static bool IsUnknownTablet(string? message) =>
        message == UnknownTablet || message == Alaga.Ratios.Localization.Words.Of(UnknownTablet);

    /// <summary>What the website says of a tablet it doesn't know or that was revoked (a unit test holds it equal to the website's).</summary>
    public const string UnknownTablet = "This tablet isn't registered, or it was removed. A director needs to register it again.";

    /// <summary>What the app keeps: the device credential (in <c>SecureStorage</c>) and the session's token.</summary>
    public sealed record Credentials(string DeviceCredential, string SessionToken);

    /// <summary>
    /// Where the store gets its credentials for each call (task 5): after an offline unlock, the
    /// first call that reaches the server unlocks online (<see cref="AppTablet"/>).
    /// </summary>
    public interface ISession
    {
        /// <summary>The credentials for a call; throws <see cref="ClassroomLockedException"/> when locked, or a connection error.</summary>
        Task<Credentials> CredentialsAsync(CancellationToken cancellationToken = default);

        /// <summary>The day was loaded from the server: a moment to refresh what the tablet keeps.</summary>
        Task DayLoadedAsync(CancellationToken cancellationToken = default);
    }

    private sealed class FixedSession(Credentials credentials) : ISession
    {
        public Task<Credentials> CredentialsAsync(CancellationToken cancellationToken = default) => Task.FromResult(credentials);

        public Task DayLoadedAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private readonly HttpClient http;
    private readonly ISession session;
    private readonly ClassroomPushes? pushes;
    private readonly TimeProvider time;

    // The mark the loaded day came with. Null until a day came from the website, and with a website from before the marks.
    private string? loadedMark;

    /// <summary>A store with fixed credentials: an online session only.</summary>
    public ApiClassroomStore(HttpClient http, Credentials credentials, TimeProvider? time = null)
        : this(http, new FixedSession(credentials ?? throw new ArgumentNullException(nameof(credentials))), time: time)
    {
    }

    /// <param name="pushes">Push notifications reaching the app, which tell the room screen to load again (task 6).</param>
    public ApiClassroomStore(HttpClient http, ISession session, ClassroomPushes? pushes = null, TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(session);
        this.http = http;
        this.session = session;
        this.pushes = pushes;
        this.time = time ?? TimeProvider.System;
    }

    private sealed record Problem(string Message);

    private sealed record MessageRequest(string Text);

    private sealed record PlanReader(Guid StaffMemberId);

    private sealed record Changes(string Mark);

    public async Task<ClassroomDay> LoadDayAsync(CancellationToken cancellationToken = default)
    {
        string? mark = null;
        var day = (await ReadAsync<ClassroomDay>(HttpMethod.Get, "/day", null, cancellationToken,
            headers => mark = headers.TryGetValues(ChangesHeader, out var marks) ? marks.First() : null))!;
        loadedMark = mark;
        await session.DayLoadedAsync(cancellationToken);
        return day;
    }

    public Task<ClassroomSaveResult> SaveAsync(ClassroomEntry entry, CancellationToken cancellationToken = default) =>
        SaveAsync(HttpMethod.Post, "/entries", entry, cancellationToken);

    public Task<ClassroomSaveResult> SaveReportAsync(ReportEntryRecord entry, CancellationToken cancellationToken = default) =>
        SaveAsync(HttpMethod.Post, "/reports", entry, cancellationToken);

    public Task<ClassroomSaveResult> SavePhotoAsync(ClassroomPhotoUpload photo, CancellationToken cancellationToken = default) =>
        SaveAsync(HttpMethod.Post, "/photos", photo, cancellationToken);

    public Task<ClassroomSaveResult> RemovePhotoAsync(Guid photoId, CancellationToken cancellationToken = default) =>
        SaveAsync(HttpMethod.Delete, $"/photos/{photoId}", null, cancellationToken);

    public async Task<IReadOnlyList<ConversationMessage>> LoadMessagesAsync(Guid childId, CancellationToken cancellationToken = default) =>
        (await ReadAsync<List<ConversationMessage>>(HttpMethod.Get, $"/children/{childId}/messages", null, cancellationToken))!;

    public Task<ClassroomSaveResult> SendMessageAsync(Guid childId, string text, CancellationToken cancellationToken = default) =>
        SaveAsync(HttpMethod.Post, $"/children/{childId}/messages", new MessageRequest(text), cancellationToken);

    public Task<ClassroomSaveResult> SaveIncidentAsync(IncidentRecord incident, CancellationToken cancellationToken = default) =>
        SaveAsync(HttpMethod.Post, "/incidents", incident, cancellationToken);

    public Task<ClassroomSaveResult> SaveDoseAsync(MedicationDoseRecord dose, CancellationToken cancellationToken = default) =>
        SaveAsync(HttpMethod.Post, "/doses", dose, cancellationToken);

    public Task<ClassroomSaveResult> SaveObservationAsync(ClassroomObservation observation, CancellationToken cancellationToken = default) =>
        SaveAsync(HttpMethod.Post, "/observations", observation, cancellationToken);

    public Task<ClassroomSaveResult> SaveNoticeAsync(AttendanceNoticeRecord notice, CancellationToken cancellationToken = default) =>
        SaveAsync(HttpMethod.Post, "/notices", notice, cancellationToken);

    public Task<ClassroomSaveResult> ReadPlanAsync(Guid planId, Guid staffMemberId, CancellationToken cancellationToken = default) =>
        SaveAsync(HttpMethod.Post, $"/plans/{planId}/read", new PlanReader(staffMemberId), cancellationToken);

    /// <summary>
    /// Calls when something changed at the centre since the day was loaded, such as a check-in on another
    /// tablet or a family's word about today. The website can't call the app, so this asks it every
    /// <see cref="AskEvery"/>. It also calls when there is no answer, so that the room screen, whose own
    /// load then fails too, says that its ratio counts this tablet's entries only. A push notification
    /// that reaches the app (task 6) calls at once.
    /// </summary>
    public IDisposable WatchChanges(Func<Task> onChanged)
    {
        ArgumentNullException.ThrowIfNull(onChanged);
        return new Watcher(this, onChanged, pushes?.Watch(onChanged));
    }

    private sealed class Watcher : IDisposable
    {
        private readonly CancellationTokenSource closed = new();
        private readonly IDisposable? pushed;

        public Watcher(ApiClassroomStore store, Func<Task> onChanged, IDisposable? pushed)
        {
            this.pushed = pushed;
            _ = store.AskAsync(onChanged, closed.Token);
        }

        public void Dispose()
        {
            closed.Cancel();
            pushed?.Dispose();
        }
    }

    private async Task AskAsync(Func<Task> onChanged, CancellationToken closed)
    {
        using var timer = new PeriodicTimer(AskEvery, time);
        try
        {
            while (await timer.WaitForNextTickAsync(closed))
            {
                try
                {
                    if (await IsOutOfDateAsync(closed))
                    {
                        await onChanged();
                    }
                }
                catch (Exception)
                {
                    // Nothing to do here: the next question comes soon, or the room screen is closing.
                }
            }
        }
        catch (OperationCanceledException)
        {
            // The room screen closed.
        }
    }

    private async Task<bool> IsOutOfDateAsync(CancellationToken closed)
    {
        if (loadedMark is not { } mark)
        {
            return false;
        }
        try
        {
            return (await ReadAsync<Changes>(HttpMethod.Get, "/changes", null, closed))!.Mark != mark;
        }
        catch (Exception) when (!closed.IsCancellationRequested)
        {
            // No connection, or a tablet that a director revoked: loading the day finds the same, and the screen says so.
            return true;
        }
    }

    private async Task<ClassroomSaveResult> SaveAsync(HttpMethod method, string path, object? body, CancellationToken cancellationToken) =>
        (await ReadAsync<ClassroomSaveResult>(method, path, body, cancellationToken))!;

    private async Task<T?> ReadAsync<T>(
        HttpMethod method, string path, object? body, CancellationToken cancellationToken, Action<HttpResponseHeaders>? onHeaders = null)
    {
        var credentials = await session.CredentialsAsync(cancellationToken);
        using var request = new HttpRequestMessage(method, Prefix + path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", credentials.SessionToken);
        request.Headers.Add(DeviceHeader, credentials.DeviceCredential);
        request.Headers.Add(LanguageHeader, Language);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body, body.GetType());
        }
        using var response = await http.SendAsync(request, cancellationToken);
        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            var problem = response.Content.Headers.ContentType?.MediaType == "application/json"
                ? await response.Content.ReadFromJsonAsync<Problem>(cancellationToken)
                : null;
            throw new ClassroomLockedException(problem?.Message ?? Alaga.Ratios.Localization.Words.Of("This tablet was locked or is no longer registered."));
        }
        // Anything else that isn't an answer is the connection's or the server's trouble: try again later.
        response.EnsureSuccessStatusCode();
        onHeaders?.Invoke(response.Headers);
        return await response.Content.ReadFromJsonAsync<T>(cancellationToken);
    }
}
