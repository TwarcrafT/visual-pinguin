using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace VisualPinguin.Services;

public sealed class AppSettings
{
    public List<string> RecentProjects { get; set; } = new();
    public List<string> RecentReferences { get; set; } = new();
    public Dictionary<string, string> ProjectDeployFolders { get; set; } = new();
    public string? ServerManagedFolder { get; set; }
    public string? LastProject { get; set; }
    public bool ShowIgnoredFiles { get; set; }
    public bool AutoCompletion { get; set; } = true;
    public bool EnableSnippets { get; set; } = true;
    public bool LearnFromTyping { get; set; } = true;
    public double EditorFontSize { get; set; } = 13.5;
    public double WindowWidth { get; set; } = 1500;
    public double WindowHeight { get; set; } = 920;
    public bool WindowMaximized { get; set; }
    public string BuildConfiguration { get; set; } = "Debug";
    public bool OpenStartPage { get; set; } = true;
}

public static class SettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    public static string ConfigDirectory
    {
        get
        {
            var xdg = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
            var root = string.IsNullOrWhiteSpace(xdg)
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config")
                : xdg;
            return Path.Combine(root, "VisualPinguin");
        }
    }

    public static string SettingsPath => Path.Combine(ConfigDirectory, "settings.json");
    public static string LearningPath => Path.Combine(ConfigDirectory, "learning.json");
    public static string BreakpointsPath => Path.Combine(ConfigDirectory, "breakpoints.json");
    public static string WatchesPath => Path.Combine(ConfigDirectory, "watches.json");

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                var settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(SettingsPath), JsonOptions);
                if (settings != null)
                {
                    settings.RecentProjects ??= new();
                    settings.RecentReferences ??= new();
                    settings.ProjectDeployFolders ??= new();
                    return settings;
                }
            }
        }
        catch
        {
            // Corrupt settings should never prevent the IDE from starting.
        }

        return new AppSettings();
    }

    public static void Save(AppSettings settings)
    {
        try
        {
            Directory.CreateDirectory(ConfigDirectory);
            File.WriteAllText(SettingsPath, JsonSerializer.Serialize(settings, JsonOptions));
        }
        catch
        {
            // Ignore settings IO failures.
        }
    }

    public static void AddRecentProject(AppSettings settings, string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        settings.RecentProjects.RemoveAll(p => p.Equals(path, StringComparison.OrdinalIgnoreCase));
        settings.RecentProjects.Insert(0, path);
        if (settings.RecentProjects.Count > 12)
            settings.RecentProjects.RemoveRange(12, settings.RecentProjects.Count - 12);
        settings.LastProject = path;
        Save(settings);
    }

    public static void AddRecentReference(AppSettings settings, string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        settings.RecentReferences.RemoveAll(p => p.Equals(path, StringComparison.OrdinalIgnoreCase));
        settings.RecentReferences.Insert(0, path);
        if (settings.RecentReferences.Count > 30)
            settings.RecentReferences.RemoveRange(30, settings.RecentReferences.Count - 30);
        Save(settings);
    }

    public static T? LoadDictionary<T>(string path) where T : class, new()
    {
        try
        {
            if (File.Exists(path))
                return JsonSerializer.Deserialize<T>(File.ReadAllText(path), JsonOptions) ?? new T();
        }
        catch
        {
        }
        return new T();
    }

    public static void SaveObject<T>(string path, T value)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(value, JsonOptions));
        }
        catch
        {
        }
    }
}
