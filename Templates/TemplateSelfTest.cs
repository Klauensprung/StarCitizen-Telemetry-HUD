using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;

namespace StarCitizenOverlay;

/// <summary>
/// Headless check that the JSON Flight HUD template generates a sane layout at any resolution:
/// every widget stays inside the work area, nothing collapses, and the status strips never
/// collide with each other. Run with <c>StarCitizenOverlay.exe --selftest-templates</c>.
/// </summary>
static class TemplateSelfTest
{
    private static readonly (int Width, int Height)[] Resolutions =
    [
        (1280, 720), (1366, 768), (1600, 900), (1920, 1080),
        (2560, 1440), (3440, 1440), (3840, 2160)
    ];

    public static int Run()
    {
        int failures = 0;
        foreach (var (width, height) in Resolutions)
        {
            var area = new Rect(0, 0, width, height);
            try
            {
                Widget[] widgets = FlightHudTemplate.Build(area, "Flight HUD");
                failures += Check(area, widgets);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"FAIL {width}x{height}: {ex.Message}");
                failures++;
            }
        }

        // Placement expressions must also behave on a non-zero work area (multi-monitor setups).
        var offsetArea = new Rect(1920, 0, 2560, 1440);
        try
        {
            Widget[] widgets = FlightHudTemplate.Build(offsetArea, "Flight HUD");
            failures += Check(offsetArea, widgets);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"FAIL offset area: {ex.Message}");
            failures++;
        }

        Console.WriteLine(failures == 0 ? "TEMPLATE SELF-TEST PASSED" : $"TEMPLATE SELF-TEST FAILED ({failures})");
        return failures == 0 ? 0 : 1;
    }

    private static int Check(Rect area, Widget[] widgets)
    {
        int failures = 0;
        string label = $"{(int)area.Width}x{(int)area.Height}";

        if (widgets.Length < 20)
        {
            Console.WriteLine($"FAIL {label}: only {widgets.Length} widgets generated");
            failures++;
        }

        foreach (var widget in widgets)
        {
            if (double.IsNaN(widget.X) || double.IsNaN(widget.Y) ||
                widget.Width <= 0 || widget.Height <= 0)
            {
                Console.WriteLine($"FAIL {label}: '{widget.Label}' has invalid geometry " +
                    $"({widget.X}, {widget.Y}, {widget.Width}, {widget.Height})");
                failures++;
                continue;
            }
            if (widget.X < area.Left - 0.5 || widget.Y < area.Top - 0.5 ||
                widget.X + widget.Width > area.Right + 0.5 ||
                widget.Y + widget.Height > area.Bottom + 0.5)
            {
                Console.WriteLine($"FAIL {label}: '{widget.Label}' escapes the work area " +
                    $"at ({widget.X}, {widget.Y}, {widget.Width}, {widget.Height})");
                failures++;
            }
        }

        // The left and right status strips must not overlap horizontally.
        var left = widgets.Where(widget => string.Equals(widget.Group, "Flight HUD", StringComparison.Ordinal) &&
            widget.Y > area.Bottom - 130 && widget.X < area.Left + area.Width / 2).ToList();
        var right = widgets.Where(widget => string.Equals(widget.Group, "Flight HUD", StringComparison.Ordinal) &&
            widget.Y > area.Bottom - 130 && widget.X >= area.Left + area.Width / 2).ToList();
        if (left.Count > 0 && right.Count > 0)
        {
            double leftEdge = left.Max(widget => widget.X + widget.Width);
            double rightEdge = right.Min(widget => widget.X);
            if (leftEdge > rightEdge)
            {
                Console.WriteLine($"FAIL {label}: status strips overlap ({leftEdge} > {rightEdge})");
                failures++;
            }
        }

        if (failures == 0)
            Console.WriteLine($"OK {label}: {widgets.Length} widgets inside the work area");
        return failures;
    }
}