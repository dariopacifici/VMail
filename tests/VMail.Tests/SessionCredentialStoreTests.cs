using VMail.Services;
using Xunit;

namespace VMail.Tests;

public sealed class SessionCredentialStoreTests
{
    [Fact]
    public async Task PasswordIsAvailableOnlyUntilCleared()
    {
        var store = new SessionCredentialStore();
        var ct = TestContext.Current.CancellationToken;

        await store.SetPasswordAsync("dario@example.test", "not-a-real-password", ct);
        Assert.Equal("not-a-real-password", await store.GetPasswordAsync("DARIO@example.test", ct));

        await store.ClearAsync("dario@example.test", ct);

        Assert.Null(await store.GetPasswordAsync("dario@example.test", ct));
        Assert.False(store.IsPersistent);
    }
}
