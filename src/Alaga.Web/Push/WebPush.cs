using System.Buffers.Binary;
using System.Buffers.Text;
using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Alaga.Web.Push;

/// <summary>Where a browser takes its notifications, as it gave it when they were turned on.</summary>
/// <param name="Address">The push service's address for this one browser. Whoever knows it can't send to it without the site's own key.</param>
/// <param name="PublicKey">The browser's key: an uncompressed point on P-256.</param>
/// <param name="Secret">The browser's authentication secret.</param>
public sealed record WebPushTarget(Uri Address, byte[] PublicKey, byte[] Secret)
{
    /// <summary>When the browser gave it, in real time: it takes notifications only from the key the site had then.</summary>
    public DateTimeOffset SinceUtc { get; init; }

    public const int PublicKeyLength = 65;

    public const int SecretLength = 16;

    public const int MaxAddressLength = 1000;

    /// <summary>
    /// What a browser gave, or null when it can't be one. The website sends to this address by itself, so
    /// it has to belong to a push service that is known: anybody could write any address in the form.
    /// </summary>
    /// <param name="extraHost">A host that is fine too: development's stand-in for a push service.</param>
    public static WebPushTarget? Read(string? address, string? publicKey, string? secret, string? extraHost = null)
    {
        if (address is not { Length: > 0 and <= MaxAddressLength } || !Uri.TryCreate(address, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps || uri.UserInfo.Length > 0 || !IsPushService(uri, extraHost)
            || Bytes(publicKey, PublicKeyLength) is not { } key || Bytes(secret, SecretLength) is not { } shared)
        {
            return null;
        }
        try
        {
            using var browser = WebPushMessage.KeyOf(key);
        }
        catch (CryptographicException)
        {
            // Not a point on the curve.
            return null;
        }
        return new WebPushTarget(uri, key, shared) { SinceUtc = DateTimeOffset.UtcNow };
    }

    /// <summary>
    /// The push services of Chrome and the browsers made from it, of Firefox, of Edge and of Safari. Read
    /// from the parsed address, never from its text: "example.com#.push.apple.com" ends like Apple's and isn't.
    /// </summary>
    private static bool IsPushService(Uri address, string? extraHost) =>
        address.IsDefaultPort
            ? address.IdnHost is var host
                && (host.Equals("fcm.googleapis.com", StringComparison.OrdinalIgnoreCase)
                    || host.EndsWith(".push.services.mozilla.com", StringComparison.OrdinalIgnoreCase)
                    || host.EndsWith(".notify.windows.com", StringComparison.OrdinalIgnoreCase)
                    || host.EndsWith(".push.apple.com", StringComparison.OrdinalIgnoreCase)
                    || host.Equals(extraHost, StringComparison.OrdinalIgnoreCase))
            : address.Authority.Equals(extraHost, StringComparison.OrdinalIgnoreCase);

    private static byte[]? Bytes(string? text, int length)
    {
        if (text is null || text.Length > 4 * PublicKeyLength || !Base64Url.IsValid(text))
        {
            return null;
        }
        var bytes = Base64Url.DecodeFromChars(text);
        return bytes.Length == length ? bytes : null;
    }
}

/// <summary>
/// Encrypts a notification for one browser, as RFC 8291 asks (the "aes128gcm" coding of RFC 8188, in one
/// record): Google, Apple, Mozilla and Microsoft carry it to the phone and can't read it.
/// </summary>
public static class WebPushMessage
{
    /// <summary>A push service has to take 4,096 bytes, which leaves this many for the text (RFC 8291, section 4).</summary>
    public const int MaxLength = 3993;

    private const int RecordSize = 4096;

    private const int SaltLength = 16;

    private const int TagLength = 16;

    public static byte[] Encrypt(ReadOnlySpan<byte> text, WebPushTarget target)
    {
        using var once = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        return Encrypt(text, target, once, RandomNumberGenerator.GetBytes(SaltLength));
    }

    /// <param name="once">A key pair made for this message alone.</param>
    /// <param name="salt">Sixteen random bytes for this message alone.</param>
    public static byte[] Encrypt(ReadOnlySpan<byte> text, WebPushTarget target, ECDiffieHellman once, byte[] salt)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(once);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(text.Length, MaxLength);
        ArgumentNullException.ThrowIfNull(salt);
        ArgumentOutOfRangeException.ThrowIfNotEqual(salt.Length, SaltLength);

