using System.Net;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Options;
using MimeKit;

namespace Alaga.Web.Email;

/// <summary>How the SMTP connection is secured.</summary>
public enum SmtpSecurity
{
    /// <summary>Connect in plain text, then upgrade with STARTTLS; refuse to go on without it. Usually port 587.</summary>
    StartTls,

    /// <summary>TLS from the first byte. Usually port 465.</summary>
    SslOnConnect,

    /// <summary>No encryption. Allowed only for a server on this machine, such as a local test inbox.</summary>
    None,
}

/// <summary>
/// The SMTP server the app sends through (Milestone 1.1, task 7), from the "Email:Smtp" settings.
/// Any provider that offers SMTP works; the password belongs in the server's own settings file or
/// a secret store, never in the repository.
/// </summary>
public sealed class SmtpOptions
{
    public const string Section = "Email:Smtp";

    public string? Host { get; set; }

    public int Port { get; set; } = 587;

    public SmtpSecurity Security { get; set; } = SmtpSecurity.StartTls;

    /// <summary>Leave empty for a server that needs no sign-in.</summary>
    public string? Username { get; set; }

    public string? Password { get; set; }

    /// <summary>The sending address, on a domain the provider has verified.</summary>
    public string? FromAddress { get; set; }

    public string FromName { get; set; } = Alaga.Shared.Product.Name;

    /// <summary>How long to wait on the server before giving up.</summary>
    public int TimeoutSeconds { get; set; } = 30;

    /// <summary>Problems that would stop email working, in words; empty when the settings are usable.</summary>
    public IReadOnlyList<string> Problems()
    {
        var problems = new List<string>();
        if (string.IsNullOrWhiteSpace(Host))
        {
            problems.Add("Email:Smtp:Host is empty.");
        }
        if (Port is < 1 or > 65535)
        {
            problems.Add("Email:Smtp:Port must be between 1 and 65535.");
        }
        if (string.IsNullOrWhiteSpace(FromAddress) || !MailboxAddress.TryParse(FromAddress, out _) || !FromAddress.Contains('@'))
        {
            problems.Add("Email:Smtp:FromAddress must be an email address, such as noreply@example.com.");
        }
        if (string.IsNullOrEmpty(Username) != string.IsNullOrEmpty(Password))
        {
            problems.Add("Email:Smtp:Username and Email:Smtp:Password go together: set both or neither.");
        }
        if (Security == SmtpSecurity.None && !IsThisMachine(Host))
        {
            // Without TLS the password and every email would cross the network readable.
            problems.Add("Email:Smtp:Security can be None only for a server on this machine (localhost).");
        }
        if (TimeoutSeconds is < 1 or > 300)
        {
            problems.Add("Email:Smtp:TimeoutSeconds must be between 1 and 300.");
        }
        return problems;
    }

    private static bool IsThisMachine(string? host) =>
        string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)
        || (IPAddress.TryParse(host, out var address) && IPAddress.IsLoopback(address));
}

/// <summary>
/// Sends each email through the configured SMTP server with MailKit, as plain text with the
/// action link on its own line. A failure is logged without the recipient's address and comes
/// back as <see cref="EmailNotSentException"/>, so screens can say the email didn't go.
/// </summary>
public sealed class SmtpEmailSender(IOptions<SmtpOptions> options, ILogger<SmtpEmailSender> logger) : IEmailSender
{
    /// <summary>What a screen shows when the server didn't take the email; kept in English, translated as shown.</summary>
    public const string NotSent = "The email couldn't be sent. Try again in a few minutes.";

    public async Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
    {
        var settings = options.Value;
        var mime = Compose(message, settings);
        using var client = new SmtpClient { Timeout = settings.TimeoutSeconds * 1000 };
        try
        {
            await client.ConnectAsync(settings.Host!, settings.Port, SocketOptions(settings.Security), cancellationToken);
            if (!string.IsNullOrEmpty(settings.Username))
            {
                await client.AuthenticateAsync(settings.Username, settings.Password ?? "", cancellationToken);
            }
            // MailKit 5 sends a request; this one takes the envelope from the message's From and To.
            await client.SendAsync(new MailKit.SendRequest(mime), cancellationToken);
            await client.DisconnectAsync(quit: true, cancellationToken);
        }
        catch (Exception failure) when (failure is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            logger.LogError(failure, "An email couldn't be sent through {Host}:{Port}", settings.Host, settings.Port);
            throw new EmailNotSentException(NotSent, failure);
        }
    }

    /// <summary>The message as it goes out: from the configured sender, plain text, the link on its own line.</summary>
    public static MimeMessage Compose(EmailMessage message, SmtpOptions settings)
    {
        var mime = new MimeMessage();
        mime.From.Add(new MailboxAddress(settings.FromName, settings.FromAddress ?? throw new InvalidOperationException("Email:Smtp:FromAddress is empty.")));
        mime.To.Add(MailboxAddress.Parse(message.To));
        mime.Subject = message.Subject;
        // RFC 3834: says this was sent by software, so well-behaved autoresponders don't reply.
        mime.Headers.Add("Auto-Submitted", "auto-generated");
        var text = message.Link is null ? message.Body : $"{message.Body}\n\n{message.Link}\n";
        mime.Body = new TextPart(MimeKit.Text.TextFormat.Plain) { Text = text };
        return mime;
    }

    private static SecureSocketOptions SocketOptions(SmtpSecurity security) => security switch
    {
        SmtpSecurity.StartTls => SecureSocketOptions.StartTls,
        SmtpSecurity.SslOnConnect => SecureSocketOptions.SslOnConnect,
        _ => SecureSocketOptions.None,
    };
}

public static class EmailSetup
{
    /// <summary>
    /// Chooses how the app sends email. With an SMTP host set, it sends through that server in any
    /// environment, and refuses to start if the settings can't work. Without one, development keeps
    /// email in the outbox at /dev/outbox and other environments refuse to send.
    /// </summary>
    public static IServiceCollection AddAlagaEmail(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        var smtp = configuration.GetSection(SmtpOptions.Section);
        if (!string.IsNullOrWhiteSpace(smtp["Host"]))
        {
            var settings = smtp.Get<SmtpOptions>() ?? new SmtpOptions();
            var problems = settings.Problems();
            if (problems.Count > 0)
            {
                throw new InvalidOperationException("The email settings can't work: " + string.Join(" ", problems));
            }
            services.Configure<SmtpOptions>(smtp);
            services.AddSingleton<IEmailSender, SmtpEmailSender>();
        }
        else if (environment.IsDevelopment())
        {
            services.AddSingleton<DevelopmentOutbox>();
            services.AddSingleton<IEmailSender>(provider => provider.GetRequiredService<DevelopmentOutbox>());
        }
        else
        {
            services.AddSingleton<IEmailSender, EmailNotConfigured>();
        }
        return services;
    }
}
