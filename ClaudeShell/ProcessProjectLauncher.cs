using System.ComponentModel;
using System.Diagnostics;

namespace ClaudeShell;

public class ProcessProjectLauncher : IProjectLauncher
{
    // Let the shell open the folder (it reuses the running Explorer) rather
    // than spawning explorer.exe as a child that inherits our handles.
    public void OpenInExplorer(string path)
    {
        using var process = Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
    }

    public void OpenClaude(string path)
    {
        if (!TryStart("wt.exe", ["-d", path, "cmd.exe", "/k", "claude"]))
        {
            StartInFolder("cmd.exe", path, ["/k", "claude"]);
        }
    }

    static void Start(string file, string[] arguments)
    {
        var info = new ProcessStartInfo(file);

        foreach (var argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }

        using var process = Process.Start(info);
    }

    static bool TryStart(string file, string[] arguments)
    {
        try
        {
            Start(file, arguments);

            return true;
        }
        catch (Win32Exception)
        {
            return false;
        }
    }

    static void StartInFolder(string file, string folder, string[] arguments)
    {
        var info = new ProcessStartInfo(file) { WorkingDirectory = folder, UseShellExecute = true };

        foreach (var argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }

        using var process = Process.Start(info);
    }
}
