using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;

namespace StarCitizenOverlay;

/// <summary>A reusable set of widgets that can be inserted into a layout and shared as a JSON file.</summary>
sealed class Template
{
    public string Key { get; set; } = "";
    public string Name { get; set; } = "";
    public List<Widget> Widgets { get; set; } = [];

    /// <summary>Source file for user templates; empty for built-in templates.</summary>
    [JsonIgnore]
    public string FilePath { get; set; } = "";
}

/// <summary>
/// Small arithmetic evaluator for template placements: numbers, + - * /, parentheses,
/// unary minus, min/max/round functions and variables supplied at evaluation time.
/// </summary>
sealed class PlacementExpression
{
    private readonly Func<Dictionary<string, double>, double> _evaluate;

    private PlacementExpression(Func<Dictionary<string, double>, double> evaluate) => _evaluate = evaluate;

    public double Evaluate(Dictionary<string, double> variables) => _evaluate(variables);

    public static PlacementExpression Parse(string text)
    {
        List<string> tokens = Tokenize(text);
        int position = 0;
        Func<Dictionary<string, double>, double> expression = ParseExpression();
        if (position != tokens.Count) throw new FormatException($"Cannot parse placement '{text}'.");
        return new PlacementExpression(expression);

        void Expect(string token)
        {
            if (position >= tokens.Count || tokens[position] != token)
                throw new FormatException($"Cannot parse placement '{text}'.");
            position++;
        }

        Func<Dictionary<string, double>, double> ParseExpression()
        {
            Func<Dictionary<string, double>, double> left = ParseTerm();
            while (position < tokens.Count && tokens[position] is "+" or "-")
            {
                string op = tokens[position++];
                Func<Dictionary<string, double>, double> right = ParseTerm();
                Func<Dictionary<string, double>, double> previous = left;
                left = variables => op == "+" ? previous(variables) + right(variables)
                                              : previous(variables) - right(variables);
            }
            return left;
        }

        Func<Dictionary<string, double>, double> ParseTerm()
        {
            Func<Dictionary<string, double>, double> left = ParseFactor();
            while (position < tokens.Count && tokens[position] is "*" or "/")
            {
                string op = tokens[position++];
                Func<Dictionary<string, double>, double> right = ParseFactor();
                Func<Dictionary<string, double>, double> previous = left;
                left = variables => op == "*" ? previous(variables) * right(variables)
                                              : previous(variables) / right(variables);
            }
            return left;
        }

        Func<Dictionary<string, double>, double> ParseFactor()
        {
            if (position >= tokens.Count) throw new FormatException($"Cannot parse placement '{text}'.");
            string token = tokens[position++];
            if (token == "-")
            {
                Func<Dictionary<string, double>, double> inner = ParseFactor();
                return variables => -inner(variables);
            }
            if (token == "(")
            {
                Func<Dictionary<string, double>, double> inner = ParseExpression();
                Expect(")");
                return inner;
            }
            if (double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out double number))
                return _ => number;
            if (position < tokens.Count && tokens[position] == "(")
            {
                position++;
                var arguments = new List<Func<Dictionary<string, double>, double>> { ParseExpression() };
                while (position < tokens.Count && tokens[position] == ",")
                {
                    position++;
                    arguments.Add(ParseExpression());
                }
                Expect(")");
                return token.ToLowerInvariant() switch
                {
                    "min" => variables => arguments.Select(argument => argument(variables)).Min(),
                    "max" => variables => arguments.Select(argument => argument(variables)).Max(),
                    "round" => variables => Math.Round(arguments[0](variables), MidpointRounding.AwayFromZero),
                    _ => throw new FormatException($"Unknown function '{token}' in placement '{text}'.")
                };
            }
            return variables => variables.TryGetValue(token, out double value) ? value
                : throw new FormatException($"Unknown variable '{token}' in placement '{text}'.");
        }
    }

    private static List<string> Tokenize(string text)
    {
        var tokens = new List<string>();
        int index = 0;
        while (index < text.Length)
        {
            char character = text[index];
            if (char.IsWhiteSpace(character)) { index++; continue; }
            if (character is '+' or '-' or '*' or '/' or '(' or ')' or ',')
            {
                tokens.Add(character.ToString());
                index++;
                continue;
            }
            int start = index;
            while (index < text.Length && !char.IsWhiteSpace(text[index]) &&
                   "+-*/(),".IndexOf(text[index]) < 0)
                index++;
            tokens.Add(text[start..index]);
        }
        return tokens;
    }
}

