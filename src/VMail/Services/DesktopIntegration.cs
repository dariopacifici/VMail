using System.Diagnostics;
using System.Net.Sockets;
using System.Text;

namespace VMail.Services;

/// <summary>
/// Native desktop notifications: notify-send on Linux (Plasma/GNOME), Notification Center on
/// macOS (osascript) and toast notifications on Windows 10/11.
/// </summary>
public static class DesktopNotifier
{
    /// <summary>AppUserModelID registered for toast notifications on Windows.</summary>
    public const string WindowsAppId = "dpDev.VMail";

    public static void Show(string title, string body)
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                ShowWindows(title, body);
            }
            else if (OperatingSystem.IsMacOS())
            {
                var start = new ProcessStartInfo("osascript") { UseShellExecute = false };
                foreach (var line in new[]
                         {
                             "on run argv", "display notification (item 2 of argv) with title (item 1 of argv)", "end run"
                         })
                {
                    start.ArgumentList.Add("-e");
                    start.ArgumentList.Add(line);
                }

                start.ArgumentList.Add(title);
                start.ArgumentList.Add(body);
                Process.Start(start)?.Dispose();
            }
            else
            {
                var start = new ProcessStartInfo("notify-send") { UseShellExecute = false };
                start.ArgumentList.Add("--app-name=VMail");
                start.ArgumentList.Add("--icon=vmail");
                start.ArgumentList.Add(title);
                start.ArgumentList.Add(body);
                Process.Start(start)?.Dispose();
            }
        }
        catch
        {
            // Notifications are optional.
        }
    }

    /// <summary>
    /// Registers VMail as a notification sender for the current user (no installer needed), so
    /// toasts show "VMail" and its icon.
    /// </summary>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public static void RegisterWindowsAppId(string? iconPath)
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(
                @"Software\Classes\AppUserModelId\" + WindowsAppId);
            key.SetValue("DisplayName", "VMail");
            if (iconPath is not null && File.Exists(iconPath))
            {
                key.SetValue("IconUri", iconPath);
            }
        }
        catch
        {
            // Toasts will simply not show the custom name.
        }
    }

    private static void ShowWindows(string title, string body)
    {
        // Title and body travel in environment variables: nothing user-controlled is parsed as script.
        const string script =
            "[void][Windows.UI.Notifications.ToastNotificationManager,Windows.UI.Notifications,ContentType=WindowsRuntime];" +
            "$x=[Windows.UI.Notifications.ToastNotificationManager]::GetTemplateContent([Windows.UI.Notifications.ToastTemplateType]::ToastText02);" +
            "$t=$x.GetElementsByTagName('text');" +
            "[void]$t.Item(0).AppendChild($x.CreateTextNode($env:VMAIL_TITLE));" +
            "[void]$t.Item(1).AppendChild($x.CreateTextNode($env:VMAIL_BODY));" +
            "[Windows.UI.Notifications.ToastNotificationManager]::CreateToastNotifier($env:VMAIL_APPID).Show([Windows.UI.Notifications.ToastNotification]::new($x))";
        var start = new ProcessStartInfo("powershell.exe")
        {
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var argument in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-WindowStyle", "Hidden", "-Command", script })
        {
            start.ArgumentList.Add(argument);
        }

        start.Environment["VMAIL_TITLE"] = title;
        start.Environment["VMAIL_BODY"] = body;
        start.Environment["VMAIL_APPID"] = WindowsAppId;
        Process.Start(start)?.Dispose();
    }
}

/// <summary>
/// Keeps a single VMail running: a second launch (e.g. from the KDE menu while VMail is in the
/// tray) asks the first instance to show its window, then exits.
/// </summary>
public sealed class SingleInstance : IDisposable
{
    private readonly Socket? _listener;
    private readonly CancellationTokenSource _cts = new();

    private SingleInstance(Socket? listener) => _listener = listener;

    public event Action? ActivationRequested;

    private static string SocketPath =>
        Path.Combine(
            OperatingSystem.IsLinux() && Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR") is { Length: > 0 } runtime
                ? runtime
                : Path.GetTempPath(),
            $"vmail-{Environment.UserName}.sock");

    /// <summary>Returns null when another instance is already running (and has been activated).</summary>
    public static SingleInstance? TryAcquire()
    {
        var path = SocketPath;
        if (File.Exists(path))
        {
            try
            {
                using var client = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
                client.Connect(new UnixDomainSocketEndPoint(path));
                client.Send(Encoding.UTF8.GetBytes("show\n"));
                return null;
            }
            catch (SocketException)
            {
                // Stale socket from a crashed instance.
                File.Delete(path);
            }
        }

        try
        {
            var listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            listener.Bind(new UnixDomainSocketEndPoint(path));
            listener.Listen(4);
            var instance = new SingleInstance(listener);
            _ = instance.AcceptLoopAsync();
            return instance;
        }
        catch (SocketException)
        {
            return new SingleInstance(null);
        }
    }

    private async Task AcceptLoopAsync()
    {
        while (!_cts.IsCancellationRequested && _listener is not null)
        {
            try
            {
                using var connection = await _listener.AcceptAsync(_cts.Token);
                ActivationRequested?.Invoke();
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (SocketException)
            {
                // Keep listening.
            }
        }
    }

    public void Dispose()
    {
        _cts.Cancel();
        if (_listener is not null)
        {
            _listener.Dispose();
            try
            {
                File.Delete(SocketPath);
            }
            catch
            {
                // Ignore.
            }
        }
    }
}

/// <summary>Checks whether the desktop shows tray icons.</summary>
public static class TraySupport
{
    /// <summary>
    /// Windows (notification area) and macOS (menu bar) always have one; on Linux it needs a
    /// StatusNotifierItem host, as on KDE Plasma (GNOME only with the AppIndicator extension).
    /// </summary>
    public static Task<bool> IsAvailableAsync() =>
        OperatingSystem.IsLinux() ? DBusNames.HasOwnerAsync("org.kde.StatusNotifierWatcher") : Task.FromResult(true);
}

/// <summary>Session-bus queries (Linux).</summary>
public static class DBusNames
{
    public static async Task<bool> HasOwnerAsync(string name)
    {
        if (!OperatingSystem.IsLinux())
        {
            return false;
        }

        try
        {
            var address = Tmds.DBus.Protocol.DBusAddress.Session;
            if (string.IsNullOrEmpty(address))
            {
                return false;
            }

            using var connection = new Tmds.DBus.Protocol.DBusConnection(address);
            await connection.ConnectAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(3));
            return await CallNameHasOwner(connection, name).WaitAsync(TimeSpan.FromSeconds(3));
        }
        catch
        {
            return false;
        }
    }

    private static Task<bool> CallNameHasOwner(Tmds.DBus.Protocol.DBusConnection connection, string name)
    {
        var writer = connection.GetMessageWriter();
        try
        {
            writer.WriteMethodCallHeader(
                destination: "org.freedesktop.DBus",
                path: "/org/freedesktop/DBus",
                @interface: "org.freedesktop.DBus",
                member: "NameHasOwner",
                signature: "s");
            writer.WriteString(name);
            return connection.CallMethodAsync(writer.CreateMessage(),
                (message, _) => message.GetBodyReader().ReadBool(), null);
        }
        finally
        {
            writer.Dispose();
        }
    }
}
