using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using VMail.Services;
using VMail.ViewModels;
using VMail.Views;

namespace VMail;

public sealed class App : Application
{
    private static readonly TimeSpan MinimumSplashTime = TimeSpan.FromSeconds(2.2);

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // Keep the app alive while the splash is the only window.
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var splash = new SplashWindow();
            splash.Show();
            _ = StartAsync(desktop, splash);
        }

        base.OnFrameworkInitializationCompleted();
    }

    private static async Task StartAsync(IClassicDesktopStyleApplicationLifetime desktop, SplashWindow splash)
    {
        var started = DateTime.UtcNow;

        splash.SetStatus("Connessione a KDE Wallet…");
        ICredentialStore credentialStore =
            (ICredentialStore?)await KWalletCredentialStore.TryCreateAsync() ?? new SessionCredentialStore();

        var mailService = new MailService();
        var viewModel = new MainWindowViewModel(new SettingsStore(), credentialStore, mailService);

        splash.SetStatus("Caricamento impostazioni…");
        var remaining = MinimumSplashTime - (DateTime.UtcNow - started);
        if (remaining > TimeSpan.Zero)
        {
            await Task.Delay(remaining);
        }

        var window = new MainWindow { DataContext = viewModel };
        desktop.MainWindow = window;
        desktop.ShutdownMode = ShutdownMode.OnMainWindowClose;
        window.Closed += async (_, _) =>
        {
            await mailService.DisposeAsync();
            (credentialStore as IDisposable)?.Dispose();
        };

        window.Show();
        splash.Close();

        // Auto sign-in with the password stored in KWallet (if any).
        await viewModel.InitializeAsync();
    }
}
