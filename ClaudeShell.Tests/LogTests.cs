namespace ClaudeShell.Tests;

public sealed class LogTests : IDisposable
{
    readonly string _temp = Path.Combine(Path.GetTempPath(), "claude-shell-log-" + Guid.NewGuid());

    public LogTests()
    {
        Log.Path = Path.Combine(_temp, "log.txt");
    }

    public void Dispose()
    {
        if (Directory.Exists(_temp))
        {
            Directory.Delete(_temp, true);
        }
    }

    [Fact]
    public void Writes_lines_with_level()
    {
        Log.Info("hello");
        Log.Warn("careful");

        var text = File.ReadAllText(Log.Path);

        Assert.Contains("[INFO] hello", text);
        Assert.Contains("[WARN] careful", text);
    }

    [Fact]
    public void Rolls_over_past_one_megabyte_and_keeps_a_single_old_file()
    {
        var line = new string('x', 1000);

        for (var i = 0; i < 2500; i++)
        {
            Log.Info(line);
        }

        var current = new FileInfo(Log.Path);
        var old = new FileInfo(Path.Combine(_temp, "log.old.txt"));

        Assert.True(old.Exists);
        Assert.True(current.Length <= 1024 * 1024 + 2000);
        Assert.True(old.Length <= 1024 * 1024 + 2000);
        Assert.Equal(2, Directory.GetFiles(_temp).Length);
    }

    [Fact]
    public void Falls_back_with_reason_when_primary_path_cannot_be_written()
    {
        // A file sits where the log folder should be, so the primary write must fail.
        Directory.CreateDirectory(_temp);
        var blocker = Path.Combine(_temp, "blocker.txt");
        File.WriteAllText(blocker, "x");

        var originalFallback = Log.FallbackPath;
        var fallback = Path.Combine(_temp, "fallback", "log.txt");

        try
        {
            Log.FallbackPath = fallback;
            Log.Path = Path.Combine(blocker, "log.txt");

            Log.Info("hello fallback");

            var text = File.ReadAllText(fallback);

            Assert.Contains("Primary log", text);
            Assert.Contains("[INFO] hello fallback", text);
        }
        finally
        {
            Log.FallbackPath = originalFallback;
        }
    }

    [Fact]
    public void Returns_to_primary_once_it_is_writable_again()
    {
        // A file sits where the log folder should be until it is deleted.
        var folder = Path.Combine(_temp, "logs");
        Directory.CreateDirectory(_temp);
        File.WriteAllText(folder, "x");

        var originalFallback = Log.FallbackPath;
        var originalInterval = Log.RetryInterval;
        var fallback = Path.Combine(_temp, "fallback", "log.txt");

        try
        {
            Log.FallbackPath = fallback;
            Log.RetryInterval = TimeSpan.Zero;
            Log.Path = Path.Combine(folder, "log.txt");

            Log.Info("during outage");
            Log.Info("still down");
            File.Delete(folder);
            Log.Info("after recovery");

            var fallbackText = File.ReadAllText(fallback);
            var primaryText = File.ReadAllText(Log.Path);

            Assert.Single(fallbackText.Split("Primary log").Skip(1));
            Assert.Contains("[INFO] during outage", fallbackText);
            Assert.Contains("[INFO] still down", fallbackText);
            Assert.Contains("Primary log recovered", primaryText);
            Assert.Contains("[INFO] after recovery", primaryText);
            Assert.DoesNotContain("after recovery", fallbackText);
        }
        finally
        {
            Log.FallbackPath = originalFallback;
            Log.RetryInterval = originalInterval;
        }
    }
}