/// <summary>Reads a JSON string or number into a string, so placements can be written as 240 or "cx-120".</summary>
sealed class StringOrNumberConverter : JsonConverter<string>
{
    public override string Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.TokenType switch
        {
            JsonTokenType.String => reader.GetString()!,
            JsonTokenType.Number => reader.GetDecimal().ToString(CultureInfo.InvariantCulture),
            _ => throw new JsonException($"Expected a string or number but found {reader.TokenType}.")
        };

    public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value);
}

/// <summary>JSON definition of the built-in Flight HUD template; widgets are generated from it at insert time.</summary>
sealed class FlightHudSpec
{
    public string Group { get; set; } = "Flight HUD";
    public int StatusGap { get; set; } = 6;
    public List<FlightHudInstrument> Instruments { get; set; } = [];
    public List<FlightHudStatusGroup> StatusGroups { get; set; } = [];
}

/// <summary>One generated instrument. x/y/w/h are placement expressions (see PlacementExpression);
/// plain numbers are accepted as well as expression strings.</summary>
sealed class FlightHudInstrument
{
    public string Field { get; set; } = "";
    public string Label { get; set; } = "";
    public string? Group { get; set; }
    public Display Display { get; set; } = Display.Text;
    public bool HideTitle { get; set; }
    public double Min { get; set; }
    public double Max { get; set; } = 100;
    public string Unit { get; set; } = "";
    public bool ShowPercent { get; set; }
    public int Decimals { get; set; }
    public string Color { get; set; } = "#64E4DB";
    public double Opacity { get; set; } = 1;
    [JsonConverter(typeof(StringOrNumberConverter))]
    public string X { get; set; } = "80";
    [JsonConverter(typeof(StringOrNumberConverter))]
    public string Y { get; set; } = "130";
    [JsonConverter(typeof(StringOrNumberConverter))]
    public string W { get; set; } = "240";
    [JsonConverter(typeof(StringOrNumberConverter))]
    public string H { get; set; } = "68";
}

sealed class FlightHudStatusGroup
{
    /// <summary>"left" or "right"; the grid is anchored to the bottom of the work area.</summary>
    public string Edge { get; set; } = "left";
    public int Columns { get; set; } = 5;
    public int CellHeight { get; set; } = 48;
    public int Gap { get; set; } = 6;
    public int MaxCellWidth { get; set; } = 160;
    public List<FlightHudStatusItem> Items { get; set; } = [];
}

sealed class FlightHudStatusItem
{
    public string Field { get; set; } = "";
    public string Label { get; set; } = "";
    public string Unit { get; set; } = "";
}

/// <summary>Builds and recognizes the built-in Flight HUD template defined in flight-hud.json.</summary>
static class FlightHudTemplate
{
    public const string Key = "flight-hud";

    /// <summary>Fields present in older hand-made Flight HUD groups but not in the current spec;
    /// kept so regeneration still finds and replaces them.</summary>
    private static readonly string[] LegacyOnlyFields =
    [
        "Vehicle.Shields.Level",
        "Vehicle.Flight.Settings.AdvancedHudScm",
        "Vehicle.Flight.Settings.AdvancedHudNav",
        "Vehicle.Flight.Settings.AdvancedHudLabels",
        "Vehicle.Annunciators.Shields"
    ];

    private static HashSet<string>? fields;

