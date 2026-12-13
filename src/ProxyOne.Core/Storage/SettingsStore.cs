using System.Text.Json;
using System.Text.Json.Serialization;
using ProxyOne.Core.Models;

namespace ProxyOne.Core.Storage;

public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly object _sync = new();
    private readonly string _settingsPath;
    private readonly string _defaultCachePath;

    public SettingsStore(string? settingsPath = null, string? defaultCachePath = null)
    {
        _settingsPath = settingsPath ?? AppPaths.SettingsPath;
        _defaultCachePath = defaultCachePath ?? AppPaths.DefaultCachePath;
        Directory.CreateDirectory(Path.GetDirectoryName(_settingsPath)!);
    }

    public AppSettings Load()
    {
        lock (_sync)
        {
            if (!File.Exists(_settingsPath))
            {
                var defaults = CreateDefaults();
                Save(defaults);
                return defaults;
            }

            var json = File.ReadAllText(_settingsPath);
            var settings = JsonSerializer.Deserialize<AppSettings>(json, Options) ?? CreateDefaults();
            if (string.IsNullOrWhiteSpace(settings.CachePath))
            {
                settings.CachePath = _defaultCachePath;
            }

            return settings;
        }
    }

    public void Save(AppSettings settings)
    {
        lock (_sync)
        {
            if (string.IsNullOrWhiteSpace(settings.CachePath))
            {
                settings.CachePath = _defaultCachePath;
            }

            var json = JsonSerializer.Serialize(settings, Options);
            File.WriteAllText(_settingsPath, json);
        }
    }

    private AppSettings CreateDefaults() => new()
    {
        CachePath = _defaultCachePath
    };
}
