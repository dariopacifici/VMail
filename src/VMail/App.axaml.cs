using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Platform;
using Avalonia.Threading;
using VMail.Services;
using VMail.ViewModels;
using VMail.Views;

namespace VMail;

public sealed class App : Application
{
    private static readonly TimeSpan MinimumSplashTime = TimeSpan.FromSeconds(2.2);

    private IClassicDesktopStyleApplicationLifetime? _desktop;
    private MainWindow? _window;
    private MainWindowViewModel? _viewModel;
    private bool _trayAvailable;
    private bool _quitting;
    private bool _trayHintShown;

    /// <summary>Single-instance guard created in Program.Main.</summary>
    public static SingleInstance? Instance { get; set; }

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            _desktop = desktop;
            // Keep running while only the splash, or only the tray icon, is visible.
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var splash = new SplashWindow();
            splash.Show();
            _ = StartAsync(desktop, splash);
        }

        base.OnFrameworkInitializationCompleted();
    }

    private async Task StartAsync(IClassicDesktopStyleApplicationLifetime desktop, SplashWindow splash)
    {
        var started = DateTime.UtcNow;

        splash.SetStatus("Apertura del portachiavi…");
        var credentialStore = await CredentialStoreFactory.CreateAsync();
        _trayAvailable = await TraySupport.IsAvailableAsync();
        AppPaths.CleanTempAttachments();
        if (OperatingSystem.IsWindows())
        {
            DesktopNotifier.RegisterWindowsAppId(Path.Combine(AppContext.BaseDirectory, "vmail.png"));
        }

        var mailService = new MailService();
        _viewModel = new MainWindowViewModel(new SettingsStore(), credentialStore, mailService);
        _viewModel.NotificationRequested += DesktopNotifier.Show;

        splash.SetStatus("Caricamento impostazioni…");
        var remaining = MinimumSplashTime - (DateTime.UtcNow - started);
        if (remaining > TimeSpan.Zero)
        {
            await Task.Delay(remaining);
        }

        _window = new MainWindow { DataContext = _viewModel };
        desktop.MainWindow = _window;
        _window.Closing += OnWindowClosing;
        desktop.Exit += async (_, _) =>
        {
            await mailService.DisposeAsync();
            (credentialStore as IDisposable)?.Dispose();
            Instance?.Dispose();
        };

        if (_trayAvailable)
        {
            CreateTrayIcon();
        }

        if (Instance is not null)
        {
            Instance.ActivationRequested += () => Dispatcher.UIThread.Post(ShowMainWindow);
        }

        // macOS: clicking the Dock icon while the window is hidden brings it back.
        if (TryGetFeature(typeof(IActivatableLifetime)) is IActivatableLifetime activatable)
        {
            activatable.Activated += (_, e) =>
            {
                if (e.Kind == ActivationKind.Reopen)
                {
                    ShowMainWindow();
                }
            };
        }

        _window.Show();
        splash.Close();

        // Auto sign-in with the password stored in the system keychain (if any).
        await _viewModel.InitializeAsync();
    }

    private void OnWindowClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_quitting)
        {
            // Shutdown in progress (started by Quit): let the window close.
            return;
        }

        if (!_trayAvailable)
        {
            Quit();
            return;
        }

        // Like other mail clients: closing hides to the tray / menu bar, so snoozed and scheduled
        // messages keep being handled.
        e.Cancel = true;
        _window?.Hide();
        if (!_trayHintShown)
        {
            _trayHintShown = true;
            DesktopNotifier.Show("VMail è ancora attivo",
                (OperatingSystem.IsMacOS() ? "Continua nella barra dei menu" : "Continua nell'area di notifica") + " per gestire i messaggi posticipati e programmati. Usa «Esci» dal menu dell'icona per chiuderlo.");
        }
    }

    private void CreateTrayIcon()
    {
        var open = new NativeMenuItem("Apri VMail");
        open.Click += (_, _) => ShowMainWindow();
        var compose = new NativeMenuItem("Scrivi un messaggio");
        compose.Click += (_, _) =>
        {
            ShowMainWindow();
            _viewModel?.OpenComposeCommand.Execute(null);
        };
        var refresh = new NativeMenuItem("Aggiorna");
        refresh.Click += (_, _) => _viewModel?.RefreshCommand.Execute(null);
        var quit = new NativeMenuItem("Esci");
        quit.Click += (_, _) => Quit();

        var tray = new TrayIcon
        {
            Icon = new WindowIcon(AssetLoader.Open(new Uri("avares://VMail/Assets/vmail.png"))),
            ToolTipText = "VMail — Client for Gmail",
            Menu = [open, compose, refresh, new NativeMenuItemSeparator(), quit],
            IsVisible = true
        };
        tray.Clicked += (_, _) =>
        {
            if (_window is { IsVisible: true, IsActive: true })
            {
                _window.Hide();
            }
            else
            {
                ShowMainWindow();
            }
        };

        TrayIcon.SetIcons(this, [tray]);
    }

    private void ShowMainWindow()
    {
        if (_window is null)
        {
            return;
        }

        _window.Show();
        if (_window.WindowState == WindowState.Minimized)
        {
            _window.WindowState = WindowState.Normal;
        }

        _window.Activate();
    }

    private void Quit()
    {
        // Shutdown closes the window, which raises Closing again: never re-enter.
        if (_quitting)
        {
            return;
        }

        _quitting = true;
        TrayIcon.GetIcons(this)?.Clear();
        var desktop = _desktop;
        _desktop = null;
        desktop?.Shutdown();
    }
}
