using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace VMail.Services;

/// <summary>
/// Stores the app password in the macOS login Keychain (service "VMail", account = address),
/// through Security.framework.
/// </summary>
[SupportedOSPlatform("macos")]
public sealed class MacKeychainCredentialStore : ICredentialStore
{
    public const string DisplayName = "Portachiavi di macOS";

    private const string Security = "/System/Library/Frameworks/Security.framework/Security";
    private const string CoreFoundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    private const int ErrSecSuccess = 0;
    private const int ErrSecItemNotFound = -25300;
    private static readonly byte[] Service = Encoding.UTF8.GetBytes("VMail");

    public bool IsPersistent => true;
    public string Name => DisplayName;

    private static byte[] AccountBytes(string account) => Encoding.UTF8.GetBytes(account.Trim().ToLowerInvariant());

    public Task<string?> GetPasswordAsync(string account, CancellationToken cancellationToken = default)
    {
        var name = AccountBytes(account);
        var status = SecKeychainFindGenericPassword(IntPtr.Zero, (uint)Service.Length, Service,
            (uint)name.Length, name, out var length, out var data, out var item);
        if (status == ErrSecItemNotFound)
        {
            return Task.FromResult<string?>(null);
        }

        Check(status);
        try
        {
            var bytes = new byte[length];
            Marshal.Copy(data, bytes, 0, (int)length);
            return Task.FromResult<string?>(Encoding.UTF8.GetString(bytes));
        }
        finally
        {
            SecKeychainItemFreeContent(IntPtr.Zero, data);
            Release(item);
        }
    }

    public Task SetPasswordAsync(string account, string password, CancellationToken cancellationToken = default)
    {
        var name = AccountBytes(account);
        var secret = Encoding.UTF8.GetBytes(password);
        try
        {
            var status = SecKeychainFindGenericPassword(IntPtr.Zero, (uint)Service.Length, Service,
                (uint)name.Length, name, out _, out var data, out var item);
            if (status == ErrSecSuccess)
            {
                try
                {
                    SecKeychainItemFreeContent(IntPtr.Zero, data);
                    Check(SecKeychainItemModifyAttributesAndData(item, IntPtr.Zero, (uint)secret.Length, secret));
                }
                finally
                {
                    Release(item);
                }
            }
            else if (status == ErrSecItemNotFound)
            {
                Check(SecKeychainAddGenericPassword(IntPtr.Zero, (uint)Service.Length, Service,
                    (uint)name.Length, name, (uint)secret.Length, secret, out var added));
                Release(added);
            }
            else
            {
                Check(status);
            }
        }
        finally
        {
            Array.Clear(secret);
        }

        return Task.CompletedTask;
    }

    public Task ClearAsync(string account, CancellationToken cancellationToken = default)
    {
        var name = AccountBytes(account);
        var status = SecKeychainFindGenericPassword(IntPtr.Zero, (uint)Service.Length, Service,
            (uint)name.Length, name, out _, out var data, out var item);
        if (status == ErrSecItemNotFound)
        {
            return Task.CompletedTask;
        }

        Check(status);
        try
        {
            SecKeychainItemFreeContent(IntPtr.Zero, data);
            Check(SecKeychainItemDelete(item));
        }
        finally
        {
            Release(item);
        }

        return Task.CompletedTask;
    }

    private static void Check(int status)
    {
        if (status != ErrSecSuccess)
        {
            throw new InvalidOperationException($"Errore del Portachiavi di macOS (OSStatus {status}).");
        }
    }

    private static void Release(IntPtr item)
    {
        if (item != IntPtr.Zero)
        {
            CFRelease(item);
        }
    }

    [DllImport(Security)]
    private static extern int SecKeychainFindGenericPassword(IntPtr keychainOrArray,
        uint serviceNameLength, byte[] serviceName, uint accountNameLength, byte[] accountName,
        out uint passwordLength, out IntPtr passwordData, out IntPtr itemRef);

    [DllImport(Security)]
    private static extern int SecKeychainAddGenericPassword(IntPtr keychain,
        uint serviceNameLength, byte[] serviceName, uint accountNameLength, byte[] accountName,
        uint passwordLength, byte[] passwordData, out IntPtr itemRef);

    [DllImport(Security)]
    private static extern int SecKeychainItemModifyAttributesAndData(IntPtr itemRef, IntPtr attrList,
        uint length, byte[] data);

    [DllImport(Security)]
    private static extern int SecKeychainItemFreeContent(IntPtr attrList, IntPtr data);

    [DllImport(Security)]
    private static extern int SecKeychainItemDelete(IntPtr itemRef);

    [DllImport(CoreFoundation)]
    private static extern void CFRelease(IntPtr cf);
}
