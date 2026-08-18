using System.IO;
using System.Text.Json;
using Ticpic.App.Models;

namespace Ticpic.App.Services;

public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public static string RootDir { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "TICPIC");

    public static string SettingsPath => Path.Combine(RootDir, "settings.json");
    public static string TempDir => Path.Combine(RootDir, "temp");
    public static string LogDir => Path.Combine(RootDir, "logs");

    public AppSettings Current { get; private set; } = new();

    public void Load()
    {
        Directory.CreateDirectory(RootDir);
        Directory.CreateDirectory(TempDir);
        Directory.CreateDirectory(LogDir);

        if (!File.Exists(SettingsPath))
        {
            Current.LastFolder = Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
            if (!string.IsNullOrWhiteSpace(Current.LastFolder))
                Current.RememberFolder(Current.LastFolder);
            Save();
            return;
        }

        try
        {
            var json = File.ReadAllText(SettingsPath);
            Current = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();
        }
        catch
        {
            Current = new AppSettings();
        }

        Current.RecentFolders = Current.RecentFolders
            .Where(Directory.Exists)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        Current.Quality = QualityProfiles.Normalize(Current.Quality);

        if (string.IsNullOrWhiteSpace(Current.LastFolder) || !Directory.Exists(Current.LastFolder))
            Current.LastFolder = Current.RecentFolders.FirstOrDefault()
                ?? Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
    }

    public void Save()
    {
        Directory.CreateDirectory(RootDir);
        File.WriteAllText(SettingsPath, JsonSerializer.Serialize(Current, JsonOptions));
    }
}
