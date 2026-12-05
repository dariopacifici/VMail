using System.Reflection;
using Avalonia.Controls;

namespace VMail.Views;

public sealed partial class SplashWindow : Window
{
    public SplashWindow()
    {
        InitializeComponent();
        var version = Assembly.GetExecutingAssembly().GetName().Version;
        VersionText.Text = version is null ? string.Empty : $"v{version.Major}.{version.Minor}.{version.Build}";
        Opened += (_, _) => SplashContent.Opacity = 1;
    }

    public void SetStatus(string text) => StatusText.Text = text;
}
