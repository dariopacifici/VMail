namespace VMail.Services;

public interface ICredentialStore
{
    /// <summary>True when secrets survive an application restart (e.g. KWallet).</summary>
    bool IsPersistent { get; }

    /// <summary>Human readable name of the backend, shown in the UI.</summary>
    string Name { get; }

    Task<string?> GetPasswordAsync(string account, CancellationToken cancellationToken = default);
    Task SetPasswordAsync(string account, string password, CancellationToken cancellationToken = default);
    Task ClearAsync(string account, CancellationToken cancellationToken = default);
}
