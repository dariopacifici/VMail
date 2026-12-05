using System.Diagnostics;

namespace VMail.Services;

/// <summary>Per-OS locations of VMail's local files.</summary>
public static class AppPaths
{
    /// <summary>
    /// Folder holding settings.json and state.json:
    /// Linux <c>$XDG_CONFIG_HOME/VMail</c> (or <c>~/.config/VMail</c>),
    /// Windows <c>%APPDATA%\VMail</c>, macOS <c>~/Library/Application Support/VMail</c>.
    /// </summary>
    public static string ConfigDirectory => GetConfigDirectory(null);

    /// <summary>With a base directory (tests) the files go to <c>base/VMail</c> on every OS.</summary>
    public static string GetConfigDirectory(string? baseDirectory)
    {
        if (!string.IsNullOrEmpty(baseDirectory))
        {
            return Path.Combine(baseDirectory, "VMail");
        }

        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (OperatingSystem.IsWindows())
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VMail");
        }

        if (OperatingSystem.IsMacOS())
        {
            return Path.Combine(home, "Library", "Application Support", "VMail");
        }

        var xdg = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
        return Path.Combine(string.IsNullOrEmpty(xdg) ? Path.Combine(home, ".config") : xdg, "VMail");
    }

    /// <summary>Temporary copies of attachments opened with an external application.</summary>
    public static string TempAttachmentsDirectory => Path.Combine(Path.GetTempPath(), $"VMail-{Environment.UserName}");

    /// <summary>Removes temporary attachment copies older than a day (they may still be open elsewhere).</summary>
    public static void CleanTempAttachments()
    {
        try
        {
            var root = new DirectoryInfo(TempAttachmentsDirectory);
            if (!root.Exists)
            {
                return;
            }

            foreach (var directory in root.EnumerateDirectories())
            {
                if (directory.CreationTimeUtc < DateTime.UtcNow.AddDays(-1))
                {
                    directory.Delete(true);
                }
            }
        }
        catch
        {
            // Best effort.
        }
    }

    /// <summary>Restricts a file or folder to the current user on Linux and macOS.</summary>
    public static void MakePrivate(string path, bool directory = false)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var mode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        if (directory)
        {
            mode |= UnixFileMode.UserExecute;
        }

        File.SetUnixFileMode(path, mode);
    }
}

/// <summary>Opens files and links with the default application of the operating system.</summary>
public static class PlatformLauncher
{
    public static void Open(string target)
    {
        ProcessStartInfo start;
        if (OperatingSystem.IsWindows())
        {
            start = new ProcessStartInfo(target) { UseShellExecute = true };
        }
        else
        {
            start = new ProcessStartInfo(OperatingSystem.IsMacOS() ? "open" : "xdg-open") { UseShellExecute = false };
            start.ArgumentList.Add(target);
        }

        Process.Start(start)?.Dispose();
    }

    /// <summary>Shows a file selected in the file manager (Explorer, Finder, Dolphin…).</summary>
    public static void Reveal(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            var start = new ProcessStartInfo("explorer.exe") { UseShellExecute = false };
            start.ArgumentList.Add($"/select,{path}");
            Process.Start(start)?.Dispose();
        }
        else if (OperatingSystem.IsMacOS())
        {
            var start = new ProcessStartInfo("open") { UseShellExecute = false };
            start.ArgumentList.Add("-R");
            start.ArgumentList.Add(path);
            Process.Start(start)?.Dispose();
        }
        else
        {
            Open(Directory.Exists(path) ? path : Path.GetDirectoryName(path) ?? path);
        }
    }

    /// <summary>True when an executable with that name is found in PATH.</summary>
    public static bool IsOnPath(string executable)
    {
        var path = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        return path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Any(directory => File.Exists(Path.Combine(directory, executable)));
    }
}

public static class CredentialStoreFactory
{
    /// <summary>
    /// The system keychain of the current OS: Windows Credential Manager, macOS Keychain,
    /// KDE Wallet or the Secret Service (GNOME Keyring, KeePassXC…) on Linux. Falls back to
    /// memory only when none is available.
    /// </summary>
    public static async Task<ICredentialStore> CreateAsync()
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                return new WindowsCredentialStore();
            }

            if (OperatingSystem.IsMacOS())
            {
                return new MacKeychainCredentialStore();
            }

            if (await KWalletCredentialStore.TryCreateAsync() is { } kwallet)
            {
                return kwallet;
            }

            if (await SecretToolCredentialStore.TryCreateAsync() is { } secretService)
            {
                return secretService;
            }
        }
        catch
        {
            // Fall back to memory.
        }

        return new SessionCredentialStore();
    }
}
