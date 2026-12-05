using System.Diagnostics;
using System.Net.Sockets;
using System.Text;

namespace VMail.Services;

/// <summary>Desktop notifications through notify-send (Plasma shows them as native notifications).</summary>
public static class DesktopNotifier
{
    public static void Show(string title, string body)
    {
        try
        {
            var start = new ProcessStartInfo("notify-send") { UseShellExecute = false };
            start.ArgumentList.Add("--app-name=VMail");
            start.ArgumentList.Add("--icon=vmail");
            start.ArgumentList.Add(title);
            start.ArgumentList.Add(body);
            Process.Start(start)?.Dispose();
        }
        catch
        {
            // Notifications are optional.
        }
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
        Path.Combine(Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR") ?? Path.GetTempPath(),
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

/// <summary>Checks whether the desktop shows tray icons (StatusNotifierItem, as on KDE Plasma).</summary>
public static class TraySupport
{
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

    public static async Task<bool> IsAvailableAsync()
    {
        try
        {
            var address = Tmds.DBus.Protocol.DBusAddress.Session;
            if (string.IsNullOrEmpty(address))
            {
                return false;
            }

            using var connection = new Tmds.DBus.Protocol.DBusConnection(address);
            await connection.ConnectAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(3));
            return await CallNameHasOwner(connection, "org.kde.StatusNotifierWatcher")
                .WaitAsync(TimeSpan.FromSeconds(3));
        }
        catch
        {
            return false;
        }
    }
}
