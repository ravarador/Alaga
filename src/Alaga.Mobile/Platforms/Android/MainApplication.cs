using Android.App;
using Android.Runtime;

namespace Alaga.Mobile;

[Application]
public class MainApplication : MauiApplication
{
    public MainApplication(IntPtr handle, JniHandleOwnership ownership)
        : base(handle, ownership)
    {
    }

    protected override MauiApp CreateMauiApp() => MauiProgram.CreateMauiApp();

    public override void OnCreate()
    {
        base.OnCreate();
        // Task 6: the channel Firebase shows family-message notifications in while the app is closed.
        AlagaMessagingService.CreateChannel(this);
    }
}
