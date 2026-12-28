using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using ROBdk97.ScLocalTelemetry.Models;

namespace StarCitizenOverlay;

sealed class HudWindow : Window
{
    private readonly HudVisual visual;
    private readonly Widget widget;
    private bool editing;
    private bool dragging;
    private bool moveGroup;
    private bool snapEnabled;
    private bool overlayVisible = true;
    private bool hasValue;
    private Point lastPosition;
    private Point dragWindowStart;
    private Point dragMouseStart;
    /// <summary>All live overlay windows, used as snap targets while dragging.</summary>
    private static readonly List<HudWindow> OpenWindows = [];
    private const double GridStep = 10, SnapDistance = 8, GridSnapDistance = 2;
    public event Action<double, double, bool>? Moving;
    public event Action? DragFinished;

    public HudWindow(Widget widget)
    {
        this.widget = widget;
        OpenWindows.Add(this);
        Closed += (_, _) => OpenWindows.Remove(this);
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = AppSettings.Current.OverlayAlwaysOnTop;
        Width = widget.Width;
        Height = widget.Height;
        Left = widget.X;
        Top = widget.Y;
        Content = visual = new HudVisual(widget);
        SourceInitialized += (_, _) => ApplyWindowStyle();
        LocationChanged += (_, _) => ReportMovement();
        MouseLeftButtonDown += (_, e) =>
        {
            if (!editing || e.ButtonState != MouseButtonState.Pressed) return;
            BeginWidgetDrag();
        };
    }

    private void BeginWidgetDrag()
    {
        lastPosition = new Point(Left, Top);
        // These windows never take focus, so Keyboard.Modifiers can be stale; poll the key instead.
        moveGroup = Native.IsKeyDown(Native.VkShift);
        snapEnabled = !Native.IsKeyDown(Native.VkControl);
        dragWindowStart = new Point(Left, Top);
        dragMouseStart = Mouse.GetPosition(null);
        dragging = true;
        CaptureMouse();
        MouseMove += OnWidgetDragMove;
        MouseUp += OnWidgetDragEnd;
    }

    private void OnWidgetDragMove(object? sender, MouseEventArgs e)
    {
        if (!dragging) return;
        var now = Mouse.GetPosition(null);
        double x = dragWindowStart.X + now.X - dragMouseStart.X;
        double y = dragWindowStart.Y + now.Y - dragMouseStart.Y;
        // Keep the widget reachable, then snap to grid and nearby widget edges.
        x = Math.Clamp(x, SystemParameters.VirtualScreenLeft,
            SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - Width);
        y = Math.Clamp(y, SystemParameters.VirtualScreenTop,
            SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - Height);
        if (snapEnabled)
        {
            x = SnapAxis(x, Width, horizontal: true, out double verticalGuide);
            y = SnapAxis(y, Height, horizontal: false, out double horizontalGuide);
            SnapGuides.Show(verticalGuide, horizontalGuide);
        }
        else
            SnapGuides.Show(0, 0); // Ctrl released mid-drag: clear any leftover guides
        if (x != Left || y != Top)
        {
            Left = x;
            Top = y;
        }
    }

    private void OnWidgetDragEnd(object? sender, MouseButtonEventArgs e)
    {
        if (!dragging) return;
        ReportMovement();
        dragging = false;
        MouseMove -= OnWidgetDragMove;
        MouseUp -= OnWidgetDragEnd;
        ReleaseMouseCapture();
        SnapGuides.Hide();
        DragFinished?.Invoke();
    }

    /// <summary>
    /// Snaps <paramref name="position"/> to the nearest widget/screen edge or center within
    /// <see cref="SnapDistance"/> on the matching axis (a guide line is reported for
    /// alignment snaps); otherwise falls back to the <see cref="GridStep"/> grid as a small
    /// magnet within <see cref="GridSnapDistance"/> so free dragging stays smooth. The
    /// targets list is reused across calls so dragging allocates nothing.
    /// </summary>
    private readonly List<double> snapTargets = [];

    private double SnapAxis(double position, double size, bool horizontal, out double guide)
    {
        guide = 0;
        var targets = snapTargets;
        targets.Clear();
        if (horizontal)
        {
            double screenWidth = SystemParameters.VirtualScreenWidth;
            targets.Add(SystemParameters.VirtualScreenLeft);
            targets.Add(SystemParameters.VirtualScreenLeft + screenWidth / 2);
            targets.Add(SystemParameters.VirtualScreenLeft + screenWidth);
            foreach (HudWindow other in OpenWindows)
            {
                if (ReferenceEquals(other, this) || !other.IsVisible) continue;
                targets.Add(other.Left);
                targets.Add(other.Left + other.Width / 2);
                targets.Add(other.Left + other.Width);
            }
        }
        else
        {
            double screenHeight = SystemParameters.VirtualScreenHeight;
            targets.Add(SystemParameters.VirtualScreenTop);
            targets.Add(SystemParameters.VirtualScreenTop + screenHeight / 2);
            targets.Add(SystemParameters.VirtualScreenTop + screenHeight);
            foreach (HudWindow other in OpenWindows)
            {
                if (ReferenceEquals(other, this) || !other.IsVisible) continue;
                targets.Add(other.Top);
                targets.Add(other.Top + other.Height / 2);
                targets.Add(other.Top + other.Height);
            }
        }
        double half = size / 2;
        double best = SnapDistance, bestPosition = position;
        foreach (double target in targets)
            for (int k = 0; k < 3; k++)
            {
                double candidate = target - k * half;
                double distance = Math.Abs(candidate - position);
                if (distance <= SnapDistance && distance < best)
                {
                    best = distance;
                    bestPosition = candidate;
                    guide = target;
                }
            }
        if (guide != 0) return bestPosition;
        double gridded = Math.Round(position / GridStep) * GridStep;
        return Math.Abs(gridded - position) <= GridSnapDistance ? gridded : position;
    }

