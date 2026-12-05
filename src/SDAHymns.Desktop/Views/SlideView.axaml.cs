using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Styling;
using Avalonia.Animation.Easings;
using Avalonia.Animation;
using Avalonia.Media;
using Avalonia.VisualTree;
using SDAHymns.Core.Data.Models;
using Avalonia.Controls.Documents;
using SDAHymns.Desktop.Localization;
using SDAHymns.Desktop.Rendering;
using SDAHymns.Desktop.ViewModels;

namespace SDAHymns.Desktop.Views;

/// <summary>
/// Draws the current slide of a presentation with a display profile applied.
/// </summary>
/// <remarks>
/// <para>
/// Used by the projector window and by the main window's preview, so what the operator
/// previews is what the congregation sees.
/// </para>
/// <para>
/// It follows its view model on its own: a new hymn is refitted, a new slide gets its
/// caption and refrain styling, and a profile change (or a profile that finishes loading
/// after the window opened, which the remote widget hit) is applied when it happens. The
/// display window used to apply a profile once at creation and style refrains only then.
/// </para>
/// </remarks>
public partial class SlideView : UserControl
{
    /// <summary>A title slide's text grows to this; below the floor it wraps (D28: its lines are laid out by TitleLayout).</summary>
    private const double TitleMaxSize = 120;
    private const double TitleMinSize = 56;

    private ISlideSource? _viewModel;
    private double _safeWidth = 1720;
    private DisplayProfile? _profile;
    private FitResult _fit = new(56, false);

