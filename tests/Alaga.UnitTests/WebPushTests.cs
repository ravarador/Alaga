using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Alaga.Web.Push;

namespace Alaga.UnitTests;

/// <summary>
/// Notifications on families' phones (gaps in the plan, task 4): what goes over the wire, against the
/// standards' own example. CI runs these on Windows too, where the staging server encrypts with Windows's
/// own code.
/// </summary>
public class WebPushTests
{
    // RFC 8291, section 5 and appendix A.
    private const string BrowserKey = "BCVxsr7N_eNgVRqvHtD0zTZsEc6-VV-JvLexhqUzORcxaOzi6-AYWXvTBHm4bjyPjs7Vd8pZGH6SRpkNtoIAiw4";
    private const string BrowserSecret = "BTBZMqHH6r4Tts7J_aSIgg";
    private const string SenderPublic = "BP4z9KsN6nGRTbVYI_c7VJSPQTBtkgcy27mlmlMoZIIgDll6e3vCYLocInmYWAmS6TlzAC8wEqKK6PBru3jl7A8";
    private const string SenderPrivate = "yfWPiYE-n46HLnH0KqZOF1fJJU3MYrct3AELtAQ-oRw";

    [Fact]
    public void A_message_is_encrypted_as_in_the_standards_example()
    {
        var point = Base64Url.DecodeFromChars(SenderPublic);
        using var sender = ECDiffieHellman.Create(new ECParameters
        {
            Curve = ECCurve.NamedCurves.nistP256, D = Base64Url.DecodeFromChars(SenderPrivate), Q = new ECPoint { X = point[1..33], Y = point[33..] },
        });

        var message = WebPushMessage.Encrypt(
            "When I grow up, I want to be a watermelon"u8, Target("https://push.example.net/push/JzLQ3raZJfFBR0aqvOMsLrt54w4rJUsV"), sender, Base64Url.DecodeFromChars("DGv6ra1nlYgDCS1FRnbzlw"));

        Assert.Equal(
            "DGv6ra1nlYgDCS1FRnbzlwAAEABBBP4z9KsN6nGRTbVYI_c7VJSPQTBtkgcy27mlmlMoZIIgDll6e3vCYLocInmYWAmS6TlzAC8wEqKK6PBru3jl7A_yl95bQpu6cVPTpK4Mqgkf1CXztLVBSt2Ks3oZwbuwXPXLWyouBWLVWGNWQexSgSxsj_Qulcy4a-fN",
            Base64Url.EncodeToString(message));
    }

    [Fact]
    public void Each_message_has_a_key_and_a_salt_of_its_own_and_fits_what_every_service_takes()
    {
        var target = Target("https://fcm.googleapis.com/fcm/send/abc");
        var text = new byte[WebPushMessage.MaxLength];

        var (first, second) = (WebPushMessage.Encrypt(text, target), WebPushMessage.Encrypt(text, target));

        Assert.Equal(4096, first.Length);
        Assert.NotEqual(first[..86], second[..86]);
        Assert.Throws<ArgumentOutOfRangeException>(() => WebPushMessage.Encrypt(new byte[WebPushMessage.MaxLength + 1], target));
    }

