namespace Alaga.Mobile;

public partial class MainPage : ContentPage
{
    private bool askedForNotifications;

    public MainPage()
    {
        InitializeComponent();
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (askedForNotifications)
        {
            return;
        }
        askedForNotifications = true;
#if ANDROID
        // Task 6: Android 13 and later show the app's notifications only once the person allows them
        // (Firebase, "Set up a Firebase Cloud Messaging client app on Android"). MAUI's documentation
        // says to ask once the first page has appeared. A "no" leaves the app working without them.
        try
        {
            if (await Permissions.CheckStatusAsync<Permissions.PostNotifications>() != PermissionStatus.Granted)
            {
                await Permissions.RequestAsync<Permissions.PostNotifications>();
            }
        }
        catch (Exception)
        {
            // Not being able to ask isn't a reason to stop the app.
        }
#endif
    }
}
