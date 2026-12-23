using System.Reflection;
using Alaga.Shared.Classroom;
using Microsoft.Extensions.Logging;

namespace Alaga.Mobile;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder();
        builder
            .UseMauiApp<App>()
            .ConfigureFonts(fonts =>
            {
                fonts.AddFont("OpenSans-Regular.ttf", "OpenSansRegular");
            });

        builder.Services.AddMauiBlazorWebView();

        // Milestone 1.7, task 3: the classroom tablet. The device credential and the copy's key are in
        // SecureStorage; the day, the unsent entries and the PINs for offline unlock are files in the
        // app's data folder, encrypted with that key.
        IDeviceSecrets secrets = new SecureStorageSecrets();
        builder.Services.AddSingleton(secrets);
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddSingleton<IClassroomDeviceCopy>(new FileClassroomDeviceCopy(
            Path.Combine(FileSystem.AppDataDirectory, "classroom"),
            _ => DeviceCopyKey.GetOrCreateAsync(secrets)));
        builder.Services.AddSingleton(services => new AppDevice(
            secrets,
            services.GetRequiredService<IClassroomDeviceCopy>(),
            TimeProvider.System,
            site => new HttpClient { BaseAddress = site, Timeout = TimeSpan.FromSeconds(30) },
            TabletSetup.ParseSite(DefaultSite()),
            // Android's window belongs to the main thread.
            keepScreenOn: on => MainThread.BeginInvokeOnMainThread(() => DeviceDisplay.Current.KeepScreenOn = on)));
        // Task 6: push notifications that reach the open app tell the room screen to load again.
        builder.Services.AddSingleton<ClassroomPushes>();
        // The room screen is made after an unlock, when the device has its website's client.
        builder.Services.AddTransient<IClassroomStore>(services =>
        {
            var device = services.GetRequiredService<AppDevice>();
            return new ApiClassroomStore(
                device.Http ?? throw new InvalidOperationException("The tablet isn't set up."), device,
                services.GetRequiredService<ClassroomPushes>());
        });

#if DEBUG
        builder.Services.AddBlazorWebViewDeveloperTools();
        builder.Logging.AddDebug();
#endif

        return builder.Build();
    }

    /// <summary>The website the setup screen offers: the build's AlagaSite property, if one was given.</summary>
    private static string? DefaultSite() =>
        typeof(MauiProgram).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == "AlagaSite")?.Value;
}