    [Fact]
    public void The_site_signs_who_it_is_for_each_service_and_again_only_after_hours()
    {
        var now = new DateTimeOffset(2026, 12, 23, 14, 0, 0, TimeSpan.Zero);
        using var identity = new WebPushIdentity(WebPushIdentity.NewKey(), "https://alaga.example", now);
        var apple = new Uri("https://web.push.apple.com/QGuQyavXutnMH");

        var header = identity.AuthorizationFor(apple, now);

        var said = header["vapid t=".Length..header.IndexOf(", k=", StringComparison.Ordinal)].Split('.');
        Assert.Equal($", k={identity.PublicKey}", header[header.IndexOf(", k=", StringComparison.Ordinal)..]);
        Assert.Equal("""{"typ":"JWT","alg":"ES256"}""", Encoding.UTF8.GetString(Base64Url.DecodeFromChars(said[0])));
        using var claims = JsonDocument.Parse(Base64Url.DecodeFromChars(said[1]));
        Assert.Equal("https://web.push.apple.com", claims.RootElement.GetProperty("aud").GetString());
        Assert.Equal(now.AddHours(12).ToUnixTimeSeconds(), claims.RootElement.GetProperty("exp").GetInt64());
        Assert.Equal("https://alaga.example", claims.RootElement.GetProperty("sub").GetString());
        var point = Base64Url.DecodeFromChars(identity.PublicKey);
        using var site = ECDsa.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = new ECPoint { X = point[1..33], Y = point[33..] } });
        Assert.True(site.VerifyData(
            Encoding.ASCII.GetBytes($"{said[0]}.{said[1]}"), Base64Url.DecodeFromChars(said[2]), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation));

        Assert.Equal(header, identity.AuthorizationFor(new Uri("https://web.push.apple.com/another-phone"), now.AddHours(5)));
        Assert.NotEqual(header, identity.AuthorizationFor(new Uri("https://fcm.googleapis.com/fcm/send/abc"), now));
        Assert.NotEqual(header, identity.AuthorizationFor(apple, now.AddHours(6)));
    }

    [Theory]
    [InlineData("https://fcm.googleapis.com/fcm/send/abc")]
    [InlineData("https://updates.push.services.mozilla.com/wpush/v2/gAAAA")]
    [InlineData("https://wns2-by3p.notify.windows.com/w/?token=BQYAAA%3d")]
    [InlineData("https://web.push.apple.com/QGuQyavXutnMH")]
    public void The_push_services_of_the_known_browsers_are_fine(string address) =>
        Assert.Equal(address, WebPushTarget.Read(address, BrowserKey, BrowserSecret)?.Address.OriginalString);

    [Theory]
    [InlineData("http://fcm.googleapis.com/fcm/send/abc")]
    [InlineData("https://fcm.googleapis.com:8443/fcm/send/abc")]
    [InlineData("https://someone@fcm.googleapis.com/fcm/send/abc")]
    [InlineData("https://fcm.googleapis.com.example.com/fcm/send/abc")]
    [InlineData("https://example.com/.push.apple.com/abc")]
    [InlineData("https://example.com#.push.apple.com/abc")]
    [InlineData("https://example.com?.notify.windows.com/abc")]
    [InlineData("https://examplepush.apple.com.evil.example/abc")]
    [InlineData("https://localhost/abc")]
    [InlineData("https://169.254.169.254/latest/meta-data")]
    [InlineData("file:///etc/passwd")]
    [InlineData("web.push.apple.com/abc")]
    [InlineData("")]
    [InlineData(null)]
    public void The_site_sends_to_no_other_address(string? address) => Assert.Null(WebPushTarget.Read(address, BrowserKey, BrowserSecret));

    [Fact]
    public void Developments_stand_in_is_one_host_with_its_port()
    {
        Assert.NotNull(WebPushTarget.Read("https://localhost:7001/dev/push/1", BrowserKey, BrowserSecret, "localhost:7001"));
        Assert.Null(WebPushTarget.Read("https://localhost:7002/dev/push/1", BrowserKey, BrowserSecret, "localhost:7001"));
        Assert.Null(WebPushTarget.Read("https://localhost/dev/push/1", BrowserKey, BrowserSecret, "localhost:7001"));
    }

    [Theory]
    [InlineData(SenderPrivate, BrowserSecret)] // 32 bytes, not 65.
    [InlineData(BrowserKey, "BTBZ")]
    [InlineData(BrowserKey, "not base64!")]
    [InlineData(null, BrowserSecret)]
    [InlineData(BrowserKey, null)]
    public void A_browsers_keys_have_to_be_keys(string? key, string? secret) =>
        Assert.Null(WebPushTarget.Read("https://web.push.apple.com/abc", key, secret));

    [Fact]
    public void A_point_that_is_not_on_the_curve_is_no_key()
    {
        var off = Base64Url.DecodeFromChars(BrowserKey);
        off[^1] ^= 1;

        Assert.Null(WebPushTarget.Read("https://web.push.apple.com/abc", Base64Url.EncodeToString(off), BrowserSecret));
    }

    private static WebPushTarget Target(string address) =>
        new(new Uri(address), Base64Url.DecodeFromChars(BrowserKey), Base64Url.DecodeFromChars(BrowserSecret));
}
