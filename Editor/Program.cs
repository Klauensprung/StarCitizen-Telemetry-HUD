using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ROBdk97.ScLocalTelemetry.Models;
using Forms = System.Windows.Forms;

namespace StarCitizenOverlay;

static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        using var wake = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\StarCitizenOverlay.OpenSettings");
        using var singleton = new Mutex(true, @"Local\StarCitizenOverlay", out bool first);
        if (!first)
        {
            wake.Set();
            return 0;
        }
        if (args.Contains("--selftest-templates"))
            return TemplateSelfTest.Run();
        if (AppSettings.Current.StartWithWindows)
            StartMenuShortcut.EnsureForCurrentUser();
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("pack://application:,,,/StarCitizenOverlay;component/Controls/HudControls.xaml", UriKind.Absolute)
        });
        var window = new Controller(args.Contains("--demo"), args.Contains("--explorer"), args.Contains("--hotkeys"), args.Contains("--voice"));
        app.MainWindow = window;
        var registration = ThreadPool.RegisterWaitForSingleObject(wake, (_, _) =>
        {
            if (!window.Dispatcher.HasShutdownStarted)
                _ = window.Dispatcher.BeginInvoke(window.OpenSettings);
        }, null, Timeout.Infinite, false);
        try
        {
            window.Show();
            return app.Run();
        }
        finally { registration.Unregister(null); }
    }
}

sealed class Controller : Window
{
    private readonly Feed feed;
    private readonly StateCatalog stateCatalog;
    private readonly GameHotkeys gameHotkeys;
    private readonly VoiceCommands voice;
    private readonly Layout layout;
    private readonly CancellationTokenSource stop = new();
    private readonly DispatcherTimer timer;
    private readonly List<(Widget Widget, HudWindow Window)> hud = [];
    private readonly Forms.NotifyIcon tray;
    private readonly System.Drawing.Icon trayIcon;
    private readonly ListBox widgets = new() { MinHeight = 155 };
    private readonly ComboBox field = new() { IsEditable = true, IsTextSearchEnabled = true };
    private readonly ComboBox display = new() { ItemsSource = Enum.GetValues<Display>() };
    private readonly ComboBox group = new() { IsEditable = true, IsTextSearchEnabled = true };
    private readonly TextBox label = new(), headerText = new(), min = new(), max = new(), unit = new(), decimals = new();
    private readonly ColorPickerButton color = new();
    private readonly TextBox opacity = new(), width = new(), height = new();
    private readonly CheckBox enabled = new() { Content = Loc.T("Show widget") };
    private readonly CheckBox automatic = new() { Content = Loc.T("Use gauge maximum where available") };
    private readonly CheckBox percent = new() { Content = Loc.T("Show value as a percentage of the range") };
    private readonly TextBlock connection = new(), mode = new(), notice = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Button editButton, hideButton, applyButton, discardButton, removeButton, duplicateButton;
    private readonly Button flightHudButton;
    private readonly Button stateRulesButton;
    private StateRule[] draftRules = [];
    private readonly Border preview = new();
    private Widget? previewWidget;
    private HudVisual? previewVisual;
    private TelemetryExplorer? explorer;
    private TemplatePanel? templatesPanel;
    private VoicePanel? voicePanel;
    private HotkeyPanel? hotkeysPanel;
    private SettingsPanel? settingsPanel;
    private TabControl centerTabs = null!;
    private TabItem editorTab = null!, templatesTab = null!, voiceTab = null!, hotkeysTab = null!,
        explorerTab = null!, stateRulesTab = null!, settingsTab = null!;
    private bool loadingWidget;
    private string? validationNotice;
    private readonly FrameworkElement editor;
    private readonly HashSet<string> collapsedGroups = new(StringComparer.OrdinalIgnoreCase);
    private Widget? selectedWidget, dragCandidate, draggedWidget;
    private (int Index, Widget Widget)? removedWidget;
    private Point dragOrigin;
    private bool rebuildingList;
    private bool editing, hidden, quitting, hotkeysAvailable;
    private readonly bool demo;
    private IntPtr handle;

    public Controller(bool demo, bool openExplorer = false, bool openHotkeys = false, bool openVoice = false)
    {
        this.demo = demo;
        stateCatalog = new StateCatalog(demo);
        feed = new Feed(demo ? null : stateCatalog);
        gameHotkeys = new GameHotkeys(feed, demo, stop.Token);
        voice = new VoiceCommands(demo, stop.Token, RunVoiceActionAsync);
        string? loadError = stateCatalog.ReadError;
        try { layout = Layout.Load(demo); }
        catch (Exception ex) { layout = new(); loadError = Loc.F("Couldn’t load saved layout. {0}", ex.Message); }

        Title = "Star Citizen Overlay";
        var icon = new Uri("pack://application:,,,/Assets/StarCitizenTelemetryHud.ico");
        Icon = BitmapFrame.Create(icon);
        using (var stream = Application.GetResourceStream(icon).Stream)
        using (var resource = new System.Drawing.Icon(stream))
            trayIcon = (System.Drawing.Icon)resource.Clone();
        Width = 1080;
        Height = 744;
        MinWidth = 920;
        MinHeight = 565;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
#pragma warning disable WPF0001
        ThemeMode = ThemeMode.Dark;
#pragma warning restore WPF0001
        Background = HudVisual.BrushFrom("#101824");
        Foreground = HudVisual.BrushFrom("#E2F1F6");
        Resources[SystemColors.AccentColorBrushKey] = HudVisual.BrushFrom("#83E4DA");
        Resources[SystemColors.AccentColorLight1BrushKey] = HudVisual.BrushFrom("#83E4DA");
        Resources[SystemColors.AccentColorLight2BrushKey] = HudVisual.BrushFrom("#ADEDE6");
        Resources[SystemColors.AccentColorDark1BrushKey] = HudVisual.BrushFrom("#244356");
        Resources[SystemColors.AccentColorDark2BrushKey] = HudVisual.BrushFrom("#244356");
        Resources[SystemColors.AccentColorDark3BrushKey] = HudVisual.BrushFrom("#244356");
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 13;

        var body = new DockPanel { Background = Background };
        Content = body;
        var header = new DockPanel { Margin = new Thickness(24, 15, 24, 15), LastChildFill = true };
        DockPanel.SetDock(header, Dock.Top);
        body.Children.Add(header);
        var toolbar = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(toolbar, Dock.Right);
        header.Children.Add(toolbar);
        editButton = AddButton(toolbar, "", ToggleEditing);
        hideButton = AddButton(toolbar, "", ToggleVisibility);
        AddButton(toolbar, "To tray", Hide);
        AddButton(toolbar, "Exit", Exit);
        var heading = new StackPanel();
        header.Children.Add(heading);
        heading.Children.Add(Heading("Star Citizen Overlay", 23));
        connection.Foreground = HudVisual.BrushFrom("#83E4DA");
        connection.Margin = new Thickness(0, 3, 0, 0);
        heading.Children.Add(connection);

        var columns = new Grid();
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(214) });
        columns.ColumnDefinitions.Add(new ColumnDefinition());
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(358) });

        // The auxiliary windows live as tabs next to the widget editor; their content is
        // created lazily the first time a tab is selected (see EnsureTabContent).
        editorTab = new TabItem { Header = Loc.T("Editor"), Content = columns };
        templatesTab = new TabItem { Header = Loc.T("Templates") };
        voiceTab = new TabItem { Header = Loc.T("Voice commands") };
        hotkeysTab = new TabItem { Header = Loc.T("Hotkeys") };
        explorerTab = new TabItem { Header = Loc.T("Telemetry explorer") };
        settingsTab = new TabItem { Header = Loc.T("Settings") };
        stateRulesTab = new TabItem
        {
            Header = Loc.T("State rules"),
            Content = new TextBlock
            {
                Text = Loc.T("Select a widget in the editor, then press “Edit state rules”."),
                Margin = new Thickness(24, 18, 24, 0),
                Foreground = HudVisual.BrushFrom("#B9D0DB")
            }
        };
        centerTabs = new TabControl { Items = { editorTab, templatesTab, voiceTab, hotkeysTab, explorerTab, settingsTab, stateRulesTab } };
        centerTabs.SelectionChanged += (_, _) => EnsureTabContent();
        body.Children.Add(centerTabs);
        centerTabs.SelectedItem = editorTab;

        var navigation = new DockPanel { Margin = new Thickness(16, 17, 16, 12) };
        columns.Children.Add(PanelFrame(navigation, "#131E2B", new Thickness(0, 1, 1, 0)));
        var navTitle = Heading("Widgets", 17);
        navTitle.Margin = new Thickness(4, 0, 0, 13);
        DockPanel.SetDock(navTitle, Dock.Top);
        navigation.Children.Add(navTitle);
        var listActions = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
        DockPanel.SetDock(listActions, Dock.Bottom);
        navigation.Children.Add(listActions);
        AddButton(listActions, "+ Add widget", AddWidget);
        flightHudButton = AddButton(listActions, "+ Flight HUD template", AddFlightHud);
        AddButton(listActions, "Templates…", OpenTemplates);
        AddButton(listActions, "Import layout", ImportLayout);
        AddButton(listActions, "Export layout", ExportLayout);
        duplicateButton = AddButton(listActions, "Duplicate selected", DuplicateSelected);
        removeButton = AddButton(listActions, "Remove selected", RemoveWidget);
        widgets.Background = Brushes.Transparent;
        widgets.BorderThickness = new Thickness(0);
        widgets.Padding = new Thickness(0);
        navigation.Children.Add(widgets);
        widgets.SelectionChanged += (_, _) =>
        {
            if (rebuildingList || (widgets.SelectedItem as ListBoxItem)?.Tag is not Widget selected) return;
            if (ReferenceEquals(selectedWidget, selected)) return;
            selectedWidget = selected;
            LoadWidget();
        };
        widgets.PreviewMouseMove += BeginWidgetDrag;
        widgets.PreviewMouseLeftButtonUp += (_, _) => dragCandidate = null;
        PreviewKeyDown += (_, e) =>
        {
            if ((Keyboard.Modifiers & ModifierKeys.Control) == 0) return;
            if (e.Key == Key.D)
            {
                DuplicateSelected();
                e.Handled = true;
            }
            else if (e.Key == Key.Z && removedWidget is not null &&
                     Keyboard.FocusedElement is not System.Windows.Controls.Primitives.TextBoxBase)
            {
                // Keep the native undo for text edits inside text boxes.
                UndoRemoval();
                e.Handled = true;
            }
        };

        var previewPanel = new DockPanel { Margin = new Thickness(22, 18, 22, 15) };
        var previewFrame = PanelFrame(previewPanel, "#101824", new Thickness(0, 1, 1, 0));
        Grid.SetColumn(previewFrame, 1);
        columns.Children.Add(previewFrame);
        var previewHeading = Heading("Widget preview", 17);
        DockPanel.SetDock(previewHeading, Dock.Top);
        previewPanel.Children.Add(previewHeading);
        mode.TextWrapping = TextWrapping.Wrap;
        mode.Foreground = HudVisual.BrushFrom("#B9D0DB");
        mode.Margin = new Thickness(0, 12, 0, 0);
        DockPanel.SetDock(mode, Dock.Bottom);
        previewPanel.Children.Add(mode);
        var previewSurface = PanelFrame(preview, "#0B131E", new Thickness(1));
        previewSurface.Margin = new Thickness(0, 13, 0, 0);
        previewSurface.CornerRadius = new CornerRadius(6);
        previewPanel.Children.Add(previewSurface);

        var inspector = new DockPanel();
        var inspectorFrame = PanelFrame(inspector, "#131E2B", new Thickness(0, 1, 0, 0));
        Grid.SetColumn(inspectorFrame, 2);
        columns.Children.Add(inspectorFrame);
        var inspectorTitle = Heading("Widget settings", 17);
        inspectorTitle.Margin = new Thickness(18, 17, 18, 11);
        DockPanel.SetDock(inspectorTitle, Dock.Top);
        inspector.Children.Add(inspectorTitle);
        var footer = new StackPanel { Margin = new Thickness(18, 10, 18, 12) };
        DockPanel.SetDock(footer, Dock.Bottom);
        inspector.Children.Add(footer);
        notice.Foreground = HudVisual.BrushFrom("#FFC18A");
        notice.Text = loadError ?? "";
        footer.Children.Add(notice);
        var footerActions = new StackPanel { Orientation = Orientation.Horizontal };
        footer.Children.Add(footerActions);
        applyButton = AddButton(footerActions, "Apply changes", Apply);
        applyButton.Background = HudVisual.BrushFrom("#83E4DA");
        applyButton.Foreground = HudVisual.BrushFrom("#101824");
        discardButton = AddButton(footerActions, "Discard edits", LoadWidget);

        var form = new StackPanel { Margin = new Thickness(18, 0, 14, 8) };
        editor = form;
        var scroll = new ScrollViewer { Content = form, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        inspector.Children.Add(scroll);
        var source = AddGroup(form, "Data source", true);
        AddField(source, "Telemetry field", field);
        AddButton(source, "Browse telemetry", () => OpenExplorer(true));
        AddButton(source, "Refresh field list", RefreshFields);
        AddField(source, "Widget name", label);
        var format = AddGroup(form, "Display", true);
        AddField(format, "Display format", display);
        AddField(format, "Overlay header (optional)", headerText);
        AddField(format, "", enabled);
        AddField(format, "Overlay group (type a name or leave blank)", group);
        stateRulesButton = AddButton(format, "Edit state rules", EditStateRules);
        var range = AddGroup(form, "Range and values", false);
        AddField(range, "", automatic);
        AddPair(range, "Minimum", min, "Maximum", max);
        AddField(range, "", percent);
        AddPair(range, "Unit suffix", unit, "Decimal places (0–4)", decimals);
        var appearance = AddGroup(form, "Appearance and size", false);
        AddPair(appearance, "Accent color", color, "Opacity (10–100%)", opacity);
        AddPair(appearance, "Width (120–800)", width, "Height (48–450)", height);
        form.AddHandler(System.Windows.Controls.Primitives.TextBoxBase.TextChangedEvent, new TextChangedEventHandler((_, _) => UpdateDraft()));
        display.SelectionChanged += (_, _) =>
        {
            if (!loadingWidget && height.Text == "68" && display.SelectedItem is Display.Dial)
                height.Text = "150";
            else if (!loadingWidget && height.Text == "68" && display.SelectedItem is Display.Compass)
            {
                height.Text = "124";
                if (width.Text == "240") width.Text = "124";
            }
            else if (!loadingWidget && height.Text == "68" && display.SelectedItem is Display.HeadingBar)
            {
                height.Text = "76";
                if (width.Text == "240") width.Text = "320";
            }
            else if (!loadingWidget && height.Text == "68" && display.SelectedItem is Display.Tape)
                height.Text = "300";
            else if (!loadingWidget && height.Text == "68" && display.SelectedItem is Display.Shield)
                height.Text = "64";
            UpdateDraft();
        };
        color.ColorPicked += (_, _) => UpdateDraft();
        field.SelectionChanged += (_, _) => Dispatcher.BeginInvoke(UpdateDraft, DispatcherPriority.Background);
        group.SelectionChanged += (_, _) => Dispatcher.BeginInvoke(UpdateDraft, DispatcherPriority.Background);
        foreach (var checkBox in new[] { enabled, automatic, percent })
        {
            checkBox.Checked += (_, _) => UpdateDraft();
            checkBox.Unchecked += (_, _) => UpdateDraft();
        }

        tray = new Forms.NotifyIcon
        {
            Icon = trayIcon,
            Text = Loc.T("Star Citizen Overlay"),
            Visible = true,
            ContextMenuStrip = new Forms.ContextMenuStrip()
        };
        tray.ContextMenuStrip.Items.Add(Loc.T("Open settings"), null, (_, _) => OpenSettings());
        tray.ContextMenuStrip.Items.Add(Loc.T("Telemetry explorer"), null, (_, _) =>
        {
            OpenSettings();
            OpenExplorer(false);
        });
        tray.ContextMenuStrip.Items.Add(Loc.T("Hotkeys"), null, (_, _) =>
        {
            OpenSettings();
            OpenHotkeys();
        });
        tray.ContextMenuStrip.Items.Add(Loc.T("Voice commands"), null, (_, _) =>
        {
            OpenSettings();
            OpenVoice();
        });
        tray.ContextMenuStrip.Items.Add(Loc.T("Toggle drag mode"), null, (_, _) => ToggleEditing());
        tray.ContextMenuStrip.Items.Add(Loc.T("Toggle overlay visibility"), null, (_, _) => ToggleVisibility());
        tray.ContextMenuStrip.Items.Add(Loc.T("Exit"), null, (_, _) => Exit());
        tray.DoubleClick += (_, _) => OpenSettings();

        RefreshFields();
        RebuildList(layout.Widgets.FirstOrDefault());
        UpdateFlightHudButton();
        SourceInitialized += (_, _) => RegisterHotkeys();
        Loaded += (_, _) =>
        {
            SyncHud();
            if (!demo) _ = Task.Run(() => feed.RunAsync(stop.Token));
            if (openExplorer) OpenExplorer(false);
            if (openHotkeys) OpenHotkeys();
            if (openVoice) OpenVoice();
            if (AppSettings.Current.StartMinimized && !openExplorer && !openHotkeys && !openVoice) Hide();
        };
        Closing += OnClosing;
        timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        timer.Tick += (_, _) => RefreshHud();
        timer.Start();
        UpdateMode();
    }

    internal static TextBlock Heading(string title, double size) => new()
    {
        Text = Loc.T(title), FontSize = size, FontWeight = FontWeights.SemiBold
    };

    internal static Border PanelFrame(UIElement content, string background, Thickness border) => new()
    {
        Child = content, Background = HudVisual.BrushFrom(background),
        BorderBrush = HudVisual.BrushFrom("#293B4B"), BorderThickness = border
    };

    internal static StackPanel AddGroup(Panel parent, string title, bool expanded)
    {
        var group = new StackPanel();
        parent.Children.Add(new Expander
        {
            Header = Loc.T(title), Content = group, IsExpanded = expanded,
            HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(10, 7, 10, 6),
            Margin = new Thickness(0, 0, 0, 7)
        });
        return group;
    }

    internal static Button AddButton(Panel panel, string title, Action action)
    {
        var button = new Button
        {
            Content = Loc.T(title), Padding = new Thickness(11, 6, 11, 6), MinHeight = 31,
            Margin = new Thickness(0, 0, 7, 5), HorizontalAlignment = HorizontalAlignment.Left,
            Background = HudVisual.BrushFrom("#244356"), Foreground = Brushes.White,
            BorderBrush = HudVisual.BrushFrom("#4D7586")
        };
        button.Click += (_, _) => action();
        panel.Children.Add(button);
        return button;
    }

    private static void AddField(Panel form, string title, Control control)
    {
        var label = new Label
        {
            Content = Loc.T(title), Target = control, Foreground = HudVisual.BrushFrom("#C2D7E1"),
            Padding = new Thickness(0, 0, 0, 3)
        };
        if (title.Length > 0) form.Children.Add(label);
        control.Margin = new Thickness(0, 0, 0, 6);
        control.Padding = new Thickness(5, 3, 5, 3);
        if (control is CheckBox) control.Foreground = label.Foreground;
        form.Children.Add(control);
    }

    private static void AddPair(Panel form, string first, Control firstControl, string second, Control secondControl)
    {
        var pair = new Grid();
        pair.ColumnDefinitions.Add(new ColumnDefinition());
        pair.ColumnDefinitions.Add(new ColumnDefinition());
        var left = new StackPanel { Margin = new Thickness(0, 0, 8, 0) };
        var right = new StackPanel();
        Grid.SetColumn(right, 1);
        AddField(left, first, firstControl);
        AddField(right, second, secondControl);
        pair.Children.Add(left);
        pair.Children.Add(right);
        form.Children.Add(pair);
    }

    private Widget? Selected => selectedWidget;

    private void RebuildList(Widget? selected, bool reloadEditor = true)
    {
        rebuildingList = true;
        selectedWidget = selected;
        widgets.Items.Clear();
        var groups = layout.Widgets.ToLookup(widget => widget.Group?.Trim() ?? "", StringComparer.OrdinalIgnoreCase);
        foreach (string name in groups.Select(group => group.Key).Append("").Distinct(StringComparer.OrdinalIgnoreCase)
                     .OrderBy(name => name.Length == 0 ? 1 : 0).ThenBy(name => name, StringComparer.CurrentCultureIgnoreCase))
        {
            bool expanded = !collapsedGroups.Contains(name);
            string title = name.Length == 0 ? Loc.T("Ungrouped") : name;
            var headingButton = new Button
            {
                HorizontalContentAlignment = HorizontalAlignment.Left, MinHeight = 30,
                Padding = new Thickness(6, 3, 6, 3), Background = HudVisual.BrushFrom("#1C2B3B"),
                Foreground = Foreground, BorderBrush = HudVisual.BrushFrom("#293B4B")
            };
            var heading = new TextBlock
            {
                Text = (expanded ? "▾  " : "▸  ") + title,
                TextTrimming = TextTrimming.CharacterEllipsis, FontWeight = FontWeights.SemiBold
            };
            headingButton.Content = heading;
            headingButton.ToolTip = title;
            System.Windows.Automation.AutomationProperties.SetName(headingButton,
                Loc.F(expanded ? "Collapse {0}" : "Expand {0}", title));
            headingButton.Click += (_, _) =>
            {
                bool restoreFocus = headingButton.IsKeyboardFocusWithin;
                if (!collapsedGroups.Add(name)) collapsedGroups.Remove(name);
                RebuildList(Selected, false);
                var replacement = widgets.Items.OfType<ListBoxItem>()
                    .First(item => item.Tag is string key && Layout.SameGroup(key, name));
                widgets.ScrollIntoView(replacement);
                if (restoreFocus) ((Button)replacement.Content).Focus();
            };
            var headerItem = new ListBoxItem
            {
                Content = headingButton, Tag = name, Focusable = false, HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Padding = new Thickness(0), Margin = new Thickness(0, 5, 0, 0)
            };
            ConfigureGroupDrop(headerItem, name);
            widgets.Items.Add(headerItem);
            if (!expanded) continue;

            foreach (var widget in groups[name])
            {
                var summary = new StackPanel { Margin = new Thickness(12, 5, 4, 5) };
                summary.Children.Add(new TextBlock
                {
                    Text = widget.Label, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis
                });
                summary.Children.Add(new TextBlock
                {
                    Text = widget.Display + (widget.Enabled ? "" : Loc.T(" · Hidden")), FontSize = 12,
                    Foreground = HudVisual.BrushFrom("#B9D0DB"), Margin = new Thickness(0, 3, 0, 0)
                });
                var item = new ListBoxItem { Content = summary, Tag = widget, ToolTip = widget.Field };
                item.PreviewMouseLeftButtonDown += (_, args) =>
                {
                    dragCandidate = widget;
                    dragOrigin = args.GetPosition(widgets);
                };
                ConfigureGroupDrop(item, name);
                widgets.Items.Add(item);
                if (ReferenceEquals(widget, selected)) widgets.SelectedItem = item;
            }
        }
        rebuildingList = false;
        if (reloadEditor) LoadWidget();
    }

    private void BeginWidgetDrag(object sender, MouseEventArgs args)
    {
        if (dragCandidate is not Widget widget) return;
        if (args.LeftButton != MouseButtonState.Pressed)
        {
            dragCandidate = null;
            return;
        }
        Vector distance = args.GetPosition(widgets) - dragOrigin;
        if (Math.Abs(distance.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(distance.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        dragCandidate = null;
        draggedWidget = widget;
        try { DragDrop.DoDragDrop(widgets, new DataObject("StarCitizenOverlay.Widget", "Widget"), DragDropEffects.Move); }
        finally { draggedWidget = null; }
    }

    private void ConfigureGroupDrop(ListBoxItem item, string targetGroup)
    {
        item.AllowDrop = true;
        item.PreviewDragOver += (_, args) =>
        {
            args.Effects = draggedWidget is Widget source && !Layout.SameGroup(source.Group, targetGroup)
                ? DragDropEffects.Move : DragDropEffects.None;
            args.Handled = true;
        };
        item.PreviewDrop += (_, args) =>
        {
            args.Handled = true;
            args.Effects = draggedWidget is Widget source && MoveToGroup(source, targetGroup)
                ? DragDropEffects.Move : DragDropEffects.None;
        };
    }

    private bool MoveToGroup(Widget widget, string targetGroup)
    {
        if (Layout.SameGroup(widget.Group, targetGroup) || !layout.Widgets.Any(item => ReferenceEquals(item, widget)))
            return false;
        widget.Group = targetGroup;
        collapsedGroups.Remove(targetGroup);
        bool sameSelection = ReferenceEquals(Selected, widget);
        if (sameSelection) RefreshGroupChoices(targetGroup);
        RebuildList(widget, !sameSelection);
        if (widgets.SelectedItem is ListBoxItem selected) widgets.ScrollIntoView(selected);
        Save();
        if (sameSelection) UpdateDraft();
        return true;
    }

    private void RefreshGroupChoices(string text)
    {
        bool wasLoading = loadingWidget;
        loadingWidget = true;
        group.ItemsSource = layout.Widgets.Select(item => item.Group)
            .Where(name => !string.IsNullOrWhiteSpace(name)).Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(name => name, StringComparer.CurrentCultureIgnoreCase).ToArray();
        group.Text = text;
        loadingWidget = wasLoading;
    }

    private void RefreshFields()
    {
        loadingWidget = true;
        string previous = field.Text;
        field.ItemsSource = feed.Fields.Concat(layout.Widgets.Select(widget => widget.Field)).Distinct().Order().ToArray();
        field.Text = previous;
        loadingWidget = false;
    }

    private void LoadWidget()
    {
        var widget = Selected;
        editor.IsEnabled = widget is not null;
        if (widget is null)
        {
            UpdateDraft();
            return;
        }

        loadingWidget = true;
        field.Text = widget.Field;
        label.Text = widget.Label;
        headerText.Text = widget.Header;
        draftRules = widget.StateRules ?? [];
        RefreshGroupChoices(widget.Group ?? "");
        display.SelectedItem = widget.Display;
        automatic.IsChecked = widget.AutomaticRange;
        min.Text = widget.Min.ToString("G", CultureInfo.CurrentCulture);
        max.Text = widget.Max.ToString("G", CultureInfo.CurrentCulture);
        unit.Text = widget.Unit;
        decimals.Text = widget.Decimals.ToString(CultureInfo.CurrentCulture);
        color.HexColor = widget.Color;
        opacity.Text = Math.Round(widget.Opacity * 100).ToString(CultureInfo.CurrentCulture);
        width.Text = widget.Width.ToString(CultureInfo.CurrentCulture);
        height.Text = widget.Height.ToString(CultureInfo.CurrentCulture);
        percent.IsChecked = widget.ShowPercent;
        enabled.IsChecked = widget.Enabled;
        loadingWidget = false;
        UpdateDraft();
    }

    private void AddWidget()
    {
        InsertWidget(new Widget());
    }

    private void AddFlightHud()
    {
        Widget[] widgets;
        string group;
        try
        {
            foreach (var widget in FlightHudTemplate.FindWidgets(layout.Widgets))
                layout.Widgets.Remove(widget);
            group = FlightHudTemplate.NextGroupName(layout.Widgets);
            widgets = FlightHudTemplate.Build(SystemParameters.WorkArea, group);
        }
        catch (Exception ex)
        {
            notice.Text = Loc.F("Couldn’t build the Flight HUD template. {0}", ex.Message);
            return;
        }
        collapsedGroups.Remove(group);
        layout.Widgets.AddRange(widgets);
        RebuildList(widgets[0]);
        SyncHud();
        Save();
        UpdateFlightHudButton();
    }

    private void UpdateFlightHudButton() =>
        flightHudButton.Content = Loc.T(FlightHudTemplate.FindWidgets(layout.Widgets).Length == 0
            ? "+ Flight HUD template" : "Regenerate Flight HUD");

    private void InsertUserTemplate(Template template)
    {
        Rect area = SystemParameters.WorkArea;
        var widgets = template.Widgets.Select(widget =>
        {
            widget.X = Math.Clamp(widget.X, area.Left + 8, Math.Max(area.Left + 8, area.Right - widget.Width - 8));
            widget.Y = Math.Clamp(widget.Y, area.Top + 8, Math.Max(area.Top + 8, area.Bottom - widget.Height - 8));
            return widget;
        }).ToList();
        layout.Widgets.AddRange(widgets);
        RebuildList(widgets[0]);
        SyncHud();
        Save();
        UpdateFlightHudButton();
        notice.Text = Loc.F("Inserted template “{0}” ({1} widgets).", template.Name, widgets.Count);
    }

    /// <summary>Builds the lazily shown tab content for the currently selected tab.</summary>
    private void EnsureTabContent()
    {
        if (ReferenceEquals(centerTabs.SelectedItem, templatesTab) && templatesPanel is null)
        {
            templatesPanel = new TemplatePanel();
            templatesPanel.Insert += template =>
            {
                centerTabs.SelectedItem = editorTab;
                if (template.Key == FlightHudTemplate.Key) AddFlightHud();
                else InsertUserTemplate(template);
            };
            templatesTab.Content = templatesPanel;
        }
        if (ReferenceEquals(centerTabs.SelectedItem, voiceTab) && voicePanel is null)
        {
            voicePanel = new VoicePanel(voice);
            voiceTab.Content = voicePanel;
        }
        if (ReferenceEquals(centerTabs.SelectedItem, hotkeysTab) && hotkeysPanel is null)
        {
            hotkeysPanel = new HotkeyPanel(gameHotkeys);
            hotkeysTab.Content = hotkeysPanel;
        }
        if (ReferenceEquals(centerTabs.SelectedItem, settingsTab) && settingsPanel is null)
        {
            settingsPanel = new SettingsPanel(this);
            settingsTab.Content = settingsPanel;
        }
        if (ReferenceEquals(centerTabs.SelectedItem, explorerTab))
            EnsureExplorer();
    }

    private void OpenTemplates() => centerTabs.SelectedItem = templatesTab;

    private void ExportLayout()
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = Loc.T("Export layout"),
            Filter = Loc.T("Layout (*.json)|*.json"),
            FileName = "star-citizen-overlay-layout.json",
            DefaultExt = ".json"
        };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            TemplateLibrary.Save(new Template { Name = "Overlay layout", Widgets = [.. layout.Widgets] },
                dialog.FileName);
            notice.Text = Loc.F("Exported {0} widgets.", layout.Widgets.Count);
        }
        catch (Exception ex)
        {
            notice.Text = Loc.F("Couldn’t export layout. {0}", ex.Message);
        }
    }

    private void ImportLayout()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = Loc.T("Import layout"),
            Filter = Loc.T("Layout or template (*.json)|*.json|All files (*.*)|*.*")
        };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            List<Widget>? widgets = TemplateLibrary.ReadWidgets(dialog.FileName);
            if (widgets is null)
            {
                notice.Text = Loc.T("That file doesn’t contain any widgets.");
                return;
            }
            layout.Widgets.AddRange(widgets);
            RebuildList(widgets[0]);
            SyncHud();
            Save();
            UpdateFlightHudButton();
            notice.Text = Loc.F("Imported {0} widgets.", widgets.Count);
        }
        catch (Exception ex)
        {
            notice.Text = Loc.F("Couldn’t import layout. {0}", ex.Message);
        }
    }
    private void InsertWidget(Widget widget)
    {
        double step = (layout.Widgets.Count % 8) * 34;
        widget.X = 100 + step;
        widget.Y = 150 + step;
        if (Selected is Widget selected && !string.IsNullOrWhiteSpace(selected.Group))
        {
            widget.Group = selected.Group;
            widget.X = selected.X;
            widget.Y = selected.Y + selected.Height + 12;
        }
        layout.Widgets.Add(widget);
        RebuildList(widget);
        SyncHud();
        Save();
    }

    private void EnsureExplorer()
    {
        if (explorer is not null) return;
        explorer = new TelemetryExplorer(feed, demo, Sample, null, stateCatalog);
        explorer.Picked += widget =>
        {
            centerTabs.SelectedItem = editorTab;
            if (explorer!.IsPickField)
            {
                RefreshFields();
                field.Text = widget.Field;
                UpdateDraft();
            }
            else
            {
                RefreshFields();
                InsertWidget(widget);
            }
        };
        explorerTab.Content = explorer;
    }

    private void OpenExplorer(bool pickField)
    {
        EnsureExplorer();
        explorer!.SetPickField(pickField);
        if (pickField && !string.IsNullOrWhiteSpace(field.Text)) explorer.FocusField(field.Text);
        centerTabs.SelectedItem = explorerTab;
    }

    private void RemoveWidget()
    {
        if (Selected is not Widget widget) return;
        int index = layout.Widgets.FindIndex(item => ReferenceEquals(item, widget));
        layout.Widgets.RemoveAt(index);
        removedWidget = (index, widget);
        RebuildList(layout.Widgets.FirstOrDefault());
        SyncHud();
        Save();
        UpdateFlightHudButton();
        notice.Text = Loc.F("Removed “{0}”. Press Ctrl+Z to undo.", widget.Label);
    }

    private void UndoRemoval()
    {
        if (removedWidget is not (int index, Widget widget)) return;
        removedWidget = null;
        layout.Widgets.Insert(Math.Clamp(index, 0, layout.Widgets.Count), widget);
        RebuildList(widget);
        SyncHud();
        Save();
        UpdateFlightHudButton();
        notice.Text = "";
    }

    private void DuplicateSelected()
    {
        if (Selected is not Widget widget) return;
        var copy = widget with { X = widget.X + 28, Y = widget.Y + 28 };
        layout.Widgets.Add(copy);
        RebuildList(copy);
        SyncHud();
        Save();
    }

    private void Apply()
    {
        if (Selected is not Widget current) return;
        if (!TryReadDraft(current, out Widget widget, out var error))
        {
            notice.Text = error;
            return;
        }
        int index = layout.Widgets.FindIndex(item => ReferenceEquals(item, current));
        if (index < 0) return;
        // Mutate in place so the live overlay window keeps its widget reference.
        current.CopyFrom(widget);
        collapsedGroups.Remove(widget.Group);
        RebuildList(widget);
        SyncHud();
        Save();
    }

    private void EditStateRules()
    {
        if (Selected is not Widget widget || string.IsNullOrWhiteSpace(field.Text)) return;
        string source = field.Text.Trim();
        var type = feed.Catalog.FirstOrDefault(item => item.Key == source).Value;
        var draft = widget with
        {
            Field = source, Label = label.Text.Trim(), Header = headerText.Text.Trim(), StateRules = draftRules
        };
        var editor = new StateRuleEditor(draft, () =>
        {
            var value = demo ? Sample(source) : feed.Read(source);
            return (stateCatalog.Suggestions(source, type, value), value);
        });
        editor.Applied += () =>
        {
            if (!draftRules.Select(rule => rule.GetValues()).SequenceEqual(editor.Result.Select(rule => rule.GetValues())))
            {
                draftRules = editor.Result;
                UpdateDraft();
            }
            centerTabs.SelectedItem = editorTab;
        };
        editor.Cancelled += () => centerTabs.SelectedItem = editorTab;
        stateRulesTab.Content = editor;
        centerTabs.SelectedItem = stateRulesTab;
    }

    private bool TryReadDraft(Widget widget, out Widget draft, out string? error)
    {
        draft = widget;
        error = null;
        if (string.IsNullOrWhiteSpace(field.Text) || string.IsNullOrWhiteSpace(label.Text) ||
            display.SelectedItem is not Display style)
        {
            error = Loc.T("Choose a telemetry field and display format, and enter a widget name.");
            return false;
        }

        if (!double.TryParse(min.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out double lower) ||
            !double.TryParse(max.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out double upper) ||
            !double.IsFinite(upper - lower) || lower >= upper)
        {
            error = Loc.T("Under Range and values, enter a minimum below the maximum.");
            return false;
        }

        if (!int.TryParse(decimals.Text, out int precision) || precision is < 0 or > 4)
        {
            error = Loc.T("Under Range and values, enter 0 to 4 decimal places.");
            return false;
        }

        int minimumHeight = style == Display.HeadingBar
            ? 72
            : style is Display.Dial or Display.Compass or Display.Tape or Display.Shield
                ? 64 : 48;
        if (!int.TryParse(opacity.Text, out int alpha) || alpha is < 10 or > 100 ||
            !int.TryParse(width.Text, out int w) || w is < 120 or > 800 ||
            !int.TryParse(height.Text, out int h) || h < minimumHeight || h > 450)
        {
            error = Loc.T("Check the opacity and dimensions under Appearance and size.");
            return false;
        }

        draft = widget with
        {
            Field = field.Text.Trim(),
            Label = label.Text.Trim(),
            Header = headerText.Text.Trim(),
            Group = layout.Widgets.FirstOrDefault(item => Layout.SameGroup(item.Group, group.Text))?.Group
                ?? group.Text.Trim(),
            Display = style,
            AutomaticRange = automatic.IsChecked == true,
            Min = lower,
            Max = upper,
            Unit = unit.Text.Trim(),
            Decimals = precision,
            Color = ColorPickerButton.IsHexColor(color.HexColor) ? color.HexColor : "#64E4DB",
            Opacity = alpha / 100d,
            Width = w,
            Height = h,
            ShowPercent = percent.IsChecked == true,
            StateRules = draftRules,
            Enabled = enabled.IsChecked == true
        };
        return true;
    }

    private void UpdateDraft()
    {
        if (loadingWidget) return;
        var widget = Selected;
        stateRulesButton.Content = draftRules.Length == 0 ? Loc.T("Edit state rules")
            : Loc.F("Edit state rules ({0})", draftRules.Length);
        removeButton.IsEnabled = duplicateButton.IsEnabled = widget is not null;
        applyButton.IsEnabled = discardButton.IsEnabled = false;
        if (widget is null)
        {
            previewWidget = null;
            previewVisual = null;
            preview.Child = new TextBlock
            {
                Text = Loc.T("Add a widget to see it here."),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            return;
        }

        bool valid = TryReadDraft(widget, out var draft, out var error);
        discardButton.IsEnabled = !valid || draft != widget;
        applyButton.IsEnabled = valid && draft != widget;
        if (notice.Text == validationNotice) notice.Text = "";
        validationNotice = error;
        if (error is not null) notice.Text = error;
        if (!valid || draft == previewWidget) return;

        previewWidget = draft;
        previewVisual = new HudVisual(draft) { Width = draft.Width, Height = draft.Height };
        preview.Child = new Viewbox
        {
            Child = previewVisual, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly,
            Margin = new Thickness(18)
        };
        RefreshPreview();
    }

    private void RefreshPreview()
    {
        if (previewWidget is not Widget widget || previewVisual is not HudVisual visual) return;
        var value = demo ? Sample(widget.Field) : feed.Read(widget.Field);
        visual.SetValue(value);
    }

    private void Save()
    {
        try { layout.Save(demo); notice.Text = ""; }
        catch (Exception ex) { notice.Text = Loc.F("Couldn’t save layout. {0}", ex.Message); }
    }

    /// <summary>Reconciles overlay windows with the layout, reusing windows for widgets that still exist.</summary>
    private void SyncHud()
    {
        RestoreOffScreenGroups();
        for (int i = hud.Count - 1; i >= 0; i--)
        {
            var (widget, window) = hud[i];
            bool keep = widget.Enabled && layout.Widgets.Any(item => ReferenceEquals(item, widget));
            if (keep) continue;
            hud.RemoveAt(i);
            window.Close();
        }
        foreach (var widget in layout.Widgets.Where(widget => widget.Enabled))
        {
            var entry = hud.Find(item => ReferenceEquals(item.Widget, widget));
            if (entry.Widget is not null)
            {
                entry.Window.SyncLayout();
                continue;
            }
            var window = new HudWindow(widget);
            window.SetEditing(editing);
            window.SetOverlayVisible(!hidden);
            window.Moving += (dx, dy, moveGroup) => MoveHudWidgets(widget, dx, dy, moveGroup);
            window.DragFinished += Save;
            hud.Add((widget, window));
        }
        RefreshHud();
    }

    private void RestoreOffScreenGroups()
    {
        foreach (var widget in layout.Widgets.Where(widget => widget.Enabled))
        {
            var members = layout.DragMembers(widget, true).ToArray();
            if (members.Any(member => member.Enabled && HudWindow.IsOnScreen(member))) continue;
            double dx = SystemParameters.WorkArea.Left + 28 - widget.X;
            double dy = SystemParameters.WorkArea.Top + 28 - widget.Y;
            MoveHudWidgets(widget, dx, dy, true);
        }
    }

    private void MoveHudWidgets(Widget anchor, double dx, double dy, bool moveGroup)
    {
        foreach (var member in layout.DragMembers(anchor, moveGroup))
        {
            member.X += dx;
            member.Y += dy;
            if (!ReferenceEquals(member, anchor))
                hud.Find(item => ReferenceEquals(item.Widget, member)).Window?.SyncPosition();
        }
    }

    private void RefreshHud()
    {
        connection.Text = demo ? Loc.T("Demo mode · sample telemetry") : feed.Status;
        FlushRememberedStates();
        if (!demo && gameHotkeys.Bindings.Count > 0) _ = gameHotkeys.DiscoverAsync();
        RefreshPreview();
        if (hidden) return;
        foreach (var (widget, window) in hud)
            window.Refresh(demo ? Sample(widget.Field) : feed.Read(widget.Field));
    }

    /// <summary>Smooth deterministic demo value: center ± amplitude sine wave (different periods per field so the HUD feels alive).</summary>
    private static double Wave(double seconds, double center, double amplitude, double period, double phase = 0)
        => center + amplitude * Math.Sin(2 * Math.PI * seconds / period + phase);

    private object? Sample(string path)
    {
        var t = Environment.TickCount64 / 1000.0;
        return path switch
        {
            "Actor.Vitals.Health" => new Gauge((float)Math.Clamp(Wave(t, 80, 22, 23), 25, 100), 100),
            "Actor.Vitals.Health.Current" => (int)Math.Clamp(Wave(t, 80, 22, 23), 25, 100),
            "Actor.Vitals.Health.Max" => 100,
            "Actor.Vitals.Health.Fraction" => Math.Clamp(Wave(t, 80, 22, 23) / 100, 0, 1),
            "Actor.Vitals.Oxygen" => new Gauge((float)Math.Clamp(Wave(t, 92, 7, 31), 70, 100), 100),
            "Actor.Vitals.HeartRate" => (int)Math.Clamp(Wave(t, 74, 9, 7) + Wave(t, 74, 3, 1.3, 1.1), 55, 105),
            Feed.Ammo => (int)Math.Clamp(Wave(t, 14, 5, 19), 0, 40),
            Feed.Decoys => (int)Math.Clamp(Wave(t, 10, 4, 29), 0, 30),
            Feed.Noise => (int)Math.Clamp(Wave(t, 4, 3, 11), 0, 20),
            "Weapons.Countermeasures[0].Amount" => (int)Math.Clamp(Wave(t, 10, 4, 19), 0, 40),
            "Weapons.Countermeasures[1].Amount" => (int)Math.Clamp(Wave(t, 4, 3, 29), 0, 20),
            "Vehicle.Flight.Instruments.Altitude" => (int)Wave(t, 1380, 240, 47),
            "Vehicle.Flight.Instruments.Speed" => (int)Math.Clamp(Wave(t, 320, 75, 29), 0, 1200),
            "Vehicle.Flight.Instruments.RadarAltitude" => (int)Math.Clamp(Wave(t, 280, 190, 47, .6), 0, 5000),
            "Vehicle.Flight.Instruments.VerticalSpeed" => (int)Wave(t, 0, 18, 17),
            "Vehicle.Flight.Instruments.Heading" => (int)(Wave(t, 180, 180, 71) % 360 + 360) % 360,
            "Vehicle.Flight.Instruments.HydrogenFuel" => Math.Clamp(Wave(t, .74, .16, 53), 0, 1),
            "Vehicle.Flight.Instruments.Boost.Output" => Math.Clamp(Wave(t, .68, .3, 9), 0, 1),
            "Vehicle.Flight.Instruments.Boost.Reserves" => Math.Clamp(Wave(t, .78, .12, 61), 0, 1),
            "Vehicle.Flight.Instruments.ReportedQuantumFuel" => Math.Clamp(Wave(t, .88, .1, 43), 0, 1),
            "Vehicle.ReportedHealth" => Math.Clamp(Wave(t, .88, .08, 37), 0, 1),
            "Vehicle.Shields" => new ShieldStatus((float)Math.Clamp(Wave(t, .72, .2, 41), 0, 1),
                new ValueList<float>([(float)Math.Clamp(Wave(t, .83, .15, 41), 0, 1), (float)Math.Clamp(Wave(t, .61, .2, 41, .8), 0, 1), (float)Math.Clamp(Wave(t, .95, .05, 41, 1.6), 0, 1), (float)Math.Clamp(Wave(t, .42, .25, 41, 2.4), 0, 1)])),
            "Actor.State.OperatorMode" => OperatorMode.Flight,
            "Actor.Pressure" => Math.Clamp(Wave(t, .31, .08, 27), 0, 1),
            "Vehicle.Flight.Instruments.AtmosphericDensity" => Math.Clamp(Wave(t, .44, .12, 47), 0, 1),
            "Vehicle.Flight.Instruments.GMeter" => new Gauge((float)Math.Clamp(Wave(t, 2.4, 1.7, 6), .2, 9), 9),
            "Vehicle.Annunciators.Shields" => AnnunciatorState.Nominal,
            "Vehicle.QuantumTravel.State" => QuantumTravelState.Idle,
            "Actor.State.Location" => new ActorLocationTelemetry(
                new ValueList<TelemetryLocation>([
                    new("stanton", "Stanton"),
                    new("crusader", "Crusader"),
                    new("orison", "Orison")
                ]),
                new TelemetryLocation("stanton", "Stanton"),
                false),
            "Actor.State.TrackedContract" => new TrackedContractTelemetry(1,
                new ContractTelemetry("demo-contract", "Delivery to Area18", "Admin", "Deliver the cargo",
                    1, 3, null)),
            "Vehicle.LightsOn" => (long)(t / 40) % 2 == 0,
            "Vehicle.Name" => "Demo ship",
            "Vehicle.MasterMode.Mode" => (long)(t / 29) % 2 == 0 ? MasterMode.Scm : MasterMode.Navigation,
            "Vehicle.Flight.Settings.Coupled.Active" => (long)(t / 67) % 2 == 0,
            "Vehicle.Flight.Settings.Esp.Active" => (long)(t / 43) % 2 == 0,
            "Vehicle.Flight.Settings.GSafe.Active" => (long)(t / 89) % 2 == 0,
            "Vehicle.Flight.Settings.GSafeDisabledByBoost" => (long)(t / 13) % 2 == 0,
            "Vehicle.Flight.Settings.AdvancedHudScm" => (long)(t / 31) % 2 == 0,
            "Vehicle.Flight.Settings.AdvancedHudNav" => (long)(t / 37) % 2 == 0,
            "Vehicle.Flight.Settings.AdvancedHudLabels" => (long)(t / 59) % 2 == 0,
            "Vehicle.Flight.Instruments.Boost.Engaged" => (long)(t / 17) % 2 == 0,
            "Vehicle.Flight.LandingGear" => (long)(t / 53) % 2 == 0 ? DeploymentState.Deployed : DeploymentState.Retracted,
            "Vehicle.Flight.IsLanded" => (long)(t / 97) % 2 == 0,
            "Vehicle.Shields.Level" => (float)Math.Clamp(Wave(t, .72, .2, 41), 0, 1),
            "Vehicle.QuantumTravel.Destination.DisplayName" => new[] { "Area18", "Orison", "NEW BACLE", "Everus Harbor" }[(long)(t / 23) % 4],
            "Vehicle.QuantumTravel.EtaSeconds" => (float)(900 - t % 900),
            "Vehicle.QuantumTravel.RemainingDistanceMeters" => 1_250_000 * ((900 - t % 900) / 900.0),
            _ => null
        };
    }

    private void ToggleEditing()
    {
        editing = !editing;
        if (editing && hidden) ToggleVisibility();
        foreach (var (_, window) in hud) window.SetEditing(editing);
        UpdateMode();
    }

    private void ToggleVisibility()
    {
        hidden = !hidden;
        foreach (var (_, window) in hud)
            window.SetOverlayVisible(!hidden);
        UpdateMode();
    }

    private void UpdateMode()
    {
        editButton.Content = Loc.T(editing ? "Lock overlay" : "Unlock to drag");
        hideButton.Content = Loc.T(hidden ? "Show overlay" : "Hide overlay");
        mode.Text = Loc.T(hidden ? "Overlay hidden" : editing ? "Drag mode" : "Click-through mode") +
            (hotkeysAvailable
                ? Loc.T("\nCtrl+Alt+F9  Toggle drag     Ctrl+Alt+F10  Toggle visibility")
                : Loc.T("\nOverlay controls are also in the system tray."));
        if (editing && !hidden) mode.Text += Loc.T("\nDrag any widget to move it. Shift+drag moves its whole group." +
            "\nCtrl+D duplicates the selected widget. Ctrl+Z restores the last removed one." +
            "\nWidgets snap to a 10 px grid and to nearby widgets. Hold Ctrl while dragging to disable snapping.");
    }

    private void RegisterHotkeys()
    {
        handle = new WindowInteropHelper(this).Handle;
        HwndSource.FromHwnd(handle)?.AddHook(HandleMessage);
        const uint modifiers = 0x4003; // Control + Alt + no repeat
        bool edit = Native.RegisterHotKey(handle, 1, modifiers, 0x78);
        bool hide = Native.RegisterHotKey(handle, 2, modifiers, 0x79);
        gameHotkeys.Attach(handle);
        voice.Attach(handle);
        hotkeysAvailable = edit && hide;
        UpdateMode();
        if (!hotkeysAvailable)
            notice.Text = Loc.T("One or more hotkeys are in use. Use the settings buttons or the tray menu.");
    }

    private IntPtr HandleMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == RawKeyboard.InputMessage)
        {
            voice.HandleKeyboardInput(lParam, voicePanel?.IsChoosingHotkey == true);
            return IntPtr.Zero;
        }
        if (msg != 0x0312) return IntPtr.Zero;
        if (wParam.ToInt32() == 1) ToggleEditing();
        else if (wParam.ToInt32() == 2) ToggleVisibility();
        else
        {
            handled = gameHotkeys.Handle(wParam.ToInt32());
            return IntPtr.Zero;
        }
        handled = true;
        return IntPtr.Zero;
    }

    internal void OpenSettings()
    {
        RefreshFields();
        Show();
        WindowState = WindowState.Normal;
        Activate();
        centerTabs.SelectedItem = settingsTab;
    }

    /// <summary>Applies the "always on top" setting to every live overlay window.</summary>
    internal void SetOverlayAlwaysOnTop(bool value)
    {
        AppSettings.Current.OverlayAlwaysOnTop = value;
        AppSettings.Current.Save();
        foreach (var (_, window) in hud) window.Topmost = value;
    }

    internal void OpenHotkeys() => centerTabs.SelectedItem = hotkeysTab;

    internal void OpenVoice() => centerTabs.SelectedItem = voiceTab;

    private async Task<string> RunVoiceActionAsync(string action)
    {
        switch (action)
        {
            case "hud:show":
                if (hidden) ToggleVisibility();
                return Loc.T("Overlay shown.");
            case "hud:hide":
                if (!hidden) ToggleVisibility();
                return Loc.T("Overlay hidden.");
            case "hud:toggle":
                ToggleVisibility();
                return Loc.T(hidden ? "Overlay hidden." : "Overlay shown.");
        }

        int separator = action.IndexOf(':');
        if (separator <= 0 || separator == action.Length - 1) return Loc.T("Unknown voice action.");
        return action[..separator] switch
        {
            "toggle" => await gameHotkeys.RunVoiceActionAsync(GameKeyMode.Toggle, action[(separator + 1)..]),
            "trigger" => await gameHotkeys.RunVoiceActionAsync(GameKeyMode.Trigger, action[(separator + 1)..]),
            _ => Loc.T("Unknown voice action.")
        };
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (quitting) return;
        e.Cancel = true;
        Hide();
    }

    private void Exit()
    {
        quitting = true;
        stop.Cancel();
        FlushRememberedStates(true);
        timer.Stop();
        Native.UnregisterHotKey(handle, 1);
        Native.UnregisterHotKey(handle, 2);
        gameHotkeys.Detach();
        voice.Detach();
        tray.Visible = false;
        tray.ContextMenuStrip?.Dispose();
        tray.Dispose();
        trayIcon.Dispose();
        Application.Current.Shutdown();
    }

    private void FlushRememberedStates(bool force = false)
    {
        if (demo) return;
        try { stateCatalog.Flush(force); }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            notice.Text = Loc.F("Couldn’t save remembered telemetry states. {0}", ex.Message);
        }
    }
}
