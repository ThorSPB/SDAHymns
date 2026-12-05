using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using SDAHymns.Desktop.Localization;
using SDAHymns.Desktop.Services;
using SDAHymns.Desktop.Views;

namespace SDAHymns.Desktop.Controls;

/// <summary>
/// The screen check (D20), drawn over a projector window's slide in the slide's own pixels:
/// <list type="bullet">
/// <item>the picture's edge (purple);</item>
/// <item>the look's safe area (blue, dashed);</item>
/// <item>the box the text on show takes (yellow);</item>
/// <item>a label with the screen's and the picture's sizes, the margins, the text size, its lines and
/// how much of the picture it takes.</item>
/// </list>
/// With no hymn on show it draws a test card: a 10 % grid, corner marks, a circle (round only when the
/// projector keeps the shape), colour bars in the slide's colours and an 11-step grey ramp.
/// </summary>
public sealed class ScreenCheckOverlay : Control
{
    private static readonly IBrush Edge = new SolidColorBrush(Color.Parse("#E040FB"));
    private static readonly IBrush Safe = new SolidColorBrush(Color.Parse("#29B6F6"));
    private static readonly IBrush TextBox = new SolidColorBrush(Color.Parse("#FFD600"));
    private static readonly IBrush Grid = new SolidColorBrush(Color.FromArgb(70, 255, 255, 255));
    private static readonly IBrush LabelBack = new SolidColorBrush(Color.FromArgb(215, 12, 12, 16));
    private static readonly Typeface Face = new("Inter");

    private readonly DispatcherTimer _refresh;

    public ScreenCheckOverlay()
    {
        IsHitTestVisible = false;
        // Created stopped (the constructor that takes a callback starts it): it runs only while the check shows.
        _refresh = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(250) };
        _refresh.Tick += (_, _) => InvalidateVisual();
    }

    /// <summary>The slide it measures; every layout pass of it redraws the check (a new slide at once).</summary>
    public SlideView? Slide
    {
        get => _slide;
        set
        {
            if (_slide is not null)
            {
                _slide.LayoutUpdated -= OnSlideLaidOut;
            }

            _slide = value;
            if (_slide is not null)
            {
                _slide.LayoutUpdated += OnSlideLaidOut;
            }
        }
    }

    private SlideView? _slide;

    private void OnSlideLaidOut(object? sender, EventArgs e)
    {
        if (IsVisible)
        {
            InvalidateVisual();
        }
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsVisibleProperty)
        {
            if (IsVisible)
            {
                _refresh.Start();
            }
            else
            {
                _refresh.Stop();
            }
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _refresh.Stop();
    }

    /// <summary>The label's lines; pure, so the wording is tested without a window.</summary>
    public static IReadOnlyList<string> Describe(
        PixelSize screen, double scaling, Size canvas, string aspectMode, Thickness safe, double fontSize, (Rect Bounds, int Lines)? text)
    {
        static string N(double v) => Math.Round(v).ToString(CultureInfo.InvariantCulture);
        var mode = aspectMode is "4:3" or "16:9"
            ? Strings.Format("screenCheck.mode.forced", ("m", aspectMode))
            : Strings.Get("screenCheck.mode.auto");
        var lines = new List<string>
        {
            Strings.Format("screenCheck.screen", ("w", screen.Width), ("h", screen.Height), ("s", N(scaling * 100))),
            Strings.Format("screenCheck.canvas", ("w", N(canvas.Width)), ("h", N(canvas.Height)), ("mode", mode)),
            Strings.Format("screenCheck.safe", ("l", N(safe.Left)), ("r", N(safe.Right)), ("t", N(safe.Top)), ("b", N(safe.Bottom))),
        };
        if (text is { } t && canvas.Width > 0 && canvas.Height > 0)
        {
            lines.Add(Strings.Format("screenCheck.text",
                ("f", N(fontSize)), ("n", t.Lines), ("wp", N(t.Bounds.Width * 100 / canvas.Width)), ("hp", N(t.Bounds.Height * 100 / canvas.Height))));
        }

        return lines;
    }

    public override void Render(DrawingContext context)
    {
        if (Slide is not { } slide || TopLevel.GetTopLevel(this) is not Window window)
        {
            return;
        }

        var canvas = slide.Canvas;
        var safe = slide.SafeMargins;
        var text = slide.ShowsHymn ? slide.TextOnShow() : null;
        if (!slide.ShowsHymn)
        {
            DrawTestCard(context, canvas);
        }

        // The picture's edge, the safe area, the text's box.
        context.DrawRectangle(null, new Pen(Edge, 6), new Rect(3, 3, canvas.Width - 6, canvas.Height - 6));
        var safeRect = new Rect(safe.Left, safe.Top, Math.Max(0, canvas.Width - safe.Left - safe.Right), Math.Max(0, canvas.Height - safe.Top - safe.Bottom));
        context.DrawRectangle(null, new Pen(Safe, 3, new DashStyle([6, 4], 0)), safeRect);
        if (text is { } t)
        {
            context.DrawRectangle(null, new Pen(TextBox, 3), t.Bounds);
        }

        var screen = window.Screens.ScreenFromWindow(window);
        var label = Describe(
            screen?.Bounds.Size ?? PixelSize.FromSize(window.ClientSize, window.RenderScaling),
            screen?.Scaling ?? window.RenderScaling, canvas, DisplayHost.AspectMode, safe, slide.LyricsFontSize, text).ToList();
        label.Add(Strings.Get(slide.ShowsHymn ? "screenCheck.legend" : "screenCheck.card"));
        DrawLabel(context, label, canvas, text?.Bounds);
    }

    private static void DrawLabel(DrawingContext context, IReadOnlyList<string> lines, Size canvas, Rect? avoid)
    {
        const double size = 20;
        var texts = lines.Select(l => new FormattedText(l, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, Face, size, Brushes.White)).ToList();
        var width = texts.Max(t => t.Width) + 28;
        var height = texts.Sum(t => t.Height + 4) + 20;

        // In the corner that covers the least of the text (top-right first: lyrics are left-aligned).
        var box = new Size(width, height);
        Point[] corners =
        [
            new(canvas.Width - width - 20, 20), new(20, 20),
            new(canvas.Width - width - 20, canvas.Height - height - 20), new(20, canvas.Height - height - 20),
        ];
        var origin = corners.OrderBy(c => avoid is { } a ? Overlap(new Rect(c, box), a) : 0).First();
        context.DrawRectangle(LabelBack, null, new RoundedRect(new Rect(origin, box), 8));
        var y = origin.Y + 10;
        foreach (var t in texts)
        {
            context.DrawText(t, new Point(origin.X + 14, y));
            y += t.Height + 4;
        }
    }

    private static double Overlap(Rect a, Rect b) => a.Intersect(b) is { Width: > 0, Height: > 0 } i ? i.Width * i.Height : 0;

    private static void DrawTestCard(DrawingContext context, Size canvas)
    {
        var (w, h) = (canvas.Width, canvas.Height);
        var gridPen = new Pen(Grid, 1);
        for (var i = 1; i < 10; i++)
        {
            context.DrawLine(gridPen, new Point(w * i / 10, 0), new Point(w * i / 10, h));
            context.DrawLine(gridPen, new Point(0, h * i / 10), new Point(w, h * i / 10));
        }

        // Corner marks: each must be visible on the projector.
        var corner = new Pen(Brushes.White, 6);
        const double arm = 90;
        foreach (var (x, y, dx, dy) in new[] { (12.0, 12.0, 1, 1), (w - 12, 12.0, -1, 1), (12.0, h - 12, 1, -1), (w - 12, h - 12, -1, -1) })
        {
            context.DrawLine(corner, new Point(x, y), new Point(x + dx * arm, y));
            context.DrawLine(corner, new Point(x, y), new Point(x, y + dy * arm));
        }

        // A circle: round only when the projector keeps the picture's shape.
        var r = h * 0.3;
        var centre = new Point(w / 2, h * 0.42);
        context.DrawEllipse(null, new Pen(Brushes.White, 4), centre, r, r);
        context.DrawLine(new Pen(Grid, 2), new Point(centre.X - r, centre.Y), new Point(centre.X + r, centre.Y));
        context.DrawLine(new Pen(Grid, 2), new Point(centre.X, centre.Y - r), new Point(centre.X, centre.Y + r));

        // Colour bars: the slide's white and gold, then red, green, blue, cyan, magenta, yellow.
        string[] bars = ["#FFFFFF", "#FFDD4B", "#FF0000", "#00FF00", "#0000FF", "#00FFFF", "#FF00FF", "#FFFF00"];
        var barTop = h * 0.76;
        var barWidth = w * 0.6 / bars.Length;
        var left = w * 0.2;
        for (var i = 0; i < bars.Length; i++)
        {
            context.DrawRectangle(new SolidColorBrush(Color.Parse(bars[i])), null, new Rect(left + i * barWidth, barTop, barWidth, h * 0.06));
        }

        // Grey ramp, 0 to 100 % in 11 steps: every step should be told apart from its neighbours.
        var stepWidth = w * 0.6 / 11;
        for (var i = 0; i <= 10; i++)
        {
            var v = (byte)Math.Round(255 * i / 10.0);
            context.DrawRectangle(new SolidColorBrush(Color.FromRgb(v, v, v)), null, new Rect(left + i * stepWidth, barTop + h * 0.065, stepWidth, h * 0.05));
        }
    }
}
