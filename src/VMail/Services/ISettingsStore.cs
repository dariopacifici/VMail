using VMail.Models;

namespace VMail.Services;

public interface ISettingsStore
{
    Task<AccountSettings?> LoadAsync(CancellationToken cancellationToken = default);
    Task SaveAsync(AccountSettings settings, CancellationToken cancellationToken = default);
}
