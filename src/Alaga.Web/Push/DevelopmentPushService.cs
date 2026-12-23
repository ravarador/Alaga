using System.Collections.Concurrent;

namespace Alaga.Web.Push;

/// <summary>What the site sent to one browser, as its push service got it: encrypted.</summary>
public sealed record ReceivedPush(string? Authorization, string? Ttl, string? Urgency, string? ContentEncoding, byte[] Body, DateTimeOffset ReceivedAtUtc);

/// <summary>
/// Development's stand-in for the push services of Google, Apple, Mozilla and Microsoft, for a browser that
/// can't reach one, as in the tests. Only a browser that was given an address here uses it: Chrome or Edge
/// on a developer's own computer gets real notifications.
/// POST /dev/push/{name} takes a notification, as the real ones do. GET lists what came, oldest first.
/// DELETE makes the address one that is gone, as when its owner turns notifications off in the browser.
/// </summary>
public sealed class DevelopmentPushService
{
    public const string Path = "/dev/push/{name}";

    /// <summary>What a push service has to take (RFC 8030, section 7.2).</summary>
    private const int MaxLength = 4096;

    private readonly ConcurrentDictionary<string, ConcurrentQueue<ReceivedPush>> received = new();

    private readonly ConcurrentDictionary<string, bool> gone = new();

    /// <summary>Call only in development.</summary>
    public static void Map(IEndpointRouteBuilder endpoints)
    {
        var service = new DevelopmentPushService();
        endpoints.MapPost(Path, service.TakeAsync);
        endpoints.MapGet(Path, (string name) => TypedResults.Ok(service.received.GetValueOrDefault(name) ?? []));
        endpoints.MapDelete(Path, (string name) =>
        {
            service.gone[name] = true;
            return TypedResults.NoContent();
        });
    }

    private async Task<IResult> TakeAsync(string name, HttpRequest request)
    {
        if (gone.ContainsKey(name))
        {
            // With words, as the real ones answer: the site's own "not found" page takes the place of an empty answer.
            return Results.Text("Gone", statusCode: StatusCodes.Status410Gone);
        }
        using var body = new MemoryStream();
        await request.Body.CopyToAsync(body, request.HttpContext.RequestAborted);
        if (body.Length > MaxLength)
        {
            return Results.Text("Too long", statusCode: StatusCodes.Status413PayloadTooLarge);
        }
        received.GetOrAdd(name, _ => new()).Enqueue(new ReceivedPush(
            request.Headers.Authorization, request.Headers["TTL"], request.Headers["Urgency"], request.Headers.ContentEncoding, body.ToArray(), DateTimeOffset.UtcNow));
        return Results.StatusCode(StatusCodes.Status201Created);
    }
}
