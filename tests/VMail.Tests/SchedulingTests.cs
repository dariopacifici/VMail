using VMail.Services;
using VMail.ViewModels;
using Xunit;

namespace VMail.Tests;

public sealed class SchedulingTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "vmail-state-" + Guid.NewGuid().ToString("N"));

    // Friday 4 December 2026, 10:30
    private static readonly DateTime Friday = new(2026, 12, 4, 10, 30, 0);

    [Theory]
    [InlineData("later", "2026-12-04 18:00")]
    [InlineData("tomorrow", "2026-12-05 08:00")]
    [InlineData("tomorrow-afternoon", "2026-12-05 13:00")]
    [InlineData("weekend", "2026-12-05 08:00")]
    [InlineData("nextweek", "2026-12-07 08:00")]
    [InlineData("monday", "2026-12-07 08:00")]
    public void PresetsMatchGmail(string preset, string expected) =>
        Assert.Equal(expected, MainWindowViewModel.Preset(preset, Friday).ToString("yyyy-MM-dd HH:mm"));

    [Fact]
    public void LaterInTheEveningIsThreeHoursAhead() =>
        Assert.Equal(new DateTime(2026, 12, 4, 19, 0, 0),
            MainWindowViewModel.Preset("later", new DateTime(2026, 12, 4, 16, 20, 0)));

    [Fact]
    public void WeekendOnSaturdayMeansNextSaturday() =>
        Assert.Equal(new DateTime(2026, 12, 12, 8, 0, 0),
            MainWindowViewModel.Preset("weekend", new DateTime(2026, 12, 5, 9, 0, 0)));

    [Fact]
    public void StateRoundTripsAndIsPrivate()
    {
        var store = new AppStateStore(_directory);
        var state = new AppState { ExpandedFolders = ["Lavori"] };
        state.Snoozed.Add(new SnoozedMessage { MessageId = "abc@example.test", Until = DateTimeOffset.Now.AddHours(1) });
        state.Scheduled.Add(new ScheduledMessage { To = "a@example.test", Subject = "Ciao", SendAt = DateTimeOffset.Now.AddDays(1) });

        store.Save(state);
        var loaded = store.Load();

        Assert.Equal(["Lavori"], loaded.ExpandedFolders);
        Assert.Equal("abc@example.test", Assert.Single(loaded.Snoozed).MessageId);
        Assert.Equal("Ciao", Assert.Single(loaded.Scheduled).Subject);
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(store.FilePath));
        }
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, true);
        }
    }
}