    public SlideView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Attach(_detached ? null : DataContext as ISlideSource);
        AttachedToVisualTree += (_, _) =>
        {
            TextSize.Changed += Refit;
            if (_detached)
            {
                // back on screen: follow the show again, catching up with what changed meanwhile
                _detached = false;
                Attach(DataContext as ISlideSource);
            }
        };
        DetachedFromVisualTree += (_, _) =>
        {
            TextSize.Changed -= Refit;
            // Off screen (its window closed): let go of the show. The show lives as long as the app, so
            // a closed projector or main window kept following it, re-laying out every slide, and was
            // never freed (D25).
            _detached = true;
            Attach(null);
        };
    }

    /// <summary>Taken off the visual tree since it was last on it; it follows no show meanwhile.</summary>
    private bool _detached;

    /// <summary>The font size the current hymn's lyrics are drawn at (for tests and the renderer).</summary>
    public double LyricsFontSize => _fit.FontSize;

    /// <summary>The canvas (slide pixels; the height is always 1080).</summary>
    public Size Canvas => new(RootBorder.Width, RootBorder.Height);

    /// <summary>The look's margins (the safe area's edges), in slide pixels.</summary>
    public Thickness SafeMargins => _profile is { } p ? new Thickness(p.MarginLeft, p.MarginTop, p.MarginRight, p.MarginBottom) : default;

    /// <summary>A hymn is on show (lyrics or its title), not the empty or end slide.</summary>
    public bool ShowsHymn => _viewModel is { CurrentHymn: not null, IsOnEndingSlide: false } source && (source.ShowVerseContent || source.ShowTitleSlide);

    /// <summary>
    /// Where the text on show is drawn on the canvas (lyrics, or the title: its ink, not the hymn's
    /// box) and how many lines it has as drawn (wrapping included), for the screen check (D20). Null
    /// with no text.
    /// </summary>
    public (Rect Bounds, int Lines)? TextOnShow()
    {
        Control? text = ContentPanel.IsVisible && ContentPanel.Children.Count > 0 ? ContentPanel
            : TitleLayer.IsVisible ? HymnTitleText
            : null;
        if (text is null || text.Bounds.Width <= 0 || text.TranslatePoint(default, RootBorder) is not { } at)
        {
            return null;
        }

        // Per section the tallest of its text blocks (the stanza number sits beside the first line,
        // so it adds none), summed over the sections; the title is one block.
        static int LinesOf(Visual v) => v.GetVisualDescendants().Prepend(v).OfType<TextBlock>()
            .Where(t => t.IsEffectivelyVisible && (!string.IsNullOrEmpty(t.Text) || t.Inlines?.Count > 0))
            .Select(t => t.TextLayout.TextLines.Count).DefaultIfEmpty(0).Max();
        var lines = text == ContentPanel ? ContentPanel.Children.Sum(LinesOf) : LinesOf(text);

        // The ink, not the hymn's box (every slide of a hymn shares one box, D13): each text block's
        // laid-out lines, placed by its alignment.
        Rect? ink = null;
        foreach (var block in text.GetVisualDescendants().Prepend(text).OfType<TextBlock>()
                     .Where(t => t.IsEffectivelyVisible && (!string.IsNullOrEmpty(t.Text) || t.Inlines?.Count > 0)))
        {
            if (block.TranslatePoint(default, RootBorder) is not { } origin)
            {
                continue;
            }

            var layout = block.TextLayout;
            var x = block.TextAlignment switch
            {
                TextAlignment.Center => origin.X + (block.Bounds.Width - layout.Width) / 2,
                TextAlignment.Right => origin.X + block.Bounds.Width - layout.Width,
                _ => origin.X,
            };
            var r = new Rect(x, origin.Y, layout.Width, layout.Height);
            ink = ink is { } u ? u.Union(r) : r;
        }

        return (ink ?? new Rect(at, text.Bounds.Size), lines);
    }

    private void Attach(ISlideSource? viewModel)
    {
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged -= OnViewModelChanged;
        }

        _viewModel = viewModel;
        if (_viewModel is null)
        {
            return;
        }

        _viewModel.PropertyChanged += OnViewModelChanged;
        if (_viewModel.ActiveProfile is not null)
        {
            ApplyProfile(_viewModel.ActiveProfile);
        }
        else
        {
            Refit();
        }
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(ISlideSource.ActiveProfile) when _viewModel?.ActiveProfile is { } profile:
                ApplyProfile(profile);
                break;

            case nameof(ISlideSource.Verses):
            case nameof(ISlideSource.CurrentHymn):
            case nameof(ISlideSource.HymnTitle):
            case nameof(ISlideSource.DisplayWidth):
            case nameof(ISlideSource.DisplayHeight):
                Refit();
                break;

            case nameof(ISlideSource.ShowTitleSlide):
                QueueTransition();
                break;

            case nameof(ISlideSource.EndSlideText):
            case nameof(ISlideSource.CurrentScreen):
            case nameof(ISlideSource.CurrentVerseLabel):
            case nameof(ISlideSource.CurrentVerseContent):
            case nameof(ISlideSource.ShowVerseContent):
            case nameof(ISlideSource.IsOnEndingSlide):
                ScheduleSlide(transition: e.PropertyName is nameof(ISlideSource.CurrentScreen) or nameof(ISlideSource.IsOnEndingSlide));
                break;
        }
    }

    /// <summary>Applies a display profile: colours, fonts, background, margins, then refits.</summary>
    public void ApplyProfile(DisplayProfile profile)
    {
        _profile = profile;

        RootBorder.Background = BackgroundBrush(profile);
        ContentPanel.Effect = TextEffect(profile);
        TitleLayer.Effect = TextEffect(profile);

        var family = ProjectionFonts.Resolve(profile.FontFamily);
        var weight = ParseFontWeight(profile.FontWeight);

        HymnTitleText.FontFamily = family;
        HymnTitleText.FontWeight = weight;
        HymnTitleText.Foreground = Brush(profile.TitleColor);

        ContentPanel.Margin = new Thickness(profile.MarginLeft, profile.MarginTop, profile.MarginRight, profile.MarginBottom);
        ContentPanel.VerticalAlignment = ParseVerticalAlignment(profile.VerticalAlignment);
        TitleLayer.Margin = ContentPanel.Margin;

        Refit();
    }

    /// <summary>Recomputes the hymn's lyric size and the title's size, then restyles the slide.</summary>
    private void Refit()
    {
        if (Diagnostics.PerfProbe.Active)
        {
            Diagnostics.PerfProbe.Refit(() => RefitCore());
        }
        else
        {
            RefitCore();
        }
    }

    private void RefitCore()
    {
        var profile = _profile ?? new DisplayProfile();
        var (canvasWidth, canvasHeight) = CanvasSize();
        RootBorder.Width = canvasWidth;
        RootBorder.Height = canvasHeight;
        var safeWidth = Math.Max(100, canvasWidth - profile.MarginLeft - profile.MarginRight);
        var safeHeight = Math.Max(100, canvasHeight - profile.MarginTop - profile.MarginBottom);
        var family = ProjectionFonts.Resolve(profile.FontFamily);
        var measurer = new AvaloniaTextMeasurer(new Typeface(family, FontStyle.Normal, ParseFontWeight(profile.FontWeight)), profile.LetterSpacing);
        ResetFits(profile, safeWidth, safeHeight, measurer);

        if (!profile.AutoFitText)
        {
            _fit = new FitResult(profile.VerseFontSize, true);
        }
        else
        {
            // One size for the hymn, per slide, or balanced between them (D21).
            _fit = FitFor(_viewModel?.CurrentScreen ?? [], profile);
        }

        _safeWidth = safeWidth;
        _box = HymnBox(profile, family, safeWidth, safeHeight, measurer);

        BuildTitle(profile, family, safeWidth);

        ApplySlideStyles();
    }

    /// <summary>
    /// The fit's bounds. Without a ceiling (MaxFontSize 0, the default) the size is whatever fits
    /// (D6); a single line as tall as the safe area is the only limit.
    /// </summary>
    private static FitSettings Settings(DisplayProfile profile, double width, double height)
    {
        var lineHeight = profile.LineHeight > 0 ? profile.LineHeight : 1.2;
        return new(width, height,
            LineHeight: lineHeight,
            MinSize: profile.MinFontSize > 0 ? profile.MinFontSize : 40,
            MaxSize: TextSize.CeilingFor(profile) is > 0 and var ceiling ? ceiling : Math.Floor(height / lineHeight));
    }

    /// <summary>What sits above or before a slide's lyrics, and how it is placed.</summary>
    private enum CaptionKind { None, StanzaNumber, Label, Continuation }

    private (CaptionKind Kind, string? Text) CaptionOf(string? label, int number, bool isContinuation, DisplayProfile profile)
    {
        if (!profile.ShowVerseNumbers || profile.VerseNumberStyle == "None")
        {
            return (CaptionKind.None, null);
        }

        if (!string.IsNullOrEmpty(label))
        {
            if (label.StartsWith("(continuare", StringComparison.OrdinalIgnoreCase))
            {
                return (CaptionKind.Continuation, label);
            }

            // The decks print "Refren:" with its colon; captions on their own line drop it.
            var text = profile.VerseNumberSeparateLine ? label.TrimEnd(':') : label.TrimEnd(':') + ":";
            return (CaptionKind.Label, text);
        }

        return number > 0 && !isContinuation ? (CaptionKind.StanzaNumber, $"{number}.") : (CaptionKind.None, null);
    }

    /// <summary>The stanza number is inline unless the profile puts captions on their own line.</summary>
    private bool NumberInline(DisplayProfile profile) => !profile.VerseNumberSeparateLine;

    private double ScaleOf(CaptionKind kind, DisplayProfile profile) => kind switch
    {
        CaptionKind.Continuation => Math.Min(profile.CaptionScale > 0 ? profile.CaptionScale : 0.5, 0.5),
        _ => profile.CaptionScale > 0 ? profile.CaptionScale : 0.5,
    };

    private SlideText SlideFor(Verse verse, DisplayProfile profile)
    {
        var (kind, text) = CaptionOf(verse.Label, verse.VerseNumber, verse.IsContinuation, profile);
        var inline = kind == CaptionKind.StanzaNumber && NumberInline(profile);
        return new SlideText(text, verse.Content, inline, ScaleOf(kind, profile), Hanging(profile) ? GutterText() : null);
    }

    /// <summary>
    /// The decks' layout: lyrics in a column after the stanza numbers, the number or
    /// "Refren:" out in the gutter ("Slăviți-L" under "Măriți", not under "1."). Used when
    /// numbers are inline and lines are left-aligned - centred text has no column to hang from.
    /// </summary>
    private static bool Hanging(DisplayProfile profile) =>
        !profile.VerseNumberSeparateLine && ParseTextAlignment(profile.TextAlignment) == TextAlignment.Left;

    /// <summary>The gutter is as wide as the hymn's widest stanza number, so the column lines up on every screen.</summary>
    private string GutterText()
    {
        var widest = _viewModel?.Verses.Where(v => v.VerseNumber > 0).Select(v => v.VerseNumber).DefaultIfEmpty(1).Max() ?? 1;
        return $"{widest}. ";
    }

    /// <summary>
    /// The box every lyrics slide of the hymn is drawn in: as wide as its widest screen and as tall
    /// as its tallest. Each screen starts at the box's top-left corner, so from slide to slide the
    /// text stays put and only its right and bottom edges move.
    /// </summary>
    private Size _box;

    private Size HymnBox(DisplayProfile profile, FontFamily family, double safeWidth, double safeHeight, AvaloniaTextMeasurer measurer)
    {
        var screens = _screens;
        var perSlide = profile.AutoFitText && TextSize.VariesFor(profile);
        var keep = _fit;
        double width = 0, height = 0;
        try
        {
            foreach (var screen in screens)
            {
                if (perSlide)
                {
                    _fit = FitFor(screen, profile);
                }

                var panel = BuildScreen(screen, profile, family);
                panel.Measure(new Size(safeWidth, double.PositiveInfinity));
                width = Math.Max(width, panel.DesiredSize.Width);
                height = Math.Max(height, panel.DesiredSize.Height);
            }
        }
        finally
        {
            _fit = keep;
        }

        return new Size(Math.Min(Math.Ceiling(width), safeWidth), Math.Min(Math.Ceiling(height), safeHeight));
    }

    /// <summary>
    /// The size a screen of the hymn is drawn at:
    /// <list type="bullet">
    /// <item>per hymn: the largest every screen fits;</item>
    /// <item>per slide: the largest this screen fits;</item>
    /// <item>balanced: this screen's, but at most <see cref="TextSize.BalancedGrowth"/> above the hymn's.</item>
    /// </list>
    /// </summary>
    // D25: the hymn's fits are measured once per refit (a new hymn, look, canvas or text-size choice),
    // then a slide change only looks its fit up. Before, Echilibrat measured every slide of the hymn
    // against every other on each press, four times per press and once per projector window: 205 ms a
    // press on an 18-slide hymn with one window, 356 ms with two.
    private FitSettings? _fitSettings;
    private AvaloniaTextMeasurer? _measurer;
    private IReadOnlyList<IReadOnlyList<Verse>> _screens = [];
    private FitResult? _uniformFit;
    private readonly Dictionary<Verse, FitResult> _ownFits = new(ReferenceEqualityComparer.Instance);

    private void ResetFits(DisplayProfile profile, double safeWidth, double safeHeight, AvaloniaTextMeasurer measurer)
    {
        _fitSettings = Settings(profile, safeWidth, safeHeight);
        _measurer = measurer;
        _screens = _viewModel?.Screens ?? [];
        _uniformFit = null;
        _ownFits.Clear();
    }

    private FitResult FitFor(IReadOnlyList<Verse> screen, DisplayProfile profile)
    {
        var settings = _fitSettings!;
        var measurer = _measurer!;
        IReadOnlyList<SlideText> Texts(IReadOnlyList<Verse> s) => s.Select(v => SlideFor(v, profile)).ToList();
        FitResult Uniform() => _uniformFit ??= LyricsFitter.FitScreens(_screens.Select(Texts), settings, measurer);
        if (TextSize.UniformFor(profile) && !TextSize.Balanced || screen.Count == 0)
        {
            return Uniform();
        }

        if (!_ownFits.TryGetValue(screen[0], out var own))
        {
            own = LyricsFitter.FitScreens([Texts(screen)], settings, measurer);
            _ownFits[screen[0]] = own;
        }

        if (!TextSize.Balanced || !profile.UniformSizePerHymn)
        {
            return own;
        }

        var uniform = Uniform();
        return own.FontSize <= uniform.FontSize * (1 + TextSize.BalancedGrowth)
            ? own
            : new FitResult(Math.Floor(uniform.FontSize * (1 + TextSize.BalancedGrowth)), own.Wrap);
    }

    // D25: one update per press. A press changes four of the source's properties (the screen, its
    // label and content, whether lyrics show), and each restyled (or, per slide, refitted) the slide.
    private bool _slidePending;
    private bool _transitionAfter;

    private void ScheduleSlide(bool transition)
    {
        _transitionAfter |= transition;
        if (_slidePending)
        {
            return;
        }

        _slidePending = true;
        Avalonia.Threading.Dispatcher.UIThread.Post(FlushSlide, Avalonia.Threading.DispatcherPriority.Send);
    }

    private void FlushSlide()
    {
        _slidePending = false;
        if (_viewModel is null)
        {
            _transitionAfter = false;
            return;
        }

        if (_transitionAfter)
        {
            _transitionAfter = false;
            QueueTransition();
        }

        if (_profile is { AutoFitText: true } profile && TextSize.VariesFor(profile) && _fitSettings is not null)
        {
            _fit = FitFor(_viewModel?.CurrentScreen ?? [], profile);
        }

        ApplySlideStyles();
    }

    private StackPanel BuildScreen(IReadOnlyList<Verse> screen, DisplayProfile profile, FontFamily family)
    {
        var panel = new StackPanel();
        for (var i = 0; i < screen.Count; i++)
        {
            var section = BuildSection(screen[i], profile, family);
            if (i > 0)
            {
                section.Margin = new Thickness(0, _fit.FontSize * LyricsFitter.SectionGap, 0, 0);
            }

            panel.Children.Add(section);
        }

        return panel;
    }

    /// <summary>
    /// The canvas's width in slide pixels (its height is the source's, 1080). 0 = the show's format
    /// (the main window's previews); a projector window sets its own screen's shape (D19).
    /// </summary>
    public static readonly StyledProperty<double> CanvasWidthProperty =
        AvaloniaProperty.Register<SlideView, double>(nameof(CanvasWidth));

    public double CanvasWidth
    {
        get => GetValue(CanvasWidthProperty);
        set => SetValue(CanvasWidthProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == CanvasWidthProperty && _viewModel is not null)
        {
            Refit();
        }
    }

    private (double Width, double Height) CanvasSize()
    {
        var height = _viewModel?.DisplayHeight ?? 1080;
        var width = CanvasWidth > 0 ? CanvasWidth : _viewModel?.DisplayWidth ?? 1920;
        return (width, height);
    }

    /// <summary>The screen on show now: each of its sections with its caption, and the end line.</summary>
    private void ApplySlideStyles()
    {
        if (Diagnostics.PerfProbe.Active)
        {
            Diagnostics.PerfProbe.Restyle(() => ApplySlideStylesCore());
        }
        else
        {
            ApplySlideStylesCore();
        }
    }

    private void ApplySlideStylesCore()
    {
        var profile = _profile ?? new DisplayProfile();
        var family = ProjectionFonts.Resolve(profile.FontFamily);

        EndOfShowText.Text = _viewModel?.EndSlideText ?? Strings.EndOfShow;
        EndOfShowText.FontFamily = family;

        ContentPanel.Children.Clear();
        var screen = _viewModel?.CurrentScreen ?? [];
        for (var i = 0; i < screen.Count; i++)
        {
            var section = BuildSection(screen[i], profile, family);
            if (i > 0)
            {
                section.Margin = new Thickness(0, _fit.FontSize * LyricsFitter.SectionGap, 0, 0);
            }

            ContentPanel.Children.Add(section);
        }

        // The hymn's box: the same top-left corner on every slide (see HymnBox).
        ContentPanel.Width = _box.Width > 0 ? _box.Width : double.NaN;
        ContentPanel.Height = _box.Height > 0 ? _box.Height : double.NaN;
    }

    /// <summary>One section: its caption on its own line when it has one there, then its lyrics.</summary>
    private Control BuildSection(Verse verse, DisplayProfile profile, FontFamily family)
    {
        var (kind, caption) = CaptionOf(verse.Label, verse.VerseNumber, verse.IsContinuation, profile);
        var inline = kind == CaptionKind.StanzaNumber && NumberInline(profile);
        var alignment = ParseTextAlignment(profile.TextAlignment);
        var weight = ParseFontWeight(profile.FontWeight);
        var numberBrush = Brush(string.IsNullOrEmpty(profile.VerseNumberColor) ? profile.TextColor : profile.VerseNumberColor);
        var isRefrain = verse.Label?.StartsWith(Strings.RefrainLabel, StringComparison.OrdinalIgnoreCase) == true
                        || verse.Label?.StartsWith("Refren", StringComparison.OrdinalIgnoreCase) == true;

        var lyrics = new TextBlock
        {
            FontFamily = family,
            FontWeight = weight,
            FontSize = _fit.FontSize,
            LineHeight = profile.LineHeight * _fit.FontSize,
            LetterSpacing = profile.LetterSpacing,
            TextAlignment = alignment,
            TextWrapping = _fit.Wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
            MaxWidth = _fit.Wrap ? _safeWidth : double.PositiveInfinity,
            Foreground = Brush(profile.TextColor),
        };

        // The stanza number as a coloured run at the start of the first line - unless the
        // layout hangs, where it sits in the gutter instead.
        if (inline && caption is not null && !Hanging(profile))
        {
            lyrics.Inlines = [
                new Run(caption)
                {
                    Foreground = numberBrush,
                    FontWeight = profile.VerseNumberStyle == "InlineBold" ? FontWeight.Bold : weight,
                },
                new Run(" " + verse.Content),
            ];
        }
        else
        {
            lyrics.Text = verse.Content;
        }

        var body = new Border { Child = lyrics, CornerRadius = new CornerRadius(8) };
        ApplyChorusFormatting(profile, isRefrain, body, lyrics);

        if (Hanging(profile))
        {
            return BuildHangingSection(kind, caption, profile, family, numberBrush, lyrics, body);
        }

        var section = new StackPanel
        {
            HorizontalAlignment = alignment switch
            {
                TextAlignment.Center => HorizontalAlignment.Center,
                TextAlignment.Right => HorizontalAlignment.Right,
                _ => HorizontalAlignment.Left,
            },
        };

        if (caption is not null && !inline)
        {
            section.Children.Add(BuildCaption(kind, caption, profile, family, numberBrush, alignment));
        }

        section.Children.Add(body);
        return section;
    }

    /// <summary>
    /// Gutter + lyrics column: a stanza's number in the gutter beside its first line; a
    /// label ("Refren:", "(continuare – 1)") on its own line starting in the gutter, its
    /// lyrics below in the column.
    /// </summary>
    private Control BuildHangingSection(CaptionKind kind, string? caption, DisplayProfile profile,
        FontFamily family, IBrush numberBrush, TextBlock lyrics, Border body)
    {
        var measurer = new AvaloniaTextMeasurer(new Typeface(family, FontStyle.Normal, ParseFontWeight(profile.FontWeight)), profile.LetterSpacing);
        var gutter = measurer.Width(GutterText(), _fit.FontSize);

        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions($"{gutter.ToString(System.Globalization.CultureInfo.InvariantCulture)},Auto"),
            HorizontalAlignment = HorizontalAlignment.Left,
        };

        if (kind == CaptionKind.StanzaNumber && caption is not null)
        {
            grid.RowDefinitions = new RowDefinitions("Auto");
            var number = new TextBlock
            {
                Text = caption,
                FontFamily = family,
                FontSize = _fit.FontSize,
                LineHeight = profile.LineHeight * _fit.FontSize,
                Foreground = numberBrush,
                FontWeight = profile.VerseNumberStyle == "InlineBold" ? FontWeight.Bold : ParseFontWeight(profile.FontWeight),
            };
            grid.Children.Add(number);
            Grid.SetColumn(body, 1);
            grid.Children.Add(body);
            return grid;
        }

        grid.RowDefinitions = new RowDefinitions("Auto,Auto");
        if (caption is not null)
        {
            var label = BuildCaption(kind, caption, profile, family, numberBrush, TextAlignment.Left);
            Grid.SetColumnSpan(label, 2);
            grid.Children.Add(label);
        }

        Grid.SetRow(body, 1);
        Grid.SetColumn(body, 1);
        grid.Children.Add(body);
        return grid;
    }

    private Control BuildCaption(CaptionKind kind, string caption, DisplayProfile profile, FontFamily family, IBrush numberBrush, TextAlignment alignment)
    {
        var size = _fit.FontSize * ScaleOf(kind, profile);
        var gap = _fit.FontSize * 0.35 * Math.Min(1, ScaleOf(kind, profile) * 2);
        var text = new TextBlock
        {
            Text = caption,
            FontFamily = family,
            FontSize = size,
            TextAlignment = alignment,
            Foreground = kind == CaptionKind.Continuation ? Brush(profile.LabelColor) : numberBrush,
            FontWeight = kind == CaptionKind.Label ? ParseFontWeight(profile.FontWeight) : FontWeight.Normal,
            FontStyle = kind == CaptionKind.Label && profile.RefrainLabelItalic ? FontStyle.Italic : FontStyle.Normal,
            Margin = new Thickness(0, 0, 0, gap),
        };

        if (kind != CaptionKind.StanzaNumber)
        {
            return text;
        }

        switch (profile.VerseNumberStyle)
        {
            case "Badge":
                text.Foreground = Brushes.White;
                text.FontWeight = FontWeight.Bold;
                text.Margin = default;
                return new Border
                {
                    Child = text,
                    Background = Brush(profile.AccentColor),
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(size * 0.6, size * 0.2),
                    Margin = new Thickness(0, 0, 0, gap),
                    HorizontalAlignment = HorizontalAlignment.Left,
                };

            case "LargeDecorative":
                text.FontSize = size * 1.6;
                text.FontWeight = FontWeight.Light;
                text.Opacity = 0.6;
                return text;

            case "InlineBold":
                text.FontWeight = FontWeight.Bold;
                return text;

            default:
                return text;
        }
    }

    /// <summary>
    /// The title slide: the hymn number bold in the number colour, then the title - "24."
    /// before it as the decks set it, or on its own line above when the profile says so.
    /// </summary>
    /// <summary>
    /// The title slide: the number in the title colour (the decks' gold), the title itself in the
    /// text colour (white).
    /// </summary>
    private void BuildTitle(DisplayProfile profile, FontFamily family, double safeWidth)
    {
        HymnTitleText.FontFamily = family;
        HymnTitleText.Foreground = Brush(profile.TextColor);
        HymnTitleText.MaxWidth = safeWidth;
        HymnTitleText.Inlines?.Clear();

        var weight = ParseFontWeight(profile.FontWeight);
        var regular = new AvaloniaTextMeasurer(new Typeface(family, FontStyle.Normal, weight));
        var bold = new AvaloniaTextMeasurer(new Typeface(family, FontStyle.Normal, FontWeight.Bold));
        var hymn = _viewModel?.CurrentHymn;
        if (hymn is null)
        {
            var plain = _viewModel?.HymnTitle;
            if (string.IsNullOrWhiteSpace(plain))
            {
                HymnTitleText.Text = plain;
                return;
            }

            var lines = TitleLayout.Lay(null, plain, safeWidth, TitleMaxSize, TitleMinSize, regular, bold);
            HymnTitleText.Text = string.Join('\n', lines.Lines);
            HymnTitleText.FontSize = lines.FontSize;
            HymnTitleText.TextWrapping = lines.Wrap ? TextWrapping.Wrap : TextWrapping.NoWrap;
            return;
        }

        // "24." starts the first line (the decks' way) or, when the profile says so, stands on its own above.
        var number = $"{hymn.Number}.";
        var inline = !profile.TitleNumberSeparateLine;
        var layout = TitleLayout.Lay(inline ? number : null, hymn.Title, safeWidth, TitleMaxSize, TitleMinSize, regular, bold);
        var numberRun = new Run(number) { FontWeight = FontWeight.Bold, Foreground = Brush(profile.TitleColor) };
        var textBrush = Brush(profile.TextColor);
        var inlines = new InlineCollection();
        if (!inline)
        {
            inlines.Add(numberRun);
            inlines.Add(new LineBreak());
        }

        for (var i = 0; i < layout.Lines.Count; i++)
        {
            var line = layout.Lines[i];
            if (i > 0)
            {
                inlines.Add(new LineBreak());
            }
            else if (inline)
            {
                inlines.Add(numberRun);
                line = line[number.Length..];
            }

            inlines.Add(new Run(line) { FontWeight = weight, Foreground = textBrush });
        }

        HymnTitleText.Inlines = inlines;
        HymnTitleText.FontSize = layout.FontSize;
        HymnTitleText.TextWrapping = layout.Wrap ? TextWrapping.Wrap : TextWrapping.NoWrap;
    }

    /// <summary>Refrain styling, per section: the profile decides how a refrain differs from a stanza.</summary>
    private void ApplyChorusFormatting(DisplayProfile profile, bool isRefrain, Border body, TextBlock lyrics)
    {
        var style = isRefrain ? profile.ChorusStyle : "SameAsVerse";
        var pad = _fit.FontSize * 0.4;

        switch (style)
        {
            case "Indented":
                lyrics.Margin = new Thickness(profile.ChorusIndentAmount, 0, 0, 0);
                break;

            case "Italic":
                lyrics.FontStyle = FontStyle.Italic;
                break;

            case "ColoredText":
                lyrics.Foreground = Brush(profile.ChorusTextColor);
                break;

            case "BackgroundHighlight":
                body.Background = Brush(profile.ChorusBackgroundColor);
                body.Padding = new Thickness(pad, pad * 0.6);
                break;

            case "Combined":
                body.Background = Brush(profile.ChorusBackgroundColor);
                body.Padding = new Thickness(pad, pad * 0.6);
                lyrics.Foreground = Brush(profile.ChorusTextColor);
                lyrics.FontStyle = profile.ChorusItalic ? FontStyle.Italic : FontStyle.Normal;
                lyrics.Margin = new Thickness(profile.ChorusIndentAmount, 0, 0, 0);
                break;
        }
    }

    private static IBrush BackgroundBrush(DisplayProfile profile)
    {
        if (profile.TransparentBackground)
        {
            return Brushes.Transparent;
        }

        if (!string.IsNullOrWhiteSpace(profile.BackgroundImagePath) && File.Exists(profile.BackgroundImagePath))
        {
            try
            {
                return new ImageBrush(new Avalonia.Media.Imaging.Bitmap(profile.BackgroundImagePath))
                {
                    Opacity = profile.BackgroundImageOpacity,
                    Stretch = ParseStretchMode(profile.BackgroundImageMode),
                };
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Failed to load background image '{profile.BackgroundImagePath}': {ex.Message}");
            }
        }

        return new SolidColorBrush(Parse(profile.BackgroundColor, Colors.Black)) { Opacity = profile.BackgroundOpacity };
    }

    private static IBrush Brush(string? hex) => new SolidColorBrush(Parse(hex, Colors.White));

    /// <summary>Profiles created before a colour existed hold "" for it.</summary>
    private static Color Parse(string? hex, Color fallback) =>
        !string.IsNullOrWhiteSpace(hex) && Color.TryParse(hex, out var color) ? color : fallback;

    private static FontWeight ParseFontWeight(string? weight) => weight?.ToLowerInvariant() switch
    {
        "light" => FontWeight.Light,
        "medium" => FontWeight.Medium,
        "semibold" => FontWeight.SemiBold,
        "bold" => FontWeight.Bold,
        "black" or "extrabold" => FontWeight.ExtraBold,
        _ => FontWeight.Normal,
    };

    /// <summary>
    /// Shadow or outline under the words (OBS, bright rooms). The outline is drawn as a tight halo of
    /// the outline colour around every glyph; with both on, the outline wins.
    /// </summary>
    private static IEffect? TextEffect(DisplayProfile profile)
    {
        if (profile.EnableTextOutline && profile.OutlineThickness > 0)
        {
            return new DropShadowEffect
            {
                Color = Color.TryParse(profile.OutlineColor, out var c) ? c : Colors.Black,
                BlurRadius = profile.OutlineThickness * 2.5,
                OffsetX = 0,
                OffsetY = 0,
                Opacity = 1,
            };
        }

        if (profile.EnableTextShadow)
        {
            return new DropShadowEffect
            {
                Color = Color.TryParse(profile.ShadowColor, out var c) ? c : Colors.Black,
                BlurRadius = profile.ShadowBlurRadius,
                OffsetX = profile.ShadowOffsetX,
                OffsetY = profile.ShadowOffsetY,
                Opacity = 0.9,
            };
        }

        return null;
    }

    // ------------------------------------------------------------------ transitions between slides

    private bool _transitionPending;
    private bool _hasShownSlide;

    /// <summary>
    /// The profile's transition (Fade, Slide, Dissolve, FadeToBlack) when the slide changes. Several
    /// properties change for one press; the transition runs once, after them.
    /// </summary>
    private void QueueTransition()
    {
        if (!_hasShownSlide)
        {
            _hasShownSlide = true;
            return;
        }

        if (_transitionPending || _profile is not { } profile || string.IsNullOrEmpty(profile.VerseTransition)
            || profile.VerseTransition == "None" || profile.TransitionDuration <= 0)
        {
            return;
        }

        _transitionPending = true;
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            _transitionPending = false;
            _ = PlayTransition(profile.VerseTransition, TimeSpan.FromMilliseconds(Math.Clamp(profile.TransitionDuration, 50, 2000)));
        }, Avalonia.Threading.DispatcherPriority.Render);
    }

    private Task PlayTransition(string kind, TimeSpan duration)
    {
        var from = new KeyFrame { Cue = new Cue(0) };
        var to = new KeyFrame { Cue = new Cue(1) };
        from.Setters.Add(new Setter(OpacityProperty, 0.0));
        to.Setters.Add(new Setter(OpacityProperty, 1.0));
        if (kind == "Slide")
        {
            from.Setters.Add(new Setter(TranslateTransform.XProperty, 60.0));
            to.Setters.Add(new Setter(TranslateTransform.XProperty, 0.0));
        }

        var animation = new Animation
        {
            Duration = duration,
            Easing = new CubicEaseOut(),
            FillMode = FillMode.Forward,
            Children = { from, to },
        };
        return animation.RunAsync(SlideLayer);
    }

    private static TextAlignment ParseTextAlignment(string? alignment) => alignment?.ToLowerInvariant() switch
    {
        "center" => TextAlignment.Center,
        "right" => TextAlignment.Right,
        _ => TextAlignment.Left,
    };

    private static VerticalAlignment ParseVerticalAlignment(string? alignment) => alignment?.ToLowerInvariant() switch
    {
        "top" => VerticalAlignment.Top,
        "bottom" => VerticalAlignment.Bottom,
        _ => VerticalAlignment.Center,
    };

    private static Stretch ParseStretchMode(string? mode) => mode?.ToLowerInvariant() switch
    {
        "fit" => Stretch.Uniform,
        "stretch" => Stretch.Fill,
        "tile" => Stretch.None,
        _ => Stretch.UniformToFill,
    };
}
