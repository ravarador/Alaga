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

    /// <summary>What the website says of a tablet it doesn't know or that was revoked (a unit test holds it equal to the website's).</summary>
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

    /// <summary>A store with fixed credentials: an online session only.</summary>
    public ApiClassroomStore(HttpClient http, Credentials credentials)
        : this(http, new FixedSession(credentials ?? throw new ArgumentNullException(nameof(credentials))))
    {
    }

    /// <param name="pushes">Push notifications reaching the app, which tell the room screen to load again (task 6).</param>
    public ApiClassroomStore(HttpClient http, ISession session, ClassroomPushes? pushes = null)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(session);
        this.http = http;
        this.session = session;
        this.pushes = pushes;
    }

    private sealed record Problem(string Message);

    private sealed record MessageRequest(string Text);

    private sealed record PlanReader(Guid StaffMemberId);

    public async Task<ClassroomDay> LoadDayAsync(CancellationToken cancellationToken = default)
    {
        var day = (await ReadAsync<ClassroomDay>(HttpMethod.Get, "/day", null, cancellationToken))!;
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
    /// Calls when a push notification reaches the app (task 6): a family's message, or their word about
    /// today. Other tablets' check-ins send no push, so the room screen also loads the day again after each send
    /// and every ten minutes. Without <see cref="ClassroomPushes"/> it never calls.
    /// </summary>
    public IDisposable WatchChanges(Func<Task> onChanged) => pushes?.Watch(onChanged) ?? NoWatcher.Instance;

    private sealed class NoWatcher : IDisposable
    {
        public static readonly NoWatcher Instance = new();

        public void Dispose()
        {
        }
    }

    private async Task<ClassroomSaveResult> SaveAsync(HttpMethod method, string path, object? body, CancellationToken cancellationToken) =>
        (await ReadAsync<ClassroomSaveResult>(method, path, body, cancellationToken))!;

    private async Task<T?> ReadAsync<T>(HttpMethod method, string path, object? body, CancellationToken cancellationToken)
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
        return await response.Content.ReadFromJsonAsync<T>(cancellationToken);
    }
}
