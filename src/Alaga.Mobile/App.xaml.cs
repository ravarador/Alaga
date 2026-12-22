namespace Alaga.Mobile;

public partial class App : Application
{
    public App()
    {
        InitializeComponent();
    }

    protected override Window CreateWindow(IActivationState? activationState)
    {
        // The status bar lies on the page's teal, so its clock and icons are white in light and dark mode.
        return new Window(new MainPage()) { Title = "Alaga", StatusBarTheme = StatusBarTheme.Dark };
    }
}
