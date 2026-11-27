using System.IO;
using System.Text.Json;

namespace FanCtl;

/// <summary>Loads/saves profiles (JSON files) and the active-profile config, next to the exe.</summary>
public static class ProfileStore
{
    public static string BaseDir =>
        Path.GetDirectoryName(Environment.ProcessPath) ?? AppContext.BaseDirectory;

    public static string ProfilesDir => Path.Combine(BaseDir, "profiles");
    public static string ConfigPath => Path.Combine(BaseDir, "config.json");

    private static void EnsureDir() => Directory.CreateDirectory(ProfilesDir);

    public static string PathFor(string name) => Path.Combine(ProfilesDir, name + ".json");

    public static IEnumerable<string> ListNames()
    {
        EnsureDir();
        return Directory.EnumerateFiles(ProfilesDir, "*.json")
            .Select(Path.GetFileNameWithoutExtension)
            .Where(n => !string.IsNullOrEmpty(n))!
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)!;
    }

    public static Profile Load(string name)
    {
        var path = PathFor(name);
        if (!File.Exists(path))
            throw new FileNotFoundException($"Profile '{name}' not found at {path}");
        var profile = JsonSerializer.Deserialize(File.ReadAllText(path), FanCtlJson.Default.Profile)
            ?? throw new InvalidDataException($"Profile '{name}' is empty or invalid.");
        if (string.IsNullOrWhiteSpace(profile.Name)) profile.Name = name;
        return profile;
    }

    public static void Save(Profile profile)
    {
        EnsureDir();
        File.WriteAllText(PathFor(profile.Name), JsonSerializer.Serialize(profile, FanCtlJson.Default.Profile));
    }

    public static AppConfig LoadConfig()
    {
        if (!File.Exists(ConfigPath)) return new AppConfig();
        try
        {
            return JsonSerializer.Deserialize(File.ReadAllText(ConfigPath), FanCtlJson.Default.AppConfig) ?? new AppConfig();
        }
        catch { return new AppConfig(); }
    }

    public static void SaveConfig(AppConfig cfg) =>
        File.WriteAllText(ConfigPath, JsonSerializer.Serialize(cfg, FanCtlJson.Default.AppConfig));
}