        var publicKey = PointOf(once.ExportParameters(includePrivateParameters: false));
        using var browser = KeyOf(target.PublicKey);
        byte[] both = [.. "WebPush: info\0"u8, .. target.PublicKey, .. publicKey];
        var shared = HKDF.DeriveKey(HashAlgorithmName.SHA256, once.DeriveRawSecretAgreement(browser.PublicKey), 32, target.Secret, both);
        var key = HKDF.DeriveKey(HashAlgorithmName.SHA256, shared, 16, salt, "Content-Encoding: aes128gcm\0"u8.ToArray());
        var nonce = HKDF.DeriveKey(HashAlgorithmName.SHA256, shared, 12, salt, "Content-Encoding: nonce\0"u8.ToArray());

        // Salt, record size, and our key with its length; then the text, with the mark of a last record, and its tag.
        var header = SaltLength + sizeof(uint) + 1 + publicKey.Length;
        var message = new byte[header + text.Length + 1 + TagLength];
        salt.CopyTo(message, 0);
        BinaryPrimitives.WriteUInt32BigEndian(message.AsSpan(SaltLength), RecordSize);
        message[SaltLength + sizeof(uint)] = (byte)publicKey.Length;
        publicKey.CopyTo(message, SaltLength + sizeof(uint) + 1);
        byte[] record = [.. text, 2];
        using var cipher = new AesGcm(key, TagLength);
        cipher.Encrypt(nonce, record, message.AsSpan(header, record.Length), message.AsSpan(header + record.Length));
        return message;
    }

    /// <summary>A browser's key from its 65 bytes. Throws <see cref="CryptographicException"/> when they are no point on the curve.</summary>
    internal static ECDiffieHellman KeyOf(byte[] point)
    {
        if (point.Length != WebPushTarget.PublicKeyLength || point[0] != 4)
        {
            throw new CryptographicException("Not an uncompressed point on P-256.");
        }
        try
        {
            return ECDiffieHellman.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = new ECPoint { X = point[1..33], Y = point[33..] } });
        }
        catch (PlatformNotSupportedException e)
        {
            // Windows says this of a point that isn't on the curve; Linux throws a CryptographicException itself.
            throw new CryptographicException("Not a point on P-256.", e);
        }
    }

    /// <summary>A key as browsers and push services write it: 4, then both coordinates.</summary>
    internal static byte[] PointOf(ECParameters key) => [4, .. key.Q.X!, .. key.Q.Y!];
}

/// <summary>
/// The site's own key, which tells push services who sends (RFC 8292, "VAPID"). A browser turns
/// notifications on for this key alone, so nobody else can send to it.
/// </summary>
public sealed class WebPushIdentity : IDisposable
{
    /// <summary>How long a signed claim is good for. Push services take at most 24 hours.</summary>
    private static readonly TimeSpan ClaimFor = TimeSpan.FromHours(12);

    /// <summary>When a new one is signed. Apple asks for no more than one an hour.</summary>
    private static readonly TimeSpan RenewAfter = TimeSpan.FromHours(6);

    private readonly ECDsa key;
    private readonly string contact;
    private readonly ConcurrentDictionary<string, (string Header, DateTimeOffset SignedAt)> claims = new(StringComparer.Ordinal);

    /// <param name="privateKey">As <see cref="NewKey"/> made it.</param>
    /// <param name="contact">Whom a push service can turn to about the site: its "https:" address or a "mailto:" one.</param>
    /// <param name="madeAtUtc">When the key was made, in real time.</param>
    public WebPushIdentity(byte[] privateKey, string contact, DateTimeOffset madeAtUtc)
    {
        this.contact = contact;
        MadeAtUtc = madeAtUtc;
        key = ECDsa.Create();
        key.ImportPkcs8PrivateKey(privateKey, out _);
        PublicKey = Base64Url.EncodeToString(WebPushMessage.PointOf(key.ExportParameters(includePrivateParameters: false)));
    }

    /// <summary>What a page gives the browser when notifications are turned on.</summary>
    public string PublicKey { get; }

    public DateTimeOffset MadeAtUtc { get; }

    public static byte[] NewKey()
    {
        using var made = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        return made.ExportPkcs8PrivateKey();
    }

