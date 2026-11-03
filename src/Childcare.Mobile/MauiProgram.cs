using Childcare.Shared.Status;
using Microsoft.Extensions.Logging;

namespace Childcare.Mobile;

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

        // The mobile app connects to the API in Milestone 1.7; until then the home page shows "API not reachable".
        builder.Services.AddSingleton<IPlatformStatusClient, OfflinePlatformStatusClient>();

#if DEBUG
        builder.Services.AddBlazorWebViewDeveloperTools();
        builder.Logging.AddDebug();
#endif

        return builder.Build();
    }
}
