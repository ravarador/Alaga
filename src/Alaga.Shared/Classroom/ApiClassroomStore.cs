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
public sealed class ApiClassroomStore(HttpClient http, ApiClassroomStore.Credentials credentials) : IClassroomStore
{
    public const string Prefix = "/api/app";

    /// <summary>The header that carries the tablet's device credential.</summary>
    public const string DeviceHeader = "Alaga-Device";

    /// <summary>What the app keeps: the device credential (in <c>SecureStorage</c>) and the session's token.</summary>
    public sealed record Credentials(string DeviceCredential, string SessionToken);

    private sealed record Problem(string Message);

    private sealed record MessageRequest(string Text);

    public async Task<ClassroomDay> LoadDayAsync(CancellationToken cancellationToken = default) =>
        (await ReadAsync<ClassroomDay>(HttpMethod.Get, "/day", null, cancellationToken))!;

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

    /// <summary>
    /// The app can't hear of other tablets' changes yet (no push channel until task 6), so it never
    /// calls: the room screen loads the day again after each send and every ten minutes.
    /// </summary>
    public IDisposable WatchChanges(Func<Task> onChanged) => NoWatcher.Instance;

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
        using var request = new HttpRequestMessage(method, Prefix + path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", credentials.SessionToken);
        request.Headers.Add(DeviceHeader, credentials.DeviceCredential);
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
            throw new ClassroomLockedException(problem?.Message ?? "This tablet was locked or is no longer registered.");
        }
        // Anything else that isn't an answer is the connection's or the server's trouble: try again later.
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<T>(cancellationToken);
    }
}