    /// <summary>Loads the spec from %AppData%\StarCitizenOverlay\templates\flight-hud.json when present,
    /// otherwise from the copy embedded in the application.</summary>
    public static FlightHudSpec LoadSpec()
    {
        string json;
        string overridePath = Path.Combine(TemplateLibrary.TemplatesDirectory, "flight-hud.json");
        if (File.Exists(overridePath))
            json = File.ReadAllText(overridePath);
        else
        {
            using Stream? stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("flight-hud.json") ??
                throw new InvalidOperationException("The embedded flight-hud.json template is missing.");
            using var reader = new StreamReader(stream);
            json = reader.ReadToEnd();
        }
        return JsonSerializer.Deserialize<FlightHudSpec>(json, TemplateLibrary.JsonOptions) ??
            throw new InvalidDataException("flight-hud.json is empty or invalid.");
    }

    internal static HashSet<string> Fields
    {
        get
        {
            if (fields is not null) return fields;
            try
            {
                var spec = LoadSpec();
                return fields = [.. spec.Instruments.Select(instrument => instrument.Field)
                    .Concat(spec.StatusGroups.SelectMany(group => group.Items.Select(item => item.Field)))
                    .Concat(LegacyOnlyFields)];
            }
            catch
            {
                // A broken spec must not block the UI; regeneration reports the error when clicked.
                return fields = [.. LegacyOnlyFields];
            }
        }
    }

    /// <summary>Finds the widgets a layout got from this template, including pre-TemplateKey legacy groups.</summary>
    internal static Widget[] FindWidgets(IEnumerable<Widget> widgets)
    {
        var all = widgets.ToArray();
        var recognized = Fields;
        var marked = all.Where(widget => widget.TemplateKey == Key).ToList();
        var legacyGroups = all
            .Where(widget => string.IsNullOrEmpty(widget.TemplateKey) &&
                IsLegacyGroup(widget.Group) && recognized.Contains(widget.Field))
            .GroupBy(widget => widget.Group, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Select(widget => widget.Field).Distinct(StringComparer.Ordinal).Count() >= 4)
            .Select(group => group.Key)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        marked.AddRange(all.Where(widget => string.IsNullOrEmpty(widget.TemplateKey) &&
            legacyGroups.Contains(widget.Group) && recognized.Contains(widget.Field)));
        return marked.Distinct().ToArray();
    }

    internal static string NextGroupName(IEnumerable<Widget> widgets)
    {
        var spec = LoadSpec();
        string group = spec.Group;
        for (int copy = 2; widgets.Any(widget => Layout.SameGroup(widget.Group, group)); copy++)
            group = $"{spec.Group} {copy}";
        return group;
    }

