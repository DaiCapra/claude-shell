using System.IO;

namespace ClaudeShell;

// Small append-only log next to settings.json. Rolls over to log.old.txt
// once it passes MaxBytes, so it never grows without bound.
public static class Log
{
    const long MaxBytes = 1024 * 1024;

    static readonly object Gate = new();

    static string _path = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "ClaudeShell",
        "log.txt");

    static bool _useFallback;
    static DateTime _nextPrimaryTry;

    // How long to stay on the fallback before trying the primary log again. A lock
    // from an editor or antivirus is usually brief, so don't give up on it for good.
    // Public so tests can shorten it.
    public static TimeSpan RetryInterval { get; set; } = TimeSpan.FromSeconds(30);

    // Where lines go once the primary log has failed. Public so tests can redirect it.
    public static string FallbackPath { get; set; } = System.IO.Path.Combine(
        System.IO.Path.GetTempPath(),
        "ClaudeShell",
        "log.txt");

    public static string Path
    {
        get { lock (Gate) return _path; }

        // Changing the path gives the new location a fresh chance, so the fallback latch resets.
        set { lock (Gate) { _path = value; _useFallback = false; } }
    }

    public static void Info(string message) => Write("INFO", message);

    public static void Warn(string message) => Write("WARN", message);

    public static void Error(string message, Exception? e = null) =>
        Write("ERROR", e is null ? message : $"{message}{Environment.NewLine}{e}");

    static void Write(string level, string message)
    {
        var line = Format(level, message);

        lock (Gate)
        {
            if (_useFallback && DateTime.UtcNow < _nextPrimaryTry)
            {
                TryAppend(FallbackPath, line);
                return;
            }

            try
            {
                // Point at the fallback so lines logged in the gap can be found.
                var text = _useFallback
                    ? Format("INFO", $"Primary log recovered; lines since the failure are in {FallbackPath}.") + line
                    : line;

                Append(_path, text);
                _useFallback = false;
            }
            catch (Exception e)
            {
                // Back off for a while rather than hitting a locked file on every line.
                // Say why in the fallback (once per outage), and keep the line that failed.
                _nextPrimaryTry = DateTime.UtcNow + RetryInterval;

                if (_useFallback)
                {
                    TryAppend(FallbackPath, line);
                    return;
                }

                _useFallback = true;

                var notice = Format("WARN", $"Primary log {_path} failed ({e.Message}); logging to {FallbackPath} instead.");
                TryAppend(FallbackPath, notice + line);
            }
        }
    }

    static string Format(string level, string message) =>
        $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{level}] {message}{Environment.NewLine}";

    static void TryAppend(string path, string line)
    {
        try
        {
            Append(path, line);
        }
        catch (Exception)
        {
            // Logging must never take the app down, even when the fallback is also unwritable.
        }
    }

    static void Append(string path, string line)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        RollIfNeeded(path);
        File.AppendAllText(path, line);
    }

    static void RollIfNeeded(string path)
    {
        var file = new FileInfo(path);

        if (!file.Exists || file.Length < MaxBytes)
        {
            return;
        }

        var old = System.IO.Path.ChangeExtension(path, ".old.txt");
        File.Move(path, old, overwrite: true);
    }
}
