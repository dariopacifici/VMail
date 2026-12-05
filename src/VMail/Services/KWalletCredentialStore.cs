using Tmds.DBus.Protocol;

namespace VMail.Services;

/// <summary>
/// Stores the Gmail app password in KDE Wallet (kwalletd6, or kwalletd5 as fallback) over D-Bus.
/// The secret is encrypted by the wallet and unlocked together with the Plasma session, so the
/// user types the app password only once.
/// </summary>
public sealed class KWalletCredentialStore : ICredentialStore, IDisposable
{
    private const string Folder = "VMail";
    private const string AppId = "VMail";
    private const string Interface = "org.kde.KWallet";

    private readonly SemaphoreSlim _gate = new(1, 1);
    private DBusConnection? _connection;
    private string _service = "org.kde.kwalletd6";
    private string _path = "/modules/kwalletd6";
    private int _handle = -1;

    public bool IsPersistent => true;
    public string Name => "KDE Wallet";

    /// <summary>Returns a connected store, or null when KWallet is not reachable/enabled.</summary>
    public static async Task<KWalletCredentialStore?> TryCreateAsync(CancellationToken cancellationToken = default)
    {
        var address = DBusAddress.Session;
        if (string.IsNullOrEmpty(address))
        {
            return null;
        }

        var store = new KWalletCredentialStore();
        try
        {
            store._connection = new DBusConnection(address);
            await store._connection.ConnectAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);

            foreach (var (service, path) in new[]
                     {
                         ("org.kde.kwalletd6", "/modules/kwalletd6"),
                         ("org.kde.kwalletd5", "/modules/kwalletd5")
                     })
            {
                store._service = service;
                store._path = path;
                try
                {
                    if (await store.CallAsync("isEnabled", "", _ => { }, ReadBool)
                            .WaitAsync(TimeSpan.FromSeconds(5), cancellationToken))
                    {
                        return store;
                    }
                }
                catch (DBusErrorReplyException)
                {
                    // Service not available: try the next one.
                }
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // No session bus or no wallet daemon.
        }

        store.Dispose();
        return null;
    }

    public async Task<string?> GetPasswordAsync(string account, CancellationToken cancellationToken = default)
    {
        var handle = await OpenAsync(cancellationToken);
        var exists = await CallAsync("hasEntry", "isss", w =>
        {
            w.WriteInt32(handle);
            w.WriteString(Folder);
            w.WriteString(Key(account));
            w.WriteString(AppId);
        }, ReadBool);

        if (!exists)
        {
            return null;
        }

        var value = await CallAsync("readPassword", "isss", w =>
        {
            w.WriteInt32(handle);
            w.WriteString(Folder);
            w.WriteString(Key(account));
            w.WriteString(AppId);
        }, ReadString);

        return string.IsNullOrEmpty(value) ? null : value;
    }

    public async Task SetPasswordAsync(string account, string password, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(account);
        ArgumentException.ThrowIfNullOrWhiteSpace(password);

        var handle = await OpenAsync(cancellationToken);
        var hasFolder = await CallAsync("hasFolder", "iss", w =>
        {
            w.WriteInt32(handle);
            w.WriteString(Folder);
            w.WriteString(AppId);
        }, ReadBool);

        if (!hasFolder)
        {
            await CallAsync("createFolder", "iss", w =>
            {
                w.WriteInt32(handle);
                w.WriteString(Folder);
                w.WriteString(AppId);
            }, ReadBool);
        }

        var result = await CallAsync("writePassword", "issss", w =>
        {
            w.WriteInt32(handle);
            w.WriteString(Folder);
            w.WriteString(Key(account));
            w.WriteString(password);
            w.WriteString(AppId);
        }, ReadInt32);

        if (result != 0)
        {
            throw new InvalidOperationException("KDE Wallet ha rifiutato il salvataggio della password.");
        }
    }

    public async Task ClearAsync(string account, CancellationToken cancellationToken = default)
    {
        var handle = await OpenAsync(cancellationToken);
        await CallAsync("removeEntry", "isss", w =>
        {
            w.WriteInt32(handle);
            w.WriteString(Folder);
            w.WriteString(Key(account));
            w.WriteString(AppId);
        }, ReadInt32);
    }

    public void Dispose()
    {
        _connection?.Dispose();
        _connection = null;
    }

    private static string Key(string account) => account.Trim().ToLowerInvariant();

    /// <summary>Opens the network wallet; KWallet may show its unlock prompt here.</summary>
    private async Task<int> OpenAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_handle >= 0)
            {
                var stillOpen = await CallAsync("isOpen", "i", w => w.WriteInt32(_handle), ReadBool);
                if (stillOpen)
                {
                    return _handle;
                }
            }

            var wallet = await CallAsync("networkWallet", "", _ => { }, ReadString);
            // The unlock dialog may stay open while the user types the wallet password.
            _handle = await CallAsync("open", "sxs", w =>
            {
                w.WriteString(wallet);
                w.WriteInt64(0);
                w.WriteString(AppId);
            }, ReadInt32).WaitAsync(TimeSpan.FromMinutes(2), cancellationToken);

            if (_handle < 0)
            {
                throw new InvalidOperationException("Impossibile aprire KDE Wallet (accesso negato o portafoglio bloccato).");
            }

            return _handle;
        }
        finally
        {
            _gate.Release();
        }
    }

    private Task<T> CallAsync<T>(string member, string signature, Action<Writer> body, MessageValueReader<T> reader)
    {
        var connection = _connection ?? throw new ObjectDisposedException(nameof(KWalletCredentialStore));
        var w = new Writer();
        body(w);

        var writer = connection.GetMessageWriter();
        try
        {
            writer.WriteMethodCallHeader(
                destination: _service,
                path: _path,
                @interface: Interface,
                member: member,
                signature: signature.Length == 0 ? null : signature);
            w.Flush(ref writer);
            return connection.CallMethodAsync(writer.CreateMessage(), reader, null);
        }
        finally
        {
            writer.Dispose();
        }
    }

    /// <summary>Collects arguments so they can be written to the (by-ref) MessageWriter.</summary>
    private sealed class Writer
    {
        private readonly List<object> _values = [];

        public void WriteInt32(int value) => _values.Add(value);
        public void WriteInt64(long value) => _values.Add(value);
        public void WriteString(string value) => _values.Add(value);

        public void Flush(ref MessageWriter writer)
        {
            foreach (var value in _values)
            {
                switch (value)
                {
                    case int i: writer.WriteInt32(i); break;
                    case long l: writer.WriteInt64(l); break;
                    case string s: writer.WriteString(s); break;
                }
            }
        }
    }

    private static bool ReadBool(Message message, object? state) => message.GetBodyReader().ReadBool();
    private static int ReadInt32(Message message, object? state) => message.GetBodyReader().ReadInt32();
    private static string ReadString(Message message, object? state) => message.GetBodyReader().ReadString();
}
