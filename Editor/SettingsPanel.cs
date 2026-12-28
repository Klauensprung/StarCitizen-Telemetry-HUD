using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace StarCitizenOverlay;

/// <summary>
/// Settings page with collapsible sections: language, overlay behaviour, autostart,
/// links to the hotkey/voice panels, and the data folders.
/// </summary>
sealed class SettingsPanel : UserControl
{
    private readonly Controller controller;

    public SettingsPanel(Controller controller)
    {
        this.controller = controller;
        var scroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = new StackPanel { Margin = new Thickness(22, 16, 22, 18) }
        };
        Content = scroll;
        var root = (StackPanel)scroll.Content;

        BuildLanguage(root);
        BuildOverlay(root);
        BuildStartup(root);
        BuildDataAndFiles(root);
    }

    private void BuildLanguage(Panel root)
    {
        StackPanel section = Controller.AddGroup(root, "Language", true);
        var options = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 8) };
        var english = new RadioButton { Content = "English", GroupName = "Language", Margin = new Thickness(0, 0, 18, 0) };
        var german = new RadioButton { Content = "Deutsch", GroupName = "Language" };
        if (Loc.IsGerman) german.IsChecked = true;
        else english.IsChecked = true;
        options.Children.Add(english);
        options.Children.Add(german);
        section.Children.Add(options);

        var apply = Controller.AddButton(section, "Apply and restart",
            () => Loc.SetLanguageAndRestart(german.IsChecked == true ? "de" : "en"));
        // Only offer a restart when the selection differs from the saved language.
        apply.IsEnabled = (Loc.IsGerman ? "de" : "en") != AppSettings.Current.Language;
        english.Checked += (_, _) => apply.IsEnabled = true;
        german.Checked += (_, _) => apply.IsEnabled = true;
    }

    private void BuildOverlay(Panel root)
    {
        StackPanel section = Controller.AddGroup(root, "Overlay", true);
        var alwaysOnTop = new CheckBox
        {
            Content = Loc.T("Always on top"),
            IsChecked = AppSettings.Current.OverlayAlwaysOnTop,
            Margin = new Thickness(0, 4, 0, 4)
        };
        section.Children.Add(alwaysOnTop);
        alwaysOnTop.Checked += (_, _) => controller.SetOverlayAlwaysOnTop(true);
        alwaysOnTop.Unchecked += (_, _) => controller.SetOverlayAlwaysOnTop(false);
    }

    private void BuildStartup(Panel root)
    {
        StackPanel section = Controller.AddGroup(root, "Startup", true);
        var status = new TextBlock
        {
            Foreground = HudVisual.BrushFrom("#FFC18A"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 2, 0, 6)
        };

        var startWithWindows = new CheckBox
        {
            Content = Loc.T("Start with Windows"),
            IsChecked = StartMenuShortcut.ExistsForCurrentUser(),
            Margin = new Thickness(0, 4, 0, 2)
        };
        startWithWindows.Checked += (_, _) =>
        {
            status.Text = string.Empty;
            try
            {
                StartMenuShortcut.EnsureForCurrentUser();
                if (!StartMenuShortcut.ExistsForCurrentUser())
                {
                    startWithWindows.IsChecked = false;
                    status.Text = Loc.T("Couldn’t create the Start menu shortcut.");
                    return;
                }
                AppSettings.Current.StartWithWindows = true;
                AppSettings.Current.Save();
            }
            catch (Exception error)
            {
                startWithWindows.IsChecked = false;
                status.Text = Loc.F("Couldn’t update the Start menu shortcut. {0}", error.Message);
            }
        };
        startWithWindows.Unchecked += (_, _) =>
        {
            status.Text = string.Empty;
            try
            {
                StartMenuShortcut.RemoveForCurrentUser();
                AppSettings.Current.StartWithWindows = false;
                AppSettings.Current.Save();
            }
            catch (Exception error)
            {
                startWithWindows.IsChecked = true;
                status.Text = Loc.F("Couldn’t update the Start menu shortcut. {0}", error.Message);
            }
        };
        section.Children.Add(startWithWindows);
        section.Children.Add(status);

        var startMinimized = new CheckBox
        {
            Content = Loc.T("Start minimized to tray"),
            IsChecked = AppSettings.Current.StartMinimized,
            Margin = new Thickness(0, 6, 0, 4)
        };
        startMinimized.Checked += (_, _) => { AppSettings.Current.StartMinimized = true; AppSettings.Current.Save(); };
        startMinimized.Unchecked += (_, _) => { AppSettings.Current.StartMinimized = false; AppSettings.Current.Save(); };
        section.Children.Add(startMinimized);
    }

    private static void BuildDataAndFiles(Panel root)
    {
        StackPanel section = Controller.AddGroup(root, "Data and files", false);
        string appData = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "StarCitizenOverlay");
        string localAppData = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "StarCitizenOverlay");

        var grid = new Grid { Margin = new Thickness(0, 4, 0, 8) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(190) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        AddPathRow(grid, 0, Loc.T("Settings and voice data"), appData);
        AddPathRow(grid, 1, Loc.T("Layout data"), localAppData);
        section.Children.Add(grid);

        Controller.AddButton(section, "Open data folder", () => OpenFolder(appData));
    }

    private static void AddPathRow(Grid grid, int row, string label, string path)
    {
        if (grid.RowDefinitions.Count <= row) grid.RowDefinitions.Add(new RowDefinition());
        var labelBlock = new TextBlock
        {
            Text = label,
            Foreground = HudVisual.BrushFrom("#B9D0DB"),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 2, 10, 2)
        };
        Grid.SetRow(labelBlock, row);
        grid.Children.Add(labelBlock);
        var pathBlock = new TextBlock
        {
            Text = path,
            Foreground = HudVisual.BrushFrom("#83E4DA"),
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 2, 0, 2)
        };
        Grid.SetColumn(pathBlock, 1);
        Grid.SetRow(pathBlock, row);
        grid.Children.Add(pathBlock);
    }

    private static void OpenFolder(string path)
    {
        try
        {
            Directory.CreateDirectory(path);
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception) { /* opening Explorer is best-effort */ }
    }
}