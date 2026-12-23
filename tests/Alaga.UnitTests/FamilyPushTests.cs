using System.Text;
using System.Text.Json;
using Alaga.Data.Entities;
using Alaga.Web.Localization;
using Alaga.Web.Push;
using Alaga.Web.Reports;

namespace Alaga.UnitTests;

/// <summary>Notifications on families' phones (gaps in the plan, task 4): what they say, in which form, and what a phone is called.</summary>
public class FamilyPushTests
{
    [Fact]
    public void A_notification_is_one_that_Safari_shows_by_itself()
    {
        var note = new FamilyNote("Garderie Les Étoiles", "Nouveau message au sujet de Zoé", "/app/family/1/messages", "message-1");

        var message = note.ToPushMessage("https://alaga.example/", "fr");

        // As they are, not as "\u00C9": a message holds only so many bytes.
        Assert.Contains("Les Étoiles", Encoding.UTF8.GetString(message), StringComparison.Ordinal);
        using var json = JsonDocument.Parse(message);
        Assert.Equal(8030, json.RootElement.GetProperty("web_push").GetInt32());
        var shown = json.RootElement.GetProperty("notification");
        Assert.Equal("Garderie Les Étoiles", shown.GetProperty("title").GetString());
        Assert.Equal("Nouveau message au sujet de Zoé", shown.GetProperty("body").GetString());
        Assert.Equal("https://alaga.example/app/family/1/messages", shown.GetProperty("navigate").GetString());
        Assert.Equal("fr", shown.GetProperty("lang").GetString());
        Assert.Equal("message-1", shown.GetProperty("tag").GetString());
        Assert.True(shown.GetProperty("renotify").GetBoolean());
        Assert.Equal("https://alaga.example/icons/icon-192.png", shown.GetProperty("icon").GetString());
        Assert.Equal("https://alaga.example/icons/badge-96.png", shown.GetProperty("badge").GetString());
    }

    [Fact]
    public void The_longest_one_there_can_be_still_fits()
    {
        // A centre's name and an announcement's title can have 200 characters each, here of three bytes.
        // A host's name has at most 253.
        var note = new FamilyNote(new string('幼', 200), new string('児', 400), "/app/family/" + new string('a', 120), new string('t', 60));
        var site = "https://" + string.Join('.', Enumerable.Repeat(new string('s', 62), 4)) + "/";

        Assert.InRange(note.ToPushMessage(site, "en").Length, 1, WebPushMessage.MaxLength);
    }

    [Theory]
    [InlineData("Mozilla/5.0 (iPhone; CPU iPhone OS 18_7 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/26.0 Mobile/15E148 Safari/604.1", true, "iPhone")]
    [InlineData("Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/26.0 Safari/605.1.15", true, "iPad")]
    [InlineData("Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/26.0 Safari/605.1.15", false, "Safari on Mac")]
    [InlineData("Mozilla/5.0 (Linux; Android 10; K) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/143.0.0.0 Mobile Safari/537.36", true, "Chrome on Android")]
    [InlineData("Mozilla/5.0 (Linux; Android 14; SAMSUNG SM-S911W) AppleWebKit/537.36 (KHTML, like Gecko) SamsungBrowser/28.0 Chrome/130.0.0.0 Mobile Safari/537.36", true, "Samsung Internet on Android")]
    [InlineData("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/143.0.0.0 Safari/537.36 Edg/143.0.0.0", true, "Edge on Windows")]
    [InlineData("Mozilla/5.0 (Windows NT 10.0; Win64; x64; rv:145.0) Gecko/20100101 Firefox/145.0", false, "Firefox on Windows")]
    [InlineData("Mozilla/5.0 (X11; Linux x86_64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/143.0.0.0 Safari/537.36", false, "Chrome on Linux")]
    [InlineData("something else", false, "Browser")]
    [InlineData(null, false, "Browser")]
    public void A_phone_or_browser_has_a_name_its_owner_knows(string? userAgent, bool touch, string name) =>
        Assert.Equal(name, DeviceNames.From(userAgent, touch));

    [Theory]
    [InlineData("Chrome on Windows", "Chrome sur Windows")]
    [InlineData("iPhone", "iPhone")]
    [InlineData("Browser", "Navigateur")]
    public void Its_name_is_in_the_language_of_the_page(string name, string french)
    {
        Assert.Equal(name, Languages.In(Languages.English, () => DeviceNames.InWords(name)));
        Assert.Equal(french, Languages.In(Languages.French, () => DeviceNames.InWords(name)));
    }

    [Fact]
    public void The_email_says_what_a_parent_doesnt_hear_about_any_more()
    {
        FamilyNews[] missed = [FamilyNews.DailyReport, FamilyNews.Photos];

        var english = Languages.In(Languages.English, () => FamilyPushing.StoppedEmail("ana@example.test", "Chrome on Windows", missed, "https://alaga.example/app/family/email"));

        Assert.Equal("Alaga's notifications stopped: Chrome on Windows", english.Subject);
        Assert.Contains("so you don't hear about them any more: daily reports, new photos.", english.Body, StringComparison.Ordinal);
        Assert.Contains("in Alaga:", english.Body, StringComparison.Ordinal);
        Assert.Equal("https://alaga.example/app/family/email", english.Link);

        var french = Languages.In(Languages.French, () => FamilyPushing.StoppedEmail("ana@example.test", "Chrome on Windows", missed, null));

        Assert.Equal("Les notifications d'Alaga ont cessé : Chrome sur Windows", french.Subject);
        Assert.Contains("vous ne recevez plus rien à leur sujet : rapports quotidiens, nouvelles photos.", french.Body, StringComparison.Ordinal);
        Assert.Contains("choisissez Courriels et notifications sous Mes enfants", french.Body, StringComparison.Ordinal);
        Assert.Null(french.Link);
    }
}
