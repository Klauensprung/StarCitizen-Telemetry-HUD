using System;
using System.Diagnostics;
using System.Globalization;
using System.Resources;
using System.Threading.Tasks;
using System.Windows;

namespace StarCitizenOverlay;

/// <summary>
/// Minimal localization layer. UI strings are written in English (the source language) and
/// translated at display time via <see cref="T"/>. The active language is read from
/// %AppData%\StarCitizenOverlay\settings.json and falls back to the Windows display language.
/// </summary>
static class Loc
{
    /// <summary>Active two-letter language code ("en" or "de").</summary>
    public static string Language { get; private set; } = AppSettings.Current.Language;

    /// <summary>True when the UI currently renders in German.</summary>
    public static bool IsGerman => Language == "de";

    private static readonly CultureInfo GermanCulture = new("de");

    /// <summary>German translations live in Localization/Lang.de.resx (satellite assembly); keys are the English source strings.</summary>
    private static readonly ResourceManager German = new("StarCitizenOverlay.Localization.Lang", typeof(Loc).Assembly);

    /// <summary>Returns the translation of <paramref name="text"/>, or the source text itself.</summary>
    public static string T(string text)
    {
        // Empty or whitespace-only strings (icon-only buttons etc.) are never translated.
        if (string.IsNullOrEmpty(text)) return text;
        if (!IsGerman) return text;
        // The neutral Localization/Lang.resx (embedded in the main assembly) is the fallback for
        // any key missing from the German satellite, so lookups never throw for unknown keys.
        try { return German.GetString(text, GermanCulture) ?? text; }
        catch (MissingManifestResourceException) { return text; }
    }

    /// <summary>Returns the translation with {0}-style placeholders substituted.</summary>
    public static string F(string text, params object[] args) =>
        string.Format(CultureInfo.CurrentCulture, T(text), args);

    /// <summary>
    /// Persists the opposite language and restarts the application so every window and status
    /// label is re-rendered in the new language.
    /// </summary>
    public static void ToggleAndRestart() => SetLanguageAndRestart(IsGerman ? "en" : "de");

    /// <summary>
    /// Persists <paramref name="next"/> as the UI language and restarts the application so every
    /// window and status label is re-rendered in the new language.
    /// </summary>
    public static void SetLanguageAndRestart(string next)
    {
        if (next != "de") next = "en";
        AppSettings.Current.Language = next;
        AppSettings.Current.Save();

        var startInfo = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false };
        foreach (string argument in Environment.GetCommandLineArgs()[1..])
            startInfo.ArgumentList.Add(argument);
        // Give this process a moment to exit and release the single-instance mutex.
        _ = Task.Run(async () =>
        {
            await Task.Delay(500);
            try { Process.Start(startInfo); }
            catch (Exception) { }
        });
        Application.Current.Shutdown();
    }
}