using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ROBdk97.ScLocalTelemetry.Client;
using ROBdk97.ScLocalTelemetry.Models;
using ROBdk97.ScLocalTelemetry.Setup;
using ROBdk97.ScLocalTelemetry.Streaming;

namespace StarCitizenOverlay;

enum Display { Text, Bar, Ring, Range, Dial, Compass, Tape, Shield, HeadingBar }

sealed record Widget
{
    public string Field { get; set; } = "Actor.Vitals.Health";
    public string Label { get; set; } = "Health";
    public string Header { get; set; } = "";
    public string Group { get; set; } = "";
    public string TemplateKey { get; set; } = "";
    public bool HideTitle { get; set; }
    public Display Display { get; set; } = Display.Bar;
    public bool AutomaticRange { get; set; } = true;
    public double Min { get; set; }
    public double Max { get; set; } = 100;
    public string Unit { get; set; } = "";
    public bool ShowPercent { get; set; }
    public int Decimals { get; set; }
    public string Color { get; set; } = "#64E4DB";
    public double Opacity { get; set; } = 1;
    public int Width { get; set; } = 240;
    public int Height { get; set; } = 68;
    public double X { get; set; } = 80;
    public double Y { get; set; } = 130;
    public bool Enabled { get; set; } = true;
    public StateRule[] StateRules { get; set; } = [];

    /// <summary>Overwrites this widget's settings in place so live HUD windows keep their reference.</summary>
    public void CopyFrom(Widget other)
    {
        Field = other.Field;
        Label = other.Label;
        Header = other.Header;
        Group = other.Group;
        TemplateKey = other.TemplateKey;
        HideTitle = other.HideTitle;
        Display = other.Display;
        AutomaticRange = other.AutomaticRange;
        Min = other.Min;
        Max = other.Max;
        Unit = other.Unit;
        ShowPercent = other.ShowPercent;
        Decimals = other.Decimals;
        Color = other.Color;
        Opacity = other.Opacity;
        Width = other.Width;
        Height = other.Height;
        X = other.X;
        Y = other.Y;
        Enabled = other.Enabled;
        StateRules = other.StateRules;
    }
}

sealed class Layout
{
    public List<Widget> Widgets { get; set; } =
    [
        new(),
        new() { Field = Feed.Ammo, Label = "Countermeasure ammo", Display = Display.Text, Y = 210 }
    ];

    public static bool SameGroup(string? first, string? second) =>
        string.Equals(first?.Trim() ?? "", second?.Trim() ?? "", StringComparison.OrdinalIgnoreCase);

    public IEnumerable<Widget> DragMembers(Widget anchor, bool moveGroup) =>
        moveGroup && !string.IsNullOrWhiteSpace(anchor.Group)
            ? Widgets.Where(widget => SameGroup(widget.Group, anchor.Group))
            : [anchor];

    private static string FilePath(bool demo) => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "StarCitizenOverlay", demo ? "demo-layout.json" : "layout.json");
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public static Layout Load(bool demo)
    {
        string path = FilePath(demo);
        if (!File.Exists(path)) return new();
        return JsonSerializer.Deserialize<Layout>(File.ReadAllText(path), JsonOptions) ?? new();
    }

    public void Save(bool demo)
    {
        string path = FilePath(demo);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temporary = path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(this, JsonOptions));
        File.Move(temporary, path, true);
    }
}