    /// <summary>Generates the template widgets for the given work area. Throws on an invalid spec.</summary>
    internal static Widget[] Build(Rect area, string group)
    {
        var spec = LoadSpec();
        var variables = new Dictionary<string, double>
        {
            ["l"] = area.Left,
            ["t"] = area.Top,
            ["r"] = area.Right,
            ["b"] = area.Bottom,
            ["sw"] = area.Width,
            ["sh"] = area.Height,
            ["cx"] = area.Left + area.Width / 2,
            ["cy"] = area.Top + area.Height / 2
        };

        var widgets = new List<Widget>();
        foreach (var instrument in spec.Instruments)
        {
            int width = (int)Math.Round(PlacementExpression.Parse(instrument.W).Evaluate(variables));
            int height = (int)Math.Round(PlacementExpression.Parse(instrument.H).Evaluate(variables));
            variables["w"] = width;
            variables["h"] = height;
            double x = PlacementExpression.Parse(instrument.X).Evaluate(variables);
            double y = PlacementExpression.Parse(instrument.Y).Evaluate(variables);
            variables.Remove("w");
            variables.Remove("h");
            widgets.Add(new Widget
            {
                Field = instrument.Field,
                Label = instrument.Label,
                Group = string.IsNullOrWhiteSpace(instrument.Group) ? group : instrument.Group,
                TemplateKey = Key,
                HideTitle = instrument.HideTitle,
                Display = instrument.Display,
                Min = instrument.Min,
                Max = instrument.Max,
                Unit = instrument.Unit,
                ShowPercent = instrument.ShowPercent,
                Decimals = instrument.Decimals,
                Color = instrument.Color,
                Opacity = instrument.Opacity,
                Width = width,
                Height = height,
                // Keep instruments clear of the status strip at the bottom.
                X = Math.Clamp(x, area.Left + 8, Math.Max(area.Left + 8, area.Right - width - 8)),
                Y = Math.Clamp(y, area.Top + 8, Math.Max(area.Top + 8, area.Bottom - height - 66))
            });
        }

        int totalColumns = spec.StatusGroups.Sum(groupSpec => Math.Max(1, groupSpec.Columns));
        double sectionGap = Math.Min(120, area.Width * .08);
        double gap = Math.Max(0, spec.StatusGap);
        // Cells shrink to fit narrow screens but never collapse below a readable width.
        double cellWidth = spec.StatusGroups.Count == 0 ? 0 : Math.Max(60, Math.Min(
            spec.StatusGroups.Max(groupSpec => groupSpec.MaxCellWidth),
            (area.Width - 48 - sectionGap - gap * (totalColumns - 2)) / totalColumns));
        // Both strips share one baseline so unequal row counts still line up.
        int statusRows = spec.StatusGroups.Count == 0 ? 0 : spec.StatusGroups.Max(groupSpec =>
            groupSpec.Items.Count == 0 ? 0 :
                (groupSpec.Items.Count + Math.Max(1, groupSpec.Columns) - 1) / Math.Max(1, groupSpec.Columns));

        foreach (var statusGroup in spec.StatusGroups)
        {
            int columns = Math.Max(1, statusGroup.Columns);
            if (statusGroup.Items.Count == 0) continue;
            double cellHeight = statusGroup.CellHeight;
            double groupGap = Math.Max(0, statusGroup.Gap);
            bool alignRight = string.Equals(statusGroup.Edge, "right", StringComparison.OrdinalIgnoreCase);
            double groupWidth = columns * cellWidth + (columns - 1) * groupGap;
            double groupLeft = alignRight ? area.Right - 24 - groupWidth : area.Left + 24;
            double statusY = area.Bottom - cellHeight * statusRows - groupGap * (statusRows - 1) - 8;
            for (int i = 0; i < statusGroup.Items.Count; i++)
            {
                var item = statusGroup.Items[i];
                int row = i / columns, column = i % columns;
                int cellsInRow = Math.Min(columns, statusGroup.Items.Count - row * columns);
                double rowWidth = cellsInRow * cellWidth + (cellsInRow - 1) * groupGap;
                double rowLeft = alignRight ? groupLeft + groupWidth - rowWidth : groupLeft;
                double x = rowLeft + column * (cellWidth + groupGap);
                double y = statusY + row * (cellHeight + groupGap);
                widgets.Add(new Widget
                {
                    Field = item.Field,
                    Label = item.Label,
                    Group = group,
                    TemplateKey = Key,
                    Display = Display.Text,
                    Unit = item.Unit,
                    Width = (int)cellWidth,
                    Height = (int)cellHeight,
                    X = Math.Clamp(x, area.Left + 8, Math.Max(area.Left + 8, area.Right - (int)cellWidth - 8)),
                    Y = Math.Clamp(y, area.Top + 8, Math.Max(area.Top + 8, area.Bottom - cellHeight - 8))
                });
            }
        }
        return widgets.ToArray();
    }

