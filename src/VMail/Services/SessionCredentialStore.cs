using System.Collections.Concurrent;

namespace VMail.Services;

/// <summary>In-memory store: used as a fallback when no system wallet is available.</summary>
public sealed class SessionCredentialStore : ICredentialStore
{
    private readonly ConcurrentDictionary<string, string> _passwords = new(StringComparer.OrdinalIgnoreCase);

    public bool IsPersistent => false;
    public string Name => "memoria di sessione";

    public Task<string?> GetPasswordAsync(string account, CancellationToken cancellationToken = default) =>
        Task.FromResult(_passwords.TryGetValue(account, out var password) ? password : null);

    public Task SetPasswordAsync(string account, string password, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(account);
        ArgumentException.ThrowIfNullOrWhiteSpace(password);
        _passwords[account] = password;
        return Task.CompletedTask;
    }

    public Task ClearAsync(string account, CancellationToken cancellationToken = default)
    {
        _passwords.TryRemove(account, out _);
        return Task.CompletedTask;
    }
}