    private void ReportMovement()
    {
        if (!dragging) return;
        var position = new Point(Left, Top);
        var displacement = position - lastPosition;
        if (displacement.X == 0 && displacement.Y == 0) return;
        lastPosition = position;
        Moving?.Invoke(displacement.X, displacement.Y, moveGroup);
    }

    public void SyncPosition()
    {
        Left = widget.X;
        Top = widget.Y;
    }

    public void SyncLayout()
    {
        Width = widget.Width;
        Height = widget.Height;
        visual.InvalidateVisual();
    }

    public void SetEditing(bool value)
    {
        editing = value;
        visual.Editing = value;
        Cursor = value ? Cursors.SizeAll : null;
        ToolTip = value ? Loc.T("Drag to move this widget · Shift+drag moves the whole group · Snaps to grid and nearby widgets · Ctrl+drag disables snapping") : null;
        ApplyWindowStyle();
        visual.InvalidateVisual();
        UpdateVisibility();
    }

    public void SetOverlayVisible(bool value)
    {
        overlayVisible = value;
        UpdateVisibility();
    }

    private void ApplyWindowStyle()
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero) return;

        const int toolWindow = 0x80, noActivate = 0x08000000, transparent = 0x20;
        int style = Native.GetWindowLong(handle, -20) | toolWindow | noActivate;
        Native.SetWindowLong(handle, -20, editing ? style & ~transparent : style | transparent);
    }

    public void Refresh(object? value)
    {
        hasValue = HasValue(widget, value);
        visual.SetValue(value);
        UpdateVisibility();
    }

    private void UpdateVisibility()
    {
        bool shouldShow = overlayVisible && widget.Enabled && (editing || hasValue);
        if (shouldShow && !IsVisible) Show();
        else if (!shouldShow && IsVisible) Hide();
    }

    private static bool HasValue(Widget widget, object? value)
    {
        if (value is null || HudVisual.IsOmittedValue(widget, value)) return false;
        return value switch
        {
            string text => !string.IsNullOrWhiteSpace(text),
            ROBdk97.ScLocalTelemetry.Models.Gauge => Feed.Number(value) is not null,
            ShieldStatus shields => HasShieldValue(shields),
            ActorLocationTelemetry location => location.Hierarchy.Any(item =>
                !string.IsNullOrWhiteSpace(item.DisplayName)),
            TrackedContractTelemetry contract => contract.Revision > 0,
            byte or sbyte or short or ushort or int or uint or long or ulong or float or double or decimal =>
                Feed.Number(value) is not null,
            _ => true
        };
    }

    private static bool HasShieldValue(ShieldStatus shields)
    {
        if (float.IsFinite(shields.Level)) return true;
        foreach (float face in shields.Faces)
            if (float.IsFinite(face)) return true;
        return false;
    }

    public static bool IsOnScreen(Widget widget)
    {
        var desktop = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop,
            SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        var bounds = new Rect(widget.X, widget.Y, widget.Width, widget.Height);
        bounds.Intersect(desktop);
        return !bounds.IsEmpty && bounds.Width >= 32 && bounds.Height >= 24;
    }
}

sealed class HudVisual(Widget widget) : FrameworkElement
{
    private const double AnimationDurationMs = 180;
    private object? value;
    private double? animatedNumber;
    private double animationFrom, animationTo;
    private long animationStarted;
    public object? Value => value;
    public bool Editing { get; set; }

    // Frozen brushes are immutable and shared across renders; caching avoids
    // re-parsing colors on every frame of the value animations.
    // Declared before the brushes below so static initialization order is safe.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Brush> ColorCache = new();
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<(Color, double), Brush> FadedBrushes = new();

    private static readonly Brush White = BrushFrom("#F3FCFF");
    private static readonly Brush Muted = BrushFrom("#B9D0DB");
    private static readonly Brush Track = BrushFrom("#AB354957");
    private static readonly Brush InnerBorder = BrushFrom("#1F4E6575");
    private static readonly Brush SegmentGap = BrushFrom("#99203342");
    private static readonly Brush EditFill = BrushFrom("#D0132231");
    private static readonly Brush EditBorder = BrushFrom("#8796C2CD");
    private static readonly string[] CardinalDirections = ["N", "NE", "E", "SE", "S", "SW", "W", "NW"];
    private static readonly Typeface Body = new("Segoe UI");
    private static readonly Typeface Strong = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    private static readonly Typeface Readout = new("Consolas");

    internal static Brush BrushFrom(string color) =>
        ColorCache.GetOrAdd(color, static value =>
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(value));
            brush.Freeze();
            return brush;
        });

    private static Brush WithOpacity(Brush brush, double opacity)
    {
        if (brush is not SolidColorBrush solid) return brush;
        return FadedBrushes.GetOrAdd((solid.Color, opacity), static entry =>
        {
            var faded = new SolidColorBrush(entry.Item1) { Opacity = entry.Item2 };
            faded.Freeze();
            return faded;
        });
    }

    internal static (double Min, double Max) Bounds(Widget widget, object? value) =>
        widget.AutomaticRange && value is ROBdk97.ScLocalTelemetry.Models.Gauge { Max: > 0 } gauge &&
        float.IsFinite(gauge.Max) ? (0, gauge.Max) : (widget.Min, widget.Max);

    internal static double? Fraction(double? number, double min, double max)
    {
        if (number is not double actual || max <= min || !double.IsFinite(max - min)) return null;
        return Math.Clamp((actual - min) / (max - min), 0, 1);
    }

    public void SetValue(object? next)
    {
        if (Equals(value, next)) return;
        value = next;
        if (Feed.Number(next) is double target)
        {
            if (animatedNumber is not double start || Math.Abs(target - start) < .001)
            {
                animatedNumber = target;
                CompositionTarget.Rendering -= Animate;
            }
            else
            {
                animationFrom = start;
                animationTo = target;
                animationStarted = Stopwatch.GetTimestamp();
                CompositionTarget.Rendering -= Animate;
                CompositionTarget.Rendering += Animate;
            }
        }
        else
        {
            animatedNumber = null;
            CompositionTarget.Rendering -= Animate;
        }
        InvalidateVisual();
    }

    private void Animate(object? sender, EventArgs e)
    {
        double progress = Math.Clamp(
            Stopwatch.GetElapsedTime(animationStarted).TotalMilliseconds / AnimationDurationMs, 0, 1);
        double eased = 1 - Math.Pow(1 - progress, 3);
        animatedNumber = animationFrom + (animationTo - animationFrom) * eased;
        if (progress >= 1)
        {
            animatedNumber = animationTo;
            CompositionTarget.Rendering -= Animate;
        }
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double width = ActualWidth, height = ActualHeight;
        if (width < 30 || height < 30) return;
        var bounds = new Rect(0.5, 0.5, width - 1, height - 1);
        dc.PushClip(new RectangleGeometry(new Rect(0, 0, width, height)));
        dc.PushOpacity(widget.Opacity);

        Brush accent = BrushFrom(ColorPickerButton.IsHexColor(widget.Color) ? widget.Color : "#64E4DB");
        if (Editing)
            dc.DrawRoundedRectangle(EditFill, new Pen(EditBorder, 1.5), bounds, 8, 8);
        bool hasHeader = !string.IsNullOrWhiteSpace(widget.Header);
        string title = hasHeader ? widget.Header : widget.Label;
        double? number = animatedNumber ?? Feed.Number(Value);
        var (min, max) = Bounds(widget, Value);
        double? fraction = Fraction(number, min, max);
        string suffix = string.IsNullOrWhiteSpace(widget.Unit) ? "" : widget.Unit == "°" ? "°" : " " + widget.Unit;
        string current = number is double amount ? Format(amount) + suffix : Value switch
        {
            null => "—",
            ROBdk97.ScLocalTelemetry.Models.Gauge => "—",
            DateTimeOffset time => time.ToLocalTime().ToString("T", CultureInfo.CurrentCulture),
            bool enabled => enabled ? "On" : "—",
            _ when IsOmittedValue(widget, Value) => "—",
            _ => Value.ToString() ?? "—"
        };

        if (widget.ShowPercent && number is not null)
            current = fraction is double normalized ? Format(normalized * 100) + "%" : "—";

        StateRule? rule = StateRule.Match(widget.StateRules, Value);
        if (rule is not null)
        {
            if (ColorPickerButton.IsHexColor(rule.Color)) accent = BrushFrom(rule.Color);
            string stateText = string.IsNullOrWhiteSpace(rule.Text) ? current : rule.Text;
            double left = 8;
            if (rule.Presentation == StatePresentation.Circle || !rule.ShowText)
            {
                double radius = Math.Min(18, height / 4);
                left = 20 + radius * 2;
                if (!rule.ShowText && hasHeader)
                {
                    const double fontSize = 17, gap = 10;
                    double labelWidth = Math.Max(0, Math.Min(MeasureText(title, fontSize, Strong), width - radius * 2 - gap - 18));
                    double start = (width - labelWidth - gap - radius * 2) / 2;
                    DrawText(dc, title, start, height / 2 - 12, labelWidth + 1, fontSize, White, true);
                    dc.DrawEllipse(accent, null, new Point(start + labelWidth + gap + radius, height / 2), radius, radius);
                }
                else
                {
                    double center = rule.ShowText ? radius + 8 : width / 2;
                    dc.DrawEllipse(accent, null, new Point(center, height / 2), radius, radius);
                }
            }
            if (rule.ShowText)
            {
                DrawText(dc, title, left, Math.Max(4, height / 2 - 22), width - left - 6, 12, Muted);
                DrawText(dc, stateText, left, height / 2 - 5, width - left - 6, 22,
                    rule.Presentation == StatePresentation.Text ? accent : White, true);
            }
        }
        else if (widget.Display == Display.HeadingBar)
        {
            DrawHeadingBar(dc, title, current, number, accent, width, height);
        }
        else if (widget.Display == Display.Compass)
        {
            DrawCompass(dc, title, current, number, accent, width, height);
        }
        else if (widget.Display == Display.Tape)
        {
            DrawTape(dc, title, current, number, min, max, accent, width, height);
        }
        else if (widget.Display == Display.Shield && Value is ShieldStatus shields)
        {
            DrawShieldStatus(dc, shields, accent, width, height);
        }
        else if (widget.Display == Display.Dial)
        {
            DrawDial(dc, title, current, fraction, min, max, accent, width, height);
        }
        else if (widget.Display == Display.Ring)
        {
            double radius = Math.Min(height - 16, Math.Min(width * .37, 120)) / 2 - 3;
            var center = new Point(radius + 10, height / 2);
            DrawRing(dc, center, radius, fraction ?? 0, accent);
            double x = center.X + radius + 12;
            DrawText(dc, title, x, Math.Max(5, height / 2 - 22), width - x - 5, 12, Muted);
            DrawText(dc, current, x, height / 2 - 5, width - x - 5, 22, White, true, mono: true);
        }
        else if (widget.Display == Display.Text && Value is ActorLocationTelemetry location)
        {
            DrawLocation(dc, location, accent, width);
        }
        else if (widget.Display == Display.Text && Value is TrackedContractTelemetry contract)
        {
            DrawContract(dc, contract, accent, width);
        }
        else if (widget.Display == Display.Text)
        {
            if (widget.HideTitle)
                DrawText(dc, current.ToUpperInvariant(), 8, Math.Max(0, (height - 15) / 2),
                    width - 24, 15, White, true, mono: true);
            else
            {
                DrawText(dc, title.ToUpperInvariant(), 8, 4, width - 24, 10, Muted);
                DrawText(dc, current, 8, 18, width - 24, 15, White, true, mono: true);
            }
            if (HasValueForIndicator(widget, Value))
                dc.DrawEllipse(accent, null, new Point(width - 9, height / 2 + 1), 2.5, 2.5);
        }
        else
        {
            DrawText(dc, title, 8, 4, width - 16, 12, Muted);
            DrawText(dc, current, 8, 18, width - 16, 19, White, true, mono: true);
            if (widget.Display is Display.Bar or Display.Range)
            {
                double barWidth = width - 16;
                double y = widget.Display == Display.Range ? height - 27 : height - (height < 50 ? 9 : 14);
                dc.DrawRoundedRectangle(Track, null, new Rect(8, y, barWidth, 7), 3.5, 3.5);
                if (fraction is double position)
                {
                    if (widget.Display == Display.Bar)
                    {
                        var progress = new Rect(8, y, barWidth * position, 7);
                        dc.DrawRoundedRectangle(WithOpacity(accent, .3), null,
                            new Rect(progress.X, progress.Y - 1, progress.Width, progress.Height + 2), 3.5, 3.5);
                        dc.DrawRoundedRectangle(accent, null, progress, 3.5, 3.5);
                    }
                    else
                    {
                        double markerX = 8 + position * barWidth;
                        dc.DrawEllipse(WithOpacity(accent, .25), null, new Point(markerX, y + 3.5), 8, 8);
                        dc.DrawEllipse(accent, null, new Point(markerX, y + 3.5), 4, 4);
                    }
                }
                if (widget.Display == Display.Bar)
                    for (int segment = 1; segment < 10; segment++)
                    {
                        double x = 8 + barWidth * segment / 10;
                        dc.DrawLine(new Pen(SegmentGap, 1.5), new Point(x, y), new Point(x, y + 7));
                    }
                if (widget.Display == Display.Range)
                {
                    DrawText(dc, Format(min), 8, y + 10, barWidth / 2, 11, Muted, mono: true);
                    DrawText(dc, Format(max), 8 + barWidth / 2, y + 10, barWidth / 2, 11, Muted, right: true, mono: true);
                }
            }
        }
        dc.Pop();
        dc.Pop();
    }

    private void DrawDial(DrawingContext dc, string title, string current, double? fraction,
        double min, double max, Brush accent, double width, double height)
    {
        double radius = Math.Min((width - 20) / 2, (height - 34) / 1.72);
        if (radius <= 0) return;

        const double startAngle = 3 * Math.PI / 4;
        const double sweep = 3 * Math.PI / 2;
        var center = new Point(width / 2, 18 + radius);
        Point OnArc(double r, double angle) =>
            new(center.X + Math.Cos(angle) * r, center.Y + Math.Sin(angle) * r);

        DrawText(dc, title.ToUpperInvariant(), 8, 2, width - 16, 12, Muted, center: true);

        var track = new StreamGeometry();
        using (var context = track.Open())
        {
            context.BeginFigure(OnArc(radius, startAngle), false, false);
            context.ArcTo(OnArc(radius, startAngle + sweep), new Size(radius, radius), 0,
                true, SweepDirection.Clockwise, true, false);
        }
        dc.DrawGeometry(null, new Pen(Track, 4)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round
        }, track);
        if (fraction is > 0)
        {
            var activeArc = new StreamGeometry();
            using (var context = activeArc.Open())
            {
                context.BeginFigure(OnArc(radius, startAngle), false, false);
                context.ArcTo(OnArc(radius, startAngle + sweep * fraction.Value), new Size(radius, radius), 0,
                    fraction.Value > 2d / 3d, SweepDirection.Clockwise, true, false);
            }
            dc.DrawGeometry(null, new Pen(WithOpacity(accent, .12), 7)
            {
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round
            }, activeArc);
            dc.DrawGeometry(null, new Pen(accent, 2.5)
            {
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round
            }, activeArc);
        }

        for (int tick = 0; tick <= 20; tick++)
        {
            double angle = startAngle + sweep * tick / 20;
            bool major = tick % 5 == 0;
            dc.DrawLine(new Pen(major ? accent : InnerBorder, major ? 1.5 : 1),
                OnArc(radius - 1, angle), OnArc(radius - (major ? 10 : 5), angle));
        }

        DrawText(dc, Format(min), 5, center.Y + radius * .53, width * .32, 11, Muted, mono: true);
        DrawText(dc, Format(max), width * .68, center.Y + radius * .53, width * .32, 11, Muted, right: true, mono: true);

        if (fraction is double position)
        {
            double angle = startAngle + sweep * position;
            Point needle = OnArc(radius * .76, angle);
            dc.DrawLine(new Pen(WithOpacity(accent, .14), 6), center, needle);
            dc.DrawLine(new Pen(accent, 2.2)
            {
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round
            }, center, needle);
            dc.DrawEllipse(null, new Pen(accent, 1.2), center, 5, 5);
            dc.DrawEllipse(accent, null, center, 1.8, 1.8);
        }

        double valueWidth = Math.Min(width - 24, radius * 1.55);
        DrawText(dc, current, center.X - valueWidth / 2, center.Y + radius * .2, valueWidth,
            Math.Clamp(radius * .34, 11, 18), White, strong: true, center: true, mono: true);
    }

    private void DrawHeadingBar(DrawingContext dc, string title, string current, double? heading,
        Brush accent, double width, double height)
    {
        DrawText(dc, title.ToUpperInvariant(), 8, 2, width - 16, 11, Muted, center: true);
        double centerX = width / 2;
        double normalized = heading is double value && double.IsFinite(value)
            ? (value % 360 + 360) % 360
            : 0;
        var headingBadge = new Rect(centerX - 40, 15, 80, 19);
        dc.DrawRoundedRectangle(BrushFrom("#B0111E2A"), new Pen(WithOpacity(accent, .72), 1),
            headingBadge, 9, 9);
        DrawText(dc, current, headingBadge.X + 3, headingBadge.Y + 1, headingBadge.Width - 6,
            13, White, strong: true, center: true, mono: true);

        double axisY = height - 12;
        double pixelsPerDegree = (width - 32) / 120;
        dc.DrawLine(new Pen(Track, 2), new Point(16, axisY), new Point(width - 16, axisY));
        if (heading is double bearing && double.IsFinite(bearing))
        {
            double firstTick = Math.Ceiling((normalized - 60) / 5) * 5;
            for (double tick = firstTick; tick <= normalized + 60; tick += 5)
            {
                double x = centerX + (tick - normalized) * pixelsPerDegree;
                if (x < 16 || x > width - 16) continue;

                double wrapped = (tick % 360 + 360) % 360;
                bool major = Math.Abs(tick / 15 - Math.Round(tick / 15)) < .001;
                dc.DrawLine(new Pen(major ? accent : Muted, major ? 1.25 : .8),
                    new Point(x, axisY), new Point(x, axisY - (major ? 12 : 5)));
                if (major && Math.Abs(tick - normalized) > 7.5)
                    DrawText(dc, wrapped.ToString("000", CultureInfo.CurrentCulture),
                        x - 17, axisY - 25, 34, 10, Muted, center: true, mono: true);
            }
        }

        dc.DrawLine(new Pen(WithOpacity(accent, .15), 5),
            new Point(centerX, axisY - 22), new Point(centerX, axisY - 2));
        dc.DrawLine(new Pen(accent, 1.7),
            new Point(centerX, axisY - 22), new Point(centerX, axisY - 2));
        dc.DrawLine(new Pen(accent, 1.7),
            new Point(centerX - 4, axisY - 6), new Point(centerX, axisY - 2));
        dc.DrawLine(new Pen(accent, 1.7),
            new Point(centerX + 4, axisY - 6), new Point(centerX, axisY - 2));
    }

    private void DrawCompass(DrawingContext dc, string title, string current, double? heading,
        Brush accent, double width, double height)
    {
        DrawText(dc, title.ToUpperInvariant(), 4, 2, width - 8, 11, Muted, center: true);
        double centerX = width / 2;
        double normalizedHeading = heading is double value && double.IsFinite(value)
            ? (value % 360 + 360) % 360
            : 0;
        int direction = (int)Math.Round(normalizedHeading / 45) % CardinalDirections.Length;
        string bearing = heading is double validHeading && double.IsFinite(validHeading)
            ? $"{CardinalDirections[direction]} {current}"
            : current;
        var headingBadge = new Rect(centerX - 38, 15, 76, 18);
        dc.DrawRoundedRectangle(BrushFrom("#B0111E2A"), new Pen(WithOpacity(accent, .72), 1),
            headingBadge, 9, 9);
        DrawText(dc, bearing, headingBadge.X + 3, headingBadge.Y + 1, headingBadge.Width - 6,
            12, White, strong: true, center: true, mono: true);

        double radius = Math.Min(width * .4, (height - 34) * .42);
        if (radius <= 8) return;
        double centerY = headingBadge.Bottom + radius + 2;
        var center = new Point(centerX, centerY);
        dc.DrawEllipse(null, new Pen(WithOpacity(accent, .25), 1.2), center, radius, radius);
        dc.DrawEllipse(null, new Pen(Track, 1), center, radius - 5, radius - 5);

        for (int tick = 0; tick < 360; tick += 15)
        {
            double angle = tick * Math.PI / 180 - Math.PI / 2;
            bool major = tick % 45 == 0;
            double innerRadius = radius - (major ? 9 : 4);
            var inner = new Point(centerX + Math.Cos(angle) * innerRadius,
                centerY + Math.Sin(angle) * innerRadius);
            var outer = new Point(centerX + Math.Cos(angle) * (radius - 1),
                centerY + Math.Sin(angle) * (radius - 1));
            dc.DrawLine(new Pen(major ? accent : Muted, major ? 1.3 : .8), inner, outer);
        }

        for (int index = 0; index < CardinalDirections.Length; index += 2)
        {
            double angle = index * 45 * Math.PI / 180 - Math.PI / 2;
            double labelRadius = radius * .78;
            double x = centerX + Math.Cos(angle) * labelRadius;
            double y = centerY + Math.Sin(angle) * labelRadius;
            Brush labelColor = index == direction ? accent : Muted;
            DrawText(dc, CardinalDirections[index], x - 12, y - 6, 24, 9,
                labelColor, strong: index == direction, center: true);
        }

        double headingAngle = normalizedHeading * Math.PI / 180 - Math.PI / 2;
        var directionVector = new Vector(Math.Cos(headingAngle), Math.Sin(headingAngle));
        Point tip = center + directionVector * (radius * .55);
        dc.DrawLine(new Pen(WithOpacity(accent, .16), 7), center, tip);
        dc.DrawLine(new Pen(accent, 2.2)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round
        }, center, tip);
        Point arrowBase = tip - directionVector * 8;
        var perpendicular = new Vector(-directionVector.Y, directionVector.X);
        Point firstSide = arrowBase + perpendicular * 4;
        Point secondSide = arrowBase - perpendicular * 4;
        var arrow = new StreamGeometry();
        using (var context = arrow.Open())
        {
            context.BeginFigure(tip, true, true);
            context.LineTo(firstSide, true, false);
            context.LineTo(secondSide, true, false);
        }
        arrow.Freeze();
        dc.DrawGeometry(accent, null, arrow);
        dc.DrawEllipse(BrushFrom("#D0132231"), new Pen(accent, 1.4), center, 3.5, 3.5);
    }

    private void DrawLocation(DrawingContext dc, ActorLocationTelemetry location, Brush accent, double width)
    {
        string[] hierarchy = location.Hierarchy
            .Select(item => item.DisplayName)
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .ToArray();
        string current = hierarchy.LastOrDefault() ?? "";
        DrawText(dc, "CURRENT LOCATION", 8, 3, width - 16, 10, Muted);
        DrawText(dc, string.IsNullOrWhiteSpace(current) ? "Location unavailable" : current,
            8, 19, width - 16, 19, White, true);

        var context = new List<string>();
        if (hierarchy.Length > 1)
            context.Add(string.Join(" / ", hierarchy.Take(hierarchy.Length - 1)));
        if (location.ArmisticeZone) context.Add("Armistice zone");
        if (context.Count > 0)
            DrawText(dc, string.Join("  ·  ", context), 8, 43, width - 16, 14, accent);
    }

    private void DrawContract(DrawingContext dc, TrackedContractTelemetry contract, Brush accent, double width)
    {
        DrawText(dc, "CURRENT CONTRACT", 8, 3, width - 16, 10, Muted);
        if (contract.Details is not ContractTelemetry details ||
            contract.DetailsRevision != contract.Revision)
        {
            DrawText(dc, "Updating contract details", 8, 21, width - 16, 18, accent, true);
            return;
        }

        string title = string.IsNullOrWhiteSpace(details.Title) ? details.ContractId : details.Title;
        DrawText(dc, title, 8, 18, width - 16, 20, White, true);

        var metadata = new List<string>();
        if (!string.IsNullOrWhiteSpace(details.GiverName)) metadata.Add(details.GiverName);
        if (details.ObjectivesTotal > 0)
            metadata.Add($"{details.ObjectivesCompleted}/{details.ObjectivesTotal} objectives");
        if (metadata.Count > 0)
            DrawText(dc, string.Join("  ·  ", metadata), 8, 41, width - 16, 13, Muted);

        if (!string.IsNullOrWhiteSpace(details.CurrentObjective))
            DrawText(dc, $"OBJECTIVE · {details.CurrentObjective}", 8, 57, width - 16, 18, accent);
    }

    private void DrawTape(DrawingContext dc, string title, string current, double? number,
        double min, double max, Brush accent, double width, double height)
    {
        DrawText(dc, title.ToUpperInvariant(), 4, 2, width - 8, 12, Muted, center: true);
        if (number is not double value || !double.IsFinite(value) ||
            !double.IsFinite(max - min) || max <= min) return;

        double halfSpan = Math.Max((max - min) * .07, Math.Max(Math.Abs(value) * .08, 25));
        if (!double.IsFinite(halfSpan) || halfSpan <= 0) return;
        double majorStep = NiceStep(halfSpan / 4);
        double minorStep = majorStep / 5;
        double axisX = widget.X + widget.Width / 2 <
            SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth / 2
                ? width - 12 : 12;
        bool labelsRight = axisX < width / 2;
        double centerY = height * .52;
        double scaleHeight = height - 50;

        dc.DrawLine(new Pen(Track, 1.5), new Point(axisX, 24), new Point(axisX, height - 8));

        double firstTick = Math.Ceiling((value - halfSpan) / minorStep) * minorStep;
        for (double tick = firstTick; tick <= value + halfSpan; tick += minorStep)
        {
            if (tick < min || tick > max) continue;
            double y = centerY - (tick - value) * scaleHeight / (2 * halfSpan);
            if (y < 25 || y > height - 9) continue;
            bool major = Math.Abs(tick / majorStep - Math.Round(tick / majorStep)) < .001;
            double length = major ? 12 : 5;
            double endX = axisX + (labelsRight ? length : -length);
            dc.DrawLine(new Pen(major ? accent : Muted, major ? 1.25 : .75),
                new Point(axisX, y), new Point(endX, y));
            if (major)
            {
                double labelX = labelsRight ? axisX + 15 : 2;
                double labelWidth = Math.Max(0, labelsRight ? width - labelX - 2 : axisX - 18);
                DrawText(dc, Format(tick), labelX, y - 6, labelWidth, 10, Muted,
                    right: !labelsRight, mono: true);
            }
        }

        dc.DrawLine(new Pen(WithOpacity(accent, .12), 5),
            new Point(axisX, centerY), new Point(axisX + (labelsRight ? 14 : -14), centerY));
        dc.DrawLine(new Pen(accent, 1.5),
            new Point(axisX, centerY), new Point(axisX + (labelsRight ? 14 : -14), centerY));
        var valuePlate = new Rect(3, centerY - 13, width - 6, 26);
        dc.DrawRoundedRectangle(BrushFrom("#D0101C27"), new Pen(WithOpacity(accent, .8), 1),
            valuePlate, 4, 4);
        DrawText(dc, current, valuePlate.X + 3, valuePlate.Y + 4, valuePlate.Width - 6,
            13, White, strong: true, center: true, mono: true);
    }

    private static double NiceStep(double value)
    {
        if (!double.IsFinite(value) || value <= 0) return 1;
        double magnitude = Math.Pow(10, Math.Floor(Math.Log10(value)));
        double normalized = value / magnitude;
        double step = normalized <= 1 ? 1 : normalized <= 2 ? 2 : normalized <= 5 ? 5 : 10;
        return step * magnitude;
    }

    private void DrawShieldStatus(DrawingContext dc, ShieldStatus shields, Brush accent,
        double width, double height)
    {
        string total = float.IsFinite(shields.Level) ? Format(Math.Clamp(shields.Level, 0, 1) * 100) + "%" : "—";
        DrawText(dc, "SHIELDS", 8, 3, width - 58, 10, Muted);
        DrawText(dc, total, width - 54, 2, 46, 14, White, true, right: true, mono: true);

        string[] labels = ["F", "B", "L", "R"];
        var faces = new List<float>();
        foreach (float face in shields.Faces)
            faces.Add(face);
        int faceCount = Math.Min(faces.Count, labels.Length);
        if (faceCount == 0) return;
        double segmentWidth = (width - 16) / faceCount;
        for (int index = 0; index < faceCount; index++)
        {
            double x = 8 + index * segmentWidth;
            DrawText(dc, labels[index], x, 20, segmentWidth, 10, Muted, center: true);
            dc.DrawRoundedRectangle(Track, null, new Rect(x + 2, height - 12, segmentWidth - 4, 5), 2.5, 2.5);
            double fraction = float.IsFinite(faces[index]) ? Math.Clamp(faces[index], 0, 1) : 0;
            dc.DrawRoundedRectangle(accent, null,
                new Rect(x + 2, height - 12, (segmentWidth - 4) * fraction, 5), 2.5, 2.5);
        }
    }

    internal static bool IsOffValue(object? value) => value switch
    {
        bool enabled => !enabled,
        string text => string.Equals(text.Trim(), "off", StringComparison.OrdinalIgnoreCase),
        Enum state => string.Equals(state.ToString(), "off", StringComparison.OrdinalIgnoreCase),
        _ => false
    };

    internal static bool IsOmittedValue(Widget widget, object? value) =>
        IsOffValue(value) ||
        (widget.Field == "Vehicle.Flight.LandingGear" &&
            value is DeploymentState.Retracted or DeploymentState.Unknown) ||
        (widget.Field == "Actor.State.OperatorMode" &&
            value is OperatorMode.Inactive or OperatorMode.Unknown) ||
        (widget.Field == "Vehicle.QuantumTravel.State" && value is not QuantumTravelState.Idle);

    private static bool HasValueForIndicator(Widget widget, object? value) =>
        value is not null && !IsOmittedValue(widget, value) &&
        (value is not string text || !string.IsNullOrWhiteSpace(text));

    private string Format(double number) => number.ToString("F" + widget.Decimals, CultureInfo.CurrentCulture);

    private double MeasureText(string text, double size, Typeface typeface) =>
        new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface,
            size, White, VisualTreeHelper.GetDpi(this).PixelsPerDip).Width;

    private void DrawText(DrawingContext dc, string text, double x, double y, double width, double size, Brush color,
        bool strong = false, bool right = false, bool center = false, bool mono = false)
    {
        if (width < 2 || text.Length == 0) return;
        Typeface typeface = mono ? Readout : strong ? Strong : Body;
        var line = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            typeface, size, color, VisualTreeHelper.GetDpi(this).PixelsPerDip)
        {
            MaxTextWidth = width,
            MaxLineCount = 1,
            Trimming = TextTrimming.CharacterEllipsis,
            TextAlignment = center ? TextAlignment.Center : right ? TextAlignment.Right : TextAlignment.Left
        };
        var shadow = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            typeface, size, Brushes.Black, VisualTreeHelper.GetDpi(this).PixelsPerDip)
        {
            MaxTextWidth = width, MaxLineCount = 1, Trimming = line.Trimming, TextAlignment = line.TextAlignment
        };
        dc.DrawText(shadow, new Point(x + 1, y + 1));
        dc.DrawText(line, new Point(x, y));
    }

    private static void DrawRing(DrawingContext dc, Point center, double radius, double fraction, Brush accent)
    {
        if (radius <= 0) return;
        dc.DrawEllipse(null, new Pen(Track, 5), center, radius, radius);
        if (fraction >= 1)
        {
            dc.DrawEllipse(null, new Pen(WithOpacity(accent, .12), 8), center, radius, radius);
            dc.DrawEllipse(null, new Pen(accent, 5), center, radius, radius);
        }
        else if (fraction > 0)
        {
            double angle = fraction * Math.Tau;
            Point end = new(center.X + Math.Sin(angle) * radius, center.Y - Math.Cos(angle) * radius);
            var arc = new StreamGeometry();
            using (var context = arc.Open())
            {
                context.BeginFigure(new Point(center.X, center.Y - radius), false, false);
                context.ArcTo(end, new Size(radius, radius), 0, fraction > .5, SweepDirection.Clockwise, true, false);
            }
            dc.DrawGeometry(null, new Pen(WithOpacity(accent, .12), 8)
            {
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round
            }, arc);
            dc.DrawGeometry(null, new Pen(accent, 5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, arc);
        }
    }
}

static class Native
{
    public const int VkShift = 0x10, VkControl = 0x11;

    public static bool IsKeyDown(int virtualKey) => GetAsyncKeyState(virtualKey) < 0;

    [DllImport("user32.dll")]
    public static extern short GetAsyncKeyState(int virtualKey);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    public static extern int GetWindowLong(IntPtr hwnd, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
    public static extern int SetWindowLong(IntPtr hwnd, int index, int value);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint key);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool UnregisterHotKey(IntPtr hwnd, int id);

    [DllImport("user32.dll")]
    public static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    public static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);
}