    private static bool IsLegacyGroup(string group)
    {
        if (string.Equals(group, "Flight HUD", StringComparison.OrdinalIgnoreCase)) return true;
        const string prefix = "Flight HUD ";
        return group.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
            int.TryParse(group.AsSpan(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out int number) &&
            number >= 2;
    }
}

/// <summary>Persists user templates as JSON files and reads layout/template exports.</summary>
static class TemplateLibrary
{
    internal static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    // Roaming so user-authored templates follow the Windows profile across machines,
    // unlike the machine-local layout file in LocalApplicationData.
    public static string TemplatesDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "StarCitizenOverlay", "templates");

    /// <summary>Loads all user template files; broken files are skipped.</summary>
    public static Template[] LoadUserTemplates()
    {
        var templates = new List<Template>();
        try
        {
            if (!Directory.Exists(TemplatesDirectory)) return [.. templates];
            foreach (var file in Directory.EnumerateFiles(TemplatesDirectory, "*.json")
                         .OrderBy(file => file, StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    var template = Parse(File.ReadAllText(file));
                    if (template is null) continue;
                    template.Name = string.IsNullOrWhiteSpace(template.Name)
                        ? Path.GetFileNameWithoutExtension(file) : template.Name;
                    template.FilePath = file;
                    templates.Add(template);
                }
                catch
                {
                    // Ignore unreadable template files so one bad export cannot block the others.
                }
            }
        }
        catch
        {
            // Directory access can fail (locked folder); fall back to no user templates.
        }
        return templates.ToArray();
    }

    public static Template? Parse(string json)
    {
        var template = JsonSerializer.Deserialize<Template>(json, JsonOptions);
        if (template is null || template.Widgets.Count == 0 ||
            template.Widgets.Any(widget => string.IsNullOrWhiteSpace(widget.Field) ||
                                           string.IsNullOrWhiteSpace(widget.Label)))
            return null;
        if (string.IsNullOrWhiteSpace(template.Name)) template.Name = string.IsNullOrWhiteSpace(template.Key)
            ? "Template" : template.Key;
        return template;
    }

    /// <summary>Copies a template JSON file into the templates folder and returns its new path.</summary>
    public static string Import(string sourcePath)
    {
        var template = Parse(File.ReadAllText(sourcePath)) ??
            throw new InvalidDataException("The file is not a valid template or layout export.");
        Directory.CreateDirectory(TemplatesDirectory);
        string baseName = SanitizeFileName(string.IsNullOrWhiteSpace(template.Name) ? "Template" : template.Name);
        string path = Path.Combine(TemplatesDirectory, baseName + ".json");
        for (int copy = 2; File.Exists(path); copy++)
            path = Path.Combine(TemplatesDirectory, $"{baseName} {copy}.json");
        template.Name = Path.GetFileNameWithoutExtension(path);
        Save(template, path);
        return path;
    }

    public static void Save(Template template, string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(template, JsonOptions));
    }

    public static void Delete(Template template)
    {
        if (!string.IsNullOrEmpty(template.FilePath) && File.Exists(template.FilePath))
            File.Delete(template.FilePath);
    }

    /// <summary>Reads widgets from either a plain widget list export or a template file.</summary>
    public static List<Widget>? ReadWidgets(string path)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        List<Widget>? widgets = document.RootElement.ValueKind == JsonValueKind.Array
            ? document.RootElement.Deserialize<List<Widget>>(JsonOptions)
            : document.RootElement.ValueKind == JsonValueKind.Object &&
              document.RootElement.TryGetProperty("widgets", out var property)
                ? property.Deserialize<List<Widget>>(JsonOptions)
                : null;
        if (widgets is null || widgets.Count == 0 ||
            widgets.Any(widget => string.IsNullOrWhiteSpace(widget.Field) || string.IsNullOrWhiteSpace(widget.Label)))
            return null;
        return widgets;
    }

    public static string SanitizeFileName(string name)
    {
        var chars = name.Select(character => Path.GetInvalidFileNameChars().Contains(character) ? '_' : character).ToArray();
        string sanitized = new string(chars).Trim().TrimEnd('.');
        return sanitized.Length == 0 ? "Template" : sanitized;
    }
}