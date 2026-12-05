using VMail.Models;
using VMail.Services;
using Xunit;

namespace VMail.Tests;

public sealed class SettingsStoreTests : IDisposable
{
    private readonly string _directory =
        Path.Combine(Path.GetTempPath(), "vmail-tests-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task SaveAndLoadPreservesAccountConfiguration()
    {
        var expected = CreateAccount();
        var store = new SettingsStore(_directory);

        await store.SaveAsync(expected, TestContext.Current.CancellationToken);
        var actual = await store.LoadAsync(TestContext.Current.CancellationToken);

        Assert.Equal(expected, actual);
        Assert.True(File.Exists(store.FilePath));
    }

    [Fact]
    public async Task LoadReturnsNullWhenNoSettingsExist()
    {
        var store = new SettingsStore(_directory);

        var result = await store.LoadAsync(TestContext.Current.CancellationToken);

        Assert.Null(result);
    }

    [Fact]
    public async Task SavedJsonDoesNotContainPasswordField()
    {
        var store = new SettingsStore(_directory);

        await store.SaveAsync(CreateAccount(), TestContext.Current.CancellationToken);
        var json = await File.ReadAllTextAsync(store.FilePath, TestContext.Current.CancellationToken);

        Assert.DoesNotContain("Password", json, StringComparison.OrdinalIgnoreCase);
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, true);
        }
    }

    private static AccountSettings CreateAccount() => new()
    {
        DisplayName = "Dario",
        EmailAddress = "dario@example.test",
        UserName = "dario@example.test",
        ImapHost = "imap.example.test",
        ImapPort = 993,
        ImapUseSsl = true,
        SmtpHost = "smtp.example.test",
        SmtpPort = 587,
        SmtpUseSsl = true
    };
}
