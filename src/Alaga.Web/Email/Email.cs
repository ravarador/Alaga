using System.Collections.Concurrent;
using Alaga.Ratios.Localization;

namespace Alaga.Web.Email;

/// <summary>One email to one person. <paramref name="Link"/> is the action the email asks them to take.</summary>
public sealed record EmailMessage(string To, string Subject, string Body, string? Link = null)
{
    public DateTimeOffset SentAtUtc { get; init; } = DateTimeOffset.UtcNow;
}

/// <summary>Sends the app's emails: password resets now, invitations next, notifications in Milestone 1.5.</summary>
public interface IEmailSender
{
    Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default);
}

/// <summary>
/// Development and test email: nothing leaves the machine. Messages are kept in memory and shown
/// at <c>/dev/outbox</c>, newest first, so a tester can open a reset or invitation link.
/// </summary>
public sealed class DevelopmentOutbox : IEmailSender
{
    /// <summary>The most messages kept; older ones are dropped.</summary>
    public const int Capacity = 200;

    private readonly ConcurrentQueue<EmailMessage> messages = new();

    public Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
    {
        messages.Enqueue(message);
        while (messages.Count > Capacity && messages.TryDequeue(out _))
        {
        }
        return Task.CompletedTask;
    }

    public IReadOnlyList<EmailMessage> Newest() => messages.Reverse().ToList();
}

/// <summary>
/// Used outside development when no SMTP server is configured (<see cref="SmtpOptions"/>). It refuses
/// to send, so no screen can claim an email went out when none did.
/// </summary>
public sealed class EmailNotConfigured(ILogger<EmailNotConfigured> logger) : IEmailSender
{
    public Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
    {
        logger.LogError("An email could not be sent because no email service is configured");
        throw new EmailNotConfiguredException();
    }
}

/// <summary>An email that didn't go out. The message is safe to show the person who asked for it.</summary>
public class EmailNotSentException(string message, Exception? inner = null) : InvalidOperationException(message, inner)
{
    /// <summary>Why an email didn't go, in the reader's language: what the sender said, or that the address or the server refused it.</summary>
    public static string Why(Exception e) => e is EmailNotSentException ? Words.Of(e.Message) : Words.Of("The address or the mail server refused it.");
}

public sealed class EmailNotConfiguredException()
    : EmailNotSentException("Email isn't set up on this server yet.");

public static class DevelopmentOutboxEndpoints
{
    public const string Path = "/dev/outbox";

    /// <summary>Maps <c>/dev/outbox</c> (a plain page) and <c>/dev/outbox.json</c>. Call only in development.</summary>
    public static IEndpointRouteBuilder MapDevelopmentOutbox(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet(Path + ".json", (DevelopmentOutbox outbox) => TypedResults.Ok(outbox.Newest()));
        endpoints.MapGet(Path, (DevelopmentOutbox outbox) =>
        {
            var rows = string.Concat(outbox.Newest().Select(m =>
                $"<article><h2>{Enc(m.Subject)}</h2><p>To {Enc(m.To)} · {m.SentAtUtc:yyyy-MM-dd HH:mm:ss} UTC</p>" +
                $"<pre>{Enc(m.Body)}</pre>" +
                (m.Link is null ? "" : $"<p><a href=\"{Enc(m.Link)}\">{Enc(m.Link)}</a></p>") +
                "</article>"));
            var html = "<!DOCTYPE html><html lang=\"en\"><head><meta charset=\"utf-8\"><title>Development outbox</title>" +
                "<style>body{font-family:system-ui,sans-serif;max-width:48rem;margin:2rem auto;padding:0 1rem}article{border-top:1px solid #ccc;padding:0.5rem 0}pre{white-space:pre-wrap}</style>" +
                "</head><body><h1>Development outbox</h1><p>Emails the app would have sent, newest first. Nothing here left this machine.</p>" +
                (rows.Length == 0 ? "<p>No emails yet.</p>" : rows) + "</body></html>";
            return TypedResults.Content(html, "text/html");
        });
        return endpoints;
    }

    private static string Enc(string value) => System.Net.WebUtility.HtmlEncode(value);
}
