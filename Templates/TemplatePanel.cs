using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace StarCitizenOverlay;

/// <summary>
/// Template library tab: lists the built-in Flight HUD and the user templates found in
/// %AppData%\StarCitizenOverlay\templates, and lets the user insert, import, export or delete them.
/// </summary>
sealed class TemplatePanel : UserControl
{
    public event Action<Template>? Insert;

    private readonly ListBox _list = new() { Margin = new Thickness(0, 0, 0, 8) };
    private readonly Button _insertButton = new() { Content = "Insert", IsEnabled = false };
    private readonly Button _importButton = new() { Content = "Import file…" };
    private readonly Button _exportButton = new() { Content = "Export…", IsEnabled = false };
    private readonly Button _deleteButton = new() { Content = "Delete", IsEnabled = false };

    public TemplatePanel()
    {
        Background = HudVisual.BrushFrom("#101824");
        Foreground = HudVisual.BrushFrom("#E2F1F6");
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 13;

        _insertButton.Content = Loc.T("Insert");
        _importButton.Content = Loc.T("Import file…");
        _exportButton.Content = Loc.T("Export…");
        _deleteButton.Content = Loc.T("Delete");

        // The built-in Flight HUD is listed first; its widgets are generated from flight-hud.json.
        _list.Items.Add(new TemplateRow(new Template { Key = FlightHudTemplate.Key, Name = Loc.T("Flight HUD") }, isUser: false));
        foreach (var template in TemplateLibrary.LoadUserTemplates())
            _list.Items.Add(new TemplateRow(template, isUser: true));

        _list.SelectionChanged += (_, _) => UpdateButtons();
        if (_list.Items.Count > 0)
            _list.SelectedIndex = 0;

        _insertButton.Click += (_, _) =>
        {
            if (_list.SelectedItem is TemplateRow { Template: { } template })
                Insert?.Invoke(template);
        };
        _importButton.Click += (_, _) => Import();
        _exportButton.Click += (_, _) => Export();
        _deleteButton.Click += (_, _) => Delete();

        var buttons = new WrapPanel { Orientation = Orientation.Horizontal };
        foreach (var button in new Button[] { _insertButton, _importButton, _exportButton, _deleteButton })
        {
            button.Padding = new Thickness(10, 3, 10, 3);
            button.Margin = new Thickness(0, 0, 6, 0);
            buttons.Children.Add(button);
        }

        var content = new DockPanel { LastChildFill = true, Margin = new Thickness(10) };
        content.Children.Add(buttons);
        content.Children.Add(_list);
        DockPanel.SetDock(buttons, Dock.Bottom);
        Content = content;
    }

    private void UpdateButtons()
    {
        var selected = _list.SelectedItem as TemplateRow;
        _insertButton.IsEnabled = selected != null;
        _exportButton.IsEnabled = selected != null;
        _deleteButton.IsEnabled = selected?.IsUser == true;
    }

    private void Import()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = Loc.T("Import template"),
            Filter = Loc.T("Template or layout (*.json)|*.json|All files (*.*)|*.*")
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true)
            return;
        try
        {
            string path = TemplateLibrary.Import(dialog.FileName);
            var template = TemplateLibrary.Parse(File.ReadAllText(path))!;
            _list.Items.Add(new TemplateRow(template, isUser: true));
            _list.SelectedItem = _list.Items[^1];
        }
        catch (Exception ex)
        {
            MessageBox.Show(Window.GetWindow(this), Loc.F("Couldn't import the template.\n\n{0}", ex.Message),
                Loc.T("Import"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void Export()
    {
        if (_list.SelectedItem is not TemplateRow { Template: { } template })
            return;
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = Loc.T("Export template"),
            Filter = Loc.T("Template (*.json)|*.json"),
            FileName = TemplateLibrary.SanitizeFileName(template.Name) + ".json",
            DefaultExt = ".json"
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true)
            return;
        try
        {
            // Export the widgets of the built-in template by regenerating them from the spec.
            Template exportTemplate = template;
            if (string.IsNullOrEmpty(template.FilePath) && template.Key == FlightHudTemplate.Key)
            {
                exportTemplate = new Template
                {
                    Key = template.Key,
                    Name = template.Name,
                    Widgets = [.. FlightHudTemplate.Build(SystemParameters.WorkArea, template.Name)]
                };
            }
            TemplateLibrary.Save(exportTemplate, dialog.FileName);
            MessageBox.Show(Window.GetWindow(this), Loc.F("Exported to\n{0}", dialog.FileName), Loc.T("Export"),
                MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(Window.GetWindow(this), Loc.F("Couldn't export the template.\n\n{0}", ex.Message),
                Loc.T("Export"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void Delete()
    {
        if (_list.SelectedItem is not TemplateRow { IsUser: true, Template: { } template })
            return;
        try
        {
            TemplateLibrary.Delete(template);
            _list.Items.Remove(_list.SelectedItem);
            _list.SelectedIndex = _list.Items.Count > 0 ? 0 : -1;
        }
        catch (Exception ex)
        {
            MessageBox.Show(Window.GetWindow(this), Loc.F("Couldn't delete the template.\n\n{0}", ex.Message),
                Loc.T("Delete"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private sealed class TemplateRow : StackPanel
    {
        public Template Template { get; }
        public bool IsUser { get; }

        public TemplateRow(Template template, bool isUser)
        {
            Template = template;
            IsUser = isUser;
            Orientation = Orientation.Vertical;
            Margin = new Thickness(2);

            Children.Add(new TextBlock
            {
                Text = Loc.T(template.Name),
                FontWeight = FontWeights.SemiBold,
                Foreground = Brushes.White
            });
            Children.Add(new TextBlock
            {
                Text = Describe(),
                FontSize = 11,
                Foreground = Brushes.Silver,
                TextWrapping = TextWrapping.Wrap
            });
        }

        private string Describe()
        {
            if (string.IsNullOrEmpty(Template.FilePath) && Template.Key == FlightHudTemplate.Key)
                return Loc.T("Built-in · generated from flight-hud.json");
            int count;
            try
            {
                count = TemplateLibrary.ReadWidgets(Template.FilePath)?.Count ?? Template.Widgets.Count;
            }
            catch
            {
                count = Template.Widgets.Count;
            }
            return Loc.F("Saved · {0} widgets", count);
        }
    }
}

