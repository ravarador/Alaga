using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text.Json;

namespace Alaga.Tests;

/// <summary>
/// A browser that takes notifications, as far as the site can tell: the address and the keys it gives, and
/// the reading of what comes, which only it can do (RFC 8291). Written apart from the site's own code, so
/// the two check each other.
/// </summary>
public sealed class TestBrowser : IDisposable
{
    private const int HeaderLength = 86;

    private readonly ECDiffieHellman key = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
    private readonly byte[] point;
    private readonly byte[] secret = RandomNumberGenerator.GetBytes(16);

    public TestBrowser(string address)
    {
        Address = address;
        var q = key.ExportParameters(includePrivateParameters: false).Q;
        point = [4, .. q.X!, .. q.Y!];
    }

    public string Address { get; }

    public string PublicKey => Base64Url.EncodeToString(point);

    public string Secret => Base64Url.EncodeToString(secret);

    /// <summary>What a push service handed on: salt, record size and the sender's key, then one encrypted record.</summary>
    public JsonElement Read(byte[] message)
    {
        ArgumentNullException.ThrowIfNull(message);
        var (salt, theirs, record) = (message[..16], message[21..HeaderLength], message[HeaderLength..]);
        Assert.Equal(65, message[20]);
        using var sender = ECDiffieHellman.Create(new ECParameters
        {
            Curve = ECCurve.NamedCurves.nistP256, Q = new ECPoint { X = theirs[1..33], Y = theirs[33..] },
        });
        var shared = HKDF.DeriveKey(HashAlgorithmName.SHA256, key.DeriveRawSecretAgreement(sender.PublicKey), 32, secret, [.. "WebPush: info\0"u8, .. point, .. theirs]);
        var text = new byte[record.Length - 16];
        using var cipher = new AesGcm(HKDF.DeriveKey(HashAlgorithmName.SHA256, shared, 16, salt, "Content-Encoding: aes128gcm\0"u8.ToArray()), 16);
        cipher.Decrypt(
            HKDF.DeriveKey(HashAlgorithmName.SHA256, shared, 12, salt, "Content-Encoding: nonce\0"u8.ToArray()), record.AsSpan(0, text.Length), record.AsSpan(text.Length), text);
        Assert.Equal(2, text[^1]);
        return JsonSerializer.Deserialize<JsonElement>(text.AsSpan(0, text.Length - 1));
    }

    public void Dispose() => key.Dispose();
}