    /// <summary>The "Authorization" header for one push service, signed again only every few hours.</summary>
    /// <param name="now">The real time, never a demo clock's: the push service compares it with its own.</param>
    public string AuthorizationFor(Uri address, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(address);
        var service = address.GetLeftPart(UriPartial.Authority);
        if (!claims.TryGetValue(service, out var claim) || now - claim.SignedAt >= RenewAfter)
        {
            claim = (Sign(service, now + ClaimFor), now);
            claims[service] = claim;
        }
        return claim.Header;
    }

    private string Sign(string service, DateTimeOffset until)
    {
        var said = $"{Encoded("""{"typ":"JWT","alg":"ES256"}""")}.{Encoded(JsonSerializer.Serialize(new { aud = service, exp = until.ToUnixTimeSeconds(), sub = contact }))}";
        var signature = key.SignData(Encoding.ASCII.GetBytes(said), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        return $"vapid t={said}.{Base64Url.EncodeToString(signature)}, k={PublicKey}";
    }

    private static string Encoded(string text) => Base64Url.EncodeToString(Encoding.UTF8.GetBytes(text));

    public void Dispose() => key.Dispose();
}

/// <summary>How soon a phone has to show a notification: one that can wait lets a phone with a low battery sleep on (RFC 8030, section 5.3).</summary>
public enum WebPushUrgency
{
    Normal,
    High,
}

/// <summary>A notification on its way to one browser.</summary>
/// <param name="Text">What the browser gets, at most <see cref="WebPushMessage.MaxLength"/> bytes. It is encrypted before it leaves.</param>
/// <param name="KeepFor">How long the push service keeps it for a phone that is off.</param>
public sealed record WebPush(WebPushTarget Target, byte[] Text, WebPushUrgency Urgency, TimeSpan KeepFor);

/// <summary>Sends one notification to one browser (gaps in the plan, task 4).</summary>
public interface IWebPushSender
{
    Task<PushOutcome> SendAsync(WebPush push, CancellationToken cancellationToken = default);
}

/// <summary>
/// Sends to the browser's own push service, as RFC 8030 sets out: no account with Google, Apple, Mozilla or
/// Microsoft is needed. A busy service is asked again by the site's standard way of calling others.
/// </summary>
public sealed class WebPushSender(HttpClient http, WebPushKeys keys, ILogger<WebPushSender> logger) : IWebPushSender
{
    public async Task<PushOutcome> SendAsync(WebPush push, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(push);
        var identity = await keys.IdentityAsync(cancellationToken);
        if (push.Target.SinceUtc < identity.MadeAtUtc)
        {
            // Turned on with a key the site no longer has: the push service would refuse every one.
            return PushOutcome.Gone;
        }
        using var request = new HttpRequestMessage(HttpMethod.Post, push.Target.Address)
        {
            Content = new ByteArrayContent(WebPushMessage.Encrypt(push.Text, push.Target)),
        };
        request.Content.Headers.ContentType = new("application/octet-stream");
        request.Content.Headers.ContentEncoding.Add("aes128gcm");
        request.Headers.TryAddWithoutValidation("Authorization", identity.AuthorizationFor(push.Target.Address, DateTimeOffset.UtcNow));
        request.Headers.TryAddWithoutValidation("TTL", ((int)push.KeepFor.TotalSeconds).ToString(System.Globalization.CultureInfo.InvariantCulture));
        request.Headers.TryAddWithoutValidation("Urgency", push.Urgency == WebPushUrgency.High ? "high" : "normal");
        try
        {
            using var answer = await http.SendAsync(request, cancellationToken);
            if (answer.IsSuccessStatusCode)
            {
                return PushOutcome.Sent;
            }
            // 404 and 410: notifications were turned off in the browser, or it is gone.
            if (answer.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone)
            {
                return PushOutcome.Gone;
            }
            var why = await answer.Content.ReadAsStringAsync(cancellationToken);
            logger.LogWarning("{Service} refused a notification: {Status} {Why}", push.Target.Address.Host, (int)answer.StatusCode, why.Length > 300 ? why[..300] : why);
        }
        catch (Exception e) when (e is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(e, "A notification didn't reach {Service}", push.Target.Address.Host);
        }
        return PushOutcome.NotSent;
    }
}
