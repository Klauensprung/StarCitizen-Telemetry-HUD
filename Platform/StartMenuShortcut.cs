using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.CSharp.RuntimeBinder;

namespace StarCitizenOverlay;

internal static class StartMenuShortcut
{
    private const string ExecutableName = "StarCitizenOverlay.exe";
    internal const string EntryName = "Star Citizen Telemetry HUD.lnk";

    private static string? ShortcutPath()
    {
        string? programs = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
        return string.IsNullOrWhiteSpace(programs) ? null : Path.Combine(programs, EntryName);
    }

    /// <summary>True when the Start menu shortcut exists for the current user.</summary>
    internal static bool ExistsForCurrentUser()
    {
        string? path = ShortcutPath();
        return path is not null && File.Exists(path);
    }

    /// <summary>Removes the Start menu shortcut; throws when the file cannot be deleted.</summary>
    internal static void RemoveForCurrentUser()
    {
        string? path = ShortcutPath();
        if (path is not null && File.Exists(path)) File.Delete(path);
    }

    internal static void EnsureForCurrentUser()
    {
        string? executable = Environment.ProcessPath;
        if (!string.Equals(Path.GetFileName(executable), ExecutableName, StringComparison.OrdinalIgnoreCase)) return;

        try
        {
            Ensure(executable!, Environment.GetFolderPath(Environment.SpecialFolder.Programs));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or COMException
            or RuntimeBinderException or InvalidOperationException)
        {
            Trace.TraceWarning("Unable to add Start menu shortcut: {0}", error.Message);
        }
    }

    internal static void Ensure(string executable, string programs)
    {
        if (string.IsNullOrWhiteSpace(programs) || !File.Exists(executable)) return;
        Directory.CreateDirectory(programs);

        var shellType = Type.GetTypeFromProgID("WScript.Shell")
            ?? throw new InvalidOperationException("Windows Script Host is unavailable.");
        dynamic shell = Activator.CreateInstance(shellType)
            ?? throw new InvalidOperationException("Windows Script Host could not start.");
        try
        {
            string path = Path.Combine(programs, EntryName);
            dynamic shortcut = shell.CreateShortcut(path);
            try
            {
                string existingTarget = shortcut.TargetPath;
                if (File.Exists(existingTarget) &&
                    string.Equals(Path.GetFileName(existingTarget), ExecutableName, StringComparison.OrdinalIgnoreCase)) return;

                shortcut.TargetPath = executable;
                shortcut.WorkingDirectory = Path.GetDirectoryName(executable);
                shortcut.IconLocation = executable + ",0";
                shortcut.Description = "Open the Star Citizen telemetry overlay.";
                shortcut.Save();
            }
            finally { Marshal.ReleaseComObject(shortcut); }
        }
        finally { Marshal.ReleaseComObject(shell); }
    }
}
