using System.Net;
using System.Net.Sockets;
using System.Text;
using Alaga.Web.Email;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MimeKit;

namespace Alaga.UnitTests;

/// <summary>
/// Milestone 1.1, task 7: email through a configurable SMTP server, tested against a small SMTP
/// server in the test itself, plus how the app picks its sender.
/// </summary>
public class SmtpEmailTests
{
    private static SmtpOptions Settings(int port, SmtpSecurity security = SmtpSecurity.None, string? username = "alaga", string? password = "secret") => new()
    {
        Host = "127.0.0.1",
        Port = port,
        Security = security,
        Username = username,
        Password = password,
        FromAddress = "noreply@alaga.test",
        TimeoutSeconds = 5,
    };

    private static SmtpEmailSender Sender(SmtpOptions settings) =>
        new(Options.Create(settings), NullLogger<SmtpEmailSender>.Instance);

    private static readonly EmailMessage Invitation = new(
        "ana@example.com", "Owner invited you to Sunrise on Alaga", "Open the link below to choose a password.",
        "https://alaga.test/invitation?token=abc");

    [Fact]
    public async Task AnEmail_IsSentThroughTheServer_SignedIn_WithTheLinkOnItsOwnLine()
    {
        await using var server = FakeSmtpServer.Start();

        await Sender(Settings(server.Port)).SendAsync(Invitation);

        var session = Assert.Single(server.Sessions);
        // SASL PLAIN (RFC 4616): no authorization identity, then the user name and password.
        Assert.Equal("\0alaga\0secret", session.PlainCredentials);
        Assert.Equal("<noreply@alaga.test>", session.MailFrom);
        Assert.Equal(["<ana@example.com>"], session.RecipientsTo);
        Assert.True(session.SaidQuit);

        var message = MimeMessage.Load(new MemoryStream(Encoding.UTF8.GetBytes(session.Data!)));
        Assert.Equal("Alaga", message.From.Mailboxes.Single().Name);
        Assert.Equal("noreply@alaga.test", message.From.Mailboxes.Single().Address);
        Assert.Equal("ana@example.com", message.To.Mailboxes.Single().Address);
        Assert.Equal("Owner invited you to Sunrise on Alaga", message.Subject);
        Assert.Equal("auto-generated", message.Headers["Auto-Submitted"]);
        var lines = message.TextBody.ReplaceLineEndings("\n").Split('\n');
        Assert.Equal("Open the link below to choose a password.", lines[0]);
        Assert.Contains("https://alaga.test/invitation?token=abc", lines);
    }

    [Fact]
    public async Task AServerThatNeedsNoSignIn_IsntAskedForOne()
    {
        await using var server = FakeSmtpServer.Start();

        await Sender(Settings(server.Port, username: null, password: null)).SendAsync(Invitation with { Link = null });

        var session = Assert.Single(server.Sessions);
        Assert.Null(session.PlainCredentials);
        var message = MimeMessage.Load(new MemoryStream(Encoding.UTF8.GetBytes(session.Data!)));
        Assert.Equal("Open the link below to choose a password.", message.TextBody.TrimEnd());
    }

    [Fact]
    public async Task StartTls_IsRequired_SoAServerWithoutItGetsNoPasswordAndNoEmail()
    {
        await using var server = FakeSmtpServer.Start();

        var failure = await Assert.ThrowsAsync<EmailNotSentException>(() =>
            Sender(Settings(server.Port, SmtpSecurity.StartTls)).SendAsync(Invitation));

        Assert.Equal("The email couldn't be sent. Try again in a few minutes.", failure.Message);
        Assert.All(server.Sessions, s => Assert.Null(s.PlainCredentials));
        Assert.All(server.Sessions, s => Assert.Null(s.Data));
    }

    [Fact]
    public async Task ARefusedRecipient_IsAnEmailNotSent()
    {
        await using var server = FakeSmtpServer.Start(refuseRecipients: true);

        await Assert.ThrowsAsync<EmailNotSentException>(() => Sender(Settings(server.Port)).SendAsync(Invitation));

        Assert.Null(Assert.Single(server.Sessions).Data);
    }

    [Fact]
    public async Task NoServerListening_IsAnEmailNotSent()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();

        await Assert.ThrowsAsync<EmailNotSentException>(() => Sender(Settings(port)).SendAsync(Invitation));
    }

    [Fact]
    public void UsableSettings_HaveNoProblems()
    {
        Assert.Empty(new SmtpOptions { Host = "smtp.example.com", FromAddress = "noreply@example.com", Username = "u", Password = "p" }.Problems());
        Assert.Empty(new SmtpOptions { Host = "localhost", Port = 1025, Security = SmtpSecurity.None, FromAddress = "noreply@example.com" }.Problems());
    }

    [Theory]
    [InlineData("smtp.example.com", 587, SmtpSecurity.StartTls, "not-an-address", "u", "p", "FromAddress")]
    [InlineData("smtp.example.com", 587, SmtpSecurity.StartTls, "noreply@example.com", "u", null, "Username and Email:Smtp:Password go together")]
    [InlineData("smtp.example.com", 0, SmtpSecurity.StartTls, "noreply@example.com", null, null, "Port")]
    [InlineData("smtp.example.com", 25, SmtpSecurity.None, "noreply@example.com", "u", "p", "None only for a server on this machine")]
    public void UnworkableSettings_AreNamed(string host, int port, SmtpSecurity security, string from, string? username, string? password, string expected)
    {
        var problems = new SmtpOptions { Host = host, Port = port, Security = security, FromAddress = from, Username = username, Password = password }.Problems();

        Assert.Contains(problems, p => p.Contains(expected, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("Development", true, typeof(SmtpEmailSender))]
    [InlineData("Staging", true, typeof(SmtpEmailSender))]
    [InlineData("Development", false, typeof(DevelopmentOutbox))]
    [InlineData("Staging", false, typeof(EmailNotConfigured))]
    [InlineData("Production", false, typeof(EmailNotConfigured))]
    public void TheSender_FollowsTheSettings(string environment, bool smtpConfigured, Type expected)
    {
        var settings = new Dictionary<string, string?>();
        if (smtpConfigured)
        {
            settings["Email:Smtp:Host"] = "smtp.example.com";
            settings["Email:Smtp:FromAddress"] = "noreply@example.com";
            settings["Email:Smtp:Username"] = "apikey";
            settings["Email:Smtp:Password"] = "secret";
        }

        var services = new ServiceCollection().AddLogging()
            .AddAlagaEmail(new ConfigurationBuilder().AddInMemoryCollection(settings).Build(), new HostingEnvironment { EnvironmentName = environment })
            .BuildServiceProvider();

        Assert.IsType(expected, services.GetRequiredService<IEmailSender>());
    }

    [Fact]
    public void SettingsThatCantWork_StopTheAppStarting_RatherThanFailingAtTheFirstEmail()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Email:Smtp:Host"] = "smtp.example.com",
        }).Build();

        var failure = Assert.Throws<InvalidOperationException>(() =>
            new ServiceCollection().AddAlagaEmail(configuration, new HostingEnvironment { EnvironmentName = Environments.Production }));

        Assert.Contains("FromAddress", failure.Message);
    }

    /// <summary>
    /// Just enough of SMTP (RFC 5321) to accept mail on 127.0.0.1: EHLO with AUTH PLAIN, MAIL,
    /// RCPT, DATA and QUIT. It never offers STARTTLS. Each connection is recorded.
    /// </summary>
    private sealed class FakeSmtpServer : IAsyncDisposable
    {
        private readonly TcpListener listener = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource stop = new();
        private readonly bool refuseRecipients;
        private readonly List<Task> running = [];

        private FakeSmtpServer(bool refuseRecipients) => this.refuseRecipients = refuseRecipients;

        public int Port => ((IPEndPoint)listener.LocalEndpoint).Port;

        public List<Session> Sessions { get; } = [];

        public static FakeSmtpServer Start(bool refuseRecipients = false)
        {
            var server = new FakeSmtpServer(refuseRecipients);
            server.listener.Start();
            server.running.Add(server.AcceptAsync());
            return server;
        }

        public async ValueTask DisposeAsync()
        {
            await stop.CancelAsync();
            listener.Stop();
            try
            {
                await Task.WhenAll(running.ToArray());
            }
            catch (Exception)
            {
                // Stopping interrupts the accept loop.
            }
        }

        private async Task AcceptAsync()
        {
            while (!stop.IsCancellationRequested)
            {
                var client = await listener.AcceptTcpClientAsync(stop.Token);
                var session = new Session();
                lock (Sessions)
                {
                    Sessions.Add(session);
                }
                running.Add(ServeAsync(client, session));
            }
        }

        private async Task ServeAsync(TcpClient client, Session session)
        {
            using (client)
            {
                var stream = client.GetStream();
                using var reader = new StreamReader(stream, Encoding.ASCII);
                await using var writer = new StreamWriter(stream, Encoding.ASCII) { NewLine = "\r\n", AutoFlush = true };
                await writer.WriteLineAsync("220 fake.smtp.test ESMTP");
                while (await reader.ReadLineAsync() is { } line)
                {
                    var command = line.ToUpperInvariant();
                    if (command.StartsWith("EHLO", StringComparison.Ordinal))
                    {
                        await writer.WriteLineAsync("250-fake.smtp.test");
                        await writer.WriteLineAsync("250 AUTH PLAIN");
                    }
                    else if (command.StartsWith("AUTH PLAIN ", StringComparison.Ordinal))
                    {
                        session.PlainCredentials = Encoding.UTF8.GetString(Convert.FromBase64String(line["AUTH PLAIN ".Length..]));
                        await writer.WriteLineAsync("235 2.7.0 Authentication successful");
                    }
                    else if (command.StartsWith("MAIL FROM:", StringComparison.Ordinal))
                    {
                        session.MailFrom = line["MAIL FROM:".Length..].Split(' ')[0];
                        await writer.WriteLineAsync("250 2.1.0 OK");
                    }
                    else if (command.StartsWith("RCPT TO:", StringComparison.Ordinal))
                    {
                        if (refuseRecipients)
                        {
                            await writer.WriteLineAsync("550 5.1.1 No such user");
                            continue;
                        }
                        session.RecipientsTo.Add(line["RCPT TO:".Length..].Split(' ')[0]);
                        await writer.WriteLineAsync("250 2.1.5 OK");
                    }
                    else if (command == "DATA")
                    {
                        await writer.WriteLineAsync("354 End data with <CR><LF>.<CR><LF>");
                        var data = new StringBuilder();
                        while (await reader.ReadLineAsync() is { } dataLine && dataLine != ".")
                        {
                            // A leading dot is doubled on the wire (RFC 5321 section 4.5.2).
                            data.Append(dataLine.StartsWith("..", StringComparison.Ordinal) ? dataLine[1..] : dataLine).Append("\r\n");
                        }
                        session.Data = data.ToString();
                        await writer.WriteLineAsync("250 2.0.0 Queued");
                    }
                    else if (command == "QUIT")
                    {
                        session.SaidQuit = true;
                        await writer.WriteLineAsync("221 2.0.0 Bye");
                        return;
                    }
                    else if (command is "RSET" or "NOOP")
                    {
                        await writer.WriteLineAsync("250 OK");
                    }
                    else
                    {
                        await writer.WriteLineAsync("502 5.5.2 Not implemented");
                    }
                }
            }
        }

        public sealed class Session
        {
            public string? PlainCredentials { get; set; }

            public string? MailFrom { get; set; }

            public List<string> RecipientsTo { get; } = [];

            public string? Data { get; set; }

            public bool SaidQuit { get; set; }
        }
    }
}
