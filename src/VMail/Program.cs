using Avalonia;
using VMail.Services;

namespace VMail;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        // A second launch only brings the running VMail (maybe hidden in the tray) to the front.
        using var instance = SingleInstance.TryAcquire();
        if (instance is null)
        {
            return;
        }

        App.Instance = instance;
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
