# Claude Shell

## After making changes

The app is a single-instance tray app, so a running copy keeps the old build (and a new launch only wakes it). After code changes:

1. Build: `dotnet build ClaudeShell.sln -c Release`
2. Kill the running process: `taskkill /F /IM ClaudeShell.exe` (ignore "not found")
3. Restart it: `start "" ClaudeShell/bin/Release/net10.0-windows/ClaudeShell.exe`
4. Check `%APPDATA%\ClaudeShell\log.txt` for a fresh "Started" and "Hotkey registered" line.
