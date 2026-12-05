using System.Diagnostics;

namespace VMail.Services;

/// <summary>
/// Linux desktops other than KDE (GNOME, Xfce, Cinnamon…): stores the app password in the
/// freedesktop Secret Service (GNOME Keyring, KeePassXC…) through <c>secret-tool</c> from libsecret.
/// The password is passed on standard input, never on the command line.
/// </summary>
public sealed class SecretToolCredentialStore : ICredentialStore
{
    private const string Tool = "secret-tool";

    public bool IsPersistent => true;
    public string Name => "Portachiavi di sistema";

    public static async Task<SecretToolCredentialStore?> TryCreateAsync()
    {
        if (!PlatformLauncher.IsOnPath(Tool) || !await DBusNames.HasOwnerAsync("org.freedesktop.secrets"))
        {
            return null;
        }

        return new SecretToolCredentialStore();
    }

    private static string Key(string account) => account.Trim().ToLowerInvariant();

    public async Task<string?> GetPasswordAsync(string account, CancellationToken cancellationToken = default)
    {
        var (exit, output, _) = await RunAsync(["lookup", "service", "VMail", "account", Key(account)], null, cancellationToken);
        // Exit code 1 with no output means "not found".
        return exit == 0 && output.Length > 0 ? output : null;
    }

    public async Task SetPasswordAsync(string account, string password, CancellationToken cancellationToken = default)
    {
        var (exit, _, error) = await RunAsync(
            ["store", "--label=VMail (" + account + ")", "service", "VMail", "account", Key(account)],
            password, cancellationToken);
        if (exit != 0)
        {
            throw new InvalidOperationException($"secret-tool: {error.Trim()}");
        }
    }

    public async Task ClearAsync(string account, CancellationToken cancellationToken = default) =>
        await RunAsync(["clear", "service", "VMail", "account", Key(account)], null, cancellationToken);

    private static async Task<(int Exit, string Output, string Error)> RunAsync(
        IEnumerable<string> arguments, string? input, CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo(Tool)
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start) ?? throw new InvalidOperationException("secret-tool non avviabile.");
        if (input is not null)
        {
            await process.StandardInput.WriteAsync(input);
        }

        process.StandardInput.Close();
        var output = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var error = process.StandardError.ReadToEndAsync(cancellationToken);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        // The keyring may ask the user to unlock it: allow time for that.
        timeout.CancelAfter(TimeSpan.FromMinutes(2));
        await process.WaitForExitAsync(timeout.Token);
        return (process.ExitCode, await output, await error);
    }
}
