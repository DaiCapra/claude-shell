using System.Runtime.CompilerServices;

namespace ClaudeShell.Tests;

// Runs before any test so app code that logs never touches the real %APPDATA% log.
internal static class TestLogRedirect
{
    [ModuleInitializer]
    internal static void Redirect()
    {
        var root = Path.Combine(Path.GetTempPath(), "claude-shell-tests");

        Log.Path = Path.Combine(root, "log.txt");
        Log.FallbackPath = Path.Combine(root, "fallback", "log.txt");
    }
}
