using System;
using System.Globalization;
using System.IO;
using System.Text.Json;

namespace StarCitizenOverlay;

/// <summary>
/// User settings persisted to %AppData%\StarCitizenOverlay\settings.json. Loaded once at
/// startup; unknown or corrupted entries fall back to defaults.
/// </summary>
sealed class AppSettings
{
    public string Language { get; internal set; } =
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "de" ? "de" : "en";

    public bool StartWithWindows { get; internal set; }

    public bool StartMinimized { get; internal set; }

    public bool OverlayAlwaysOnTop { get; internal set; } = true;

    internal static AppSettings Current { get; } = Load();

    private static string SettingsPath() => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "StarCitizenOverlay", "settings.json");

    private static AppSettings Load()
    {
        var settings = new AppSettings();
        try
        {
            string path = SettingsPath();
            if (File.Exists(path))
            {
                using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(path));
                if (doc.RootElement.ValueKind == JsonValueKind.Object)
                {
                    if (doc.RootElement.TryGetProperty("Language", out JsonElement language) &&
                        language.GetString() is string saved && (saved == "de" || saved == "en"))
                        settings.Language = saved;
                    settings.StartWithWindows = ReadFlag(doc.RootElement, "StartWithWindows");
                    settings.StartMinimized = ReadFlag(doc.RootElement, "StartMinimized");
                    // OverlayAlwaysOnTop only turns off when explicitly stored as false.
                    if (doc.RootElement.TryGetProperty("OverlayAlwaysOnTop", out JsonElement topmost) &&
                        topmost.ValueKind == JsonValueKind.False)
                        settings.OverlayAlwaysOnTop = false;
                }
            }
        }
        catch (Exception) { /* corrupted or unreadable settings: keep the defaults */ }
        return settings;
    }

    private static bool ReadFlag(JsonElement root, string property) =>
        root.TryGetProperty(property, out JsonElement value) && value.ValueKind == JsonValueKind.True;

    /// <summary>Writes the current settings as JSON. Best-effort: failures are ignored.</summary>
    internal void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath())!);
            File.WriteAllText(SettingsPath(),
                JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception) { /* best-effort persistence */ }
    }
}