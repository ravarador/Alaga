using Alaga.Shared.Classroom;
using Android.App;
using Android.Content;
using AndroidX.Core.App;
using Firebase.Messaging;

namespace Alaga.Mobile;

/// <summary>
/// Firebase Cloud Messaging in the app (Milestone 1.7, task 6), by the app's Firebase installation
/// ID, which Firebase recommends over registration tokens ("Set up a Firebase Cloud Messaging client
/// app on Android", checked Dec 5, 2026; the manifest turns it on).
/// <list type="bullet">
/// <item><see cref="OnRegistered"/>: Firebase calls it at start-up and whenever the ID changes; the
/// ID goes to the website, which keeps it against the registered tablet.</item>
/// <item><see cref="OnMessageReceived"/>: called only while the app is in front (otherwise Android
/// shows the notification itself). The app shows it too, since the tablet may be on its lock screen,
/// and an unlocked room screen loads again.</item>
/// </list>
/// </summary>
[Service(Exported = false)]
[IntentFilter(["com.google.firebase.MESSAGING_EVENT"])]
public sealed class AlagaMessagingService : FirebaseMessagingService
{
    /// <summary>The notification channel for messages from families; the manifest makes it Firebase's default.</summary>
    public const string ChannelId = "alaga-messages";

    private const int NotificationId = 1;

    public override void OnRegistered(string installationId)
    {
        base.OnRegistered(installationId);
        if (IPlatformApplication.Current?.Services.GetService<AppDevice>() is { } device && !string.IsNullOrWhiteSpace(installationId))
        {
            _ = SendAsync(device, installationId);
        }
    }

    public override void OnMessageReceived(RemoteMessage message)
    {
        base.OnMessageReceived(message);
        if (message.GetNotification() is { } note)
        {
            Show(this, note.Title, note.Body);
        }
        if (IPlatformApplication.Current?.Services.GetService<ClassroomPushes>() is { } pushes)
        {
            _ = pushes.ArrivedAsync();
        }
    }

    /// <summary>Makes the channel; Android keeps it, so calling again changes nothing (API 26 and later).</summary>
    public static void CreateChannel(Context context)
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(26))
        {
            return;
        }
        var channel = new NotificationChannel(ChannelId, "Messages from families", NotificationImportance.High)
        {
            Description = "A family wrote to the centre. The tablet shows the message once unlocked.",
        };
        ((NotificationManager)context.GetSystemService(NotificationService)!).CreateNotificationChannel(channel);
    }

    private static async Task SendAsync(AppDevice device, string installationId)
    {
        try
        {
            await device.SetPushIdAsync(installationId);
        }
        catch (Exception)
        {
            // Kept on the device: it goes with the next start-up or registration.
        }
    }

    private static void Show(Context context, string? title, string? body)
    {
        if (NotificationManagerCompat.From(context) is not { } notifications || !notifications.AreNotificationsEnabled())
        {
            return;
        }
        CreateChannel(context);
        var open = context.PackageManager?.GetLaunchIntentForPackage(context.PackageName!);
        var tap = open is null ? null : PendingIntent.GetActivity(context, 0, open, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);
        var builder = new NotificationCompat.Builder(context, ChannelId);
        builder.SetSmallIcon(Resource.Mipmap.appicon);
        builder.SetContentTitle(title);
        builder.SetContentText(body);
        builder.SetPriority(NotificationCompat.PriorityHigh);
        builder.SetAutoCancel(true);
        builder.SetContentIntent(tap);
        if (builder.Build() is { } notification)
        {
            notifications.Notify(NotificationId, notification);
        }
    }
}
