using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ClaudeShell;

public class SettingsStore
{
    static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    readonly string _path;

    public SettingsStore(string? path = null)
    {
        _path = path ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "ClaudeShell",
            "settings.json");
    }

    public string Folder => Path.GetDirectoryName(_path)!;

    public AppSettings Load()
    {
        try
        {
            if (!File.Exists(_path))
            {
                return new AppSettings();
            }

            return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(_path), Options) ?? new AppSettings();
        }
        catch (JsonException e)
        {
            Log.Error($"Settings file is corrupt, using defaults: {_path}", e);
            BackUpCorruptFile();
            return new AppSettings();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Error($"Could not read settings, using defaults: {_path}", e);
            return new AppSettings();
        }
    }

    // Keeps the bad file around so the next Save doesn't overwrite it.
    void BackUpCorruptFile()
    {
        try
        {
            File.Copy(_path, _path + ".bad", overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Error($"Could not back up corrupt settings to {_path}.bad", e);
        }
    }

    public void Save(AppSettings settings)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        File.WriteAllText(_path, JsonSerializer.Serialize(settings, Options));
    }
}
