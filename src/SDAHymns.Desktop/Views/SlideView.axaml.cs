using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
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
    /// <summary>A title slide's text grows to this, and wraps rather than going below the floor.</summary>
    private const double TitleMaxSize = 120;
    private const double TitleMinOneLine = 72;

    private MainWindowViewModel? _viewModel;
    private DisplayProfile? _profile;
    private FitResult _fit = new(56, false);

    public SlideView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Attach(DataContext as MainWindowViewModel);
    }

    /// <summary>The font size the current hymn's lyrics are drawn at (for tests and the renderer).</summary>
    public double LyricsFontSize => _fit.FontSize;

    private void Attach(MainWindowViewModel? viewModel)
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
            case nameof(MainWindowViewModel.ActiveProfile) when _viewModel?.ActiveProfile is { } profile:
                ApplyProfile(profile);
                break;

            case nameof(MainWindowViewModel.Verses):
            case nameof(MainWindowViewModel.CurrentHymn):
            case nameof(MainWindowViewModel.HymnTitle):
            case nameof(MainWindowViewModel.DisplayWidth):
            case nameof(MainWindowViewModel.DisplayHeight):
                Refit();
                break;

            case nameof(MainWindowViewModel.CurrentVerseLabel):
            case nameof(MainWindowViewModel.CurrentVerseContent):
            case nameof(MainWindowViewModel.ShowVerseContent):
            case nameof(MainWindowViewModel.IsOnEndingSlide):
                if (_profile is { UniformSizePerHymn: false })
                {
                    Refit();
                }
                else
                {
                    ApplySlideStyles();
                }
                break;
        }
    }

    /// <summary>Applies a display profile: colours, fonts, background, margins, then refits.</summary>
    public void ApplyProfile(DisplayProfile profile)
    {
        _profile = profile;

        RootBorder.Background = BackgroundBrush(profile);

        var family = ProjectionFonts.Resolve(profile.FontFamily);
        var weight = ParseFontWeight(profile.FontWeight);

        HymnTitleText.FontFamily = family;
        HymnTitleText.FontWeight = weight;
        HymnTitleText.Foreground = Brush(profile.TitleColor);

        VerseContentText.FontFamily = family;
        VerseContentText.FontWeight = weight;
        VerseContentText.LetterSpacing = profile.LetterSpacing;
        VerseContentText.TextAlignment = ParseTextAlignment(profile.TextAlignment);

        ContentPanel.Margin = new Thickness(profile.MarginLeft, profile.MarginTop, profile.MarginRight, profile.MarginBottom);
        ContentPanel.VerticalAlignment = ParseVerticalAlignment(profile.VerticalAlignment);
        TitleLayer.Margin = ContentPanel.Margin;

        Refit();
    }

    /// <summary>Recomputes the hymn's lyric size and the title's size, then restyles the slide.</summary>
    private void Refit()
    {
        var profile = _profile ?? new DisplayProfile();
        var (canvasWidth, canvasHeight) = CanvasSize();
        var safeWidth = Math.Max(100, canvasWidth - profile.MarginLeft - profile.MarginRight);
        var safeHeight = Math.Max(100, canvasHeight - profile.MarginTop - profile.MarginBottom);
        var family = ProjectionFonts.Resolve(profile.FontFamily);
        var measurer = new AvaloniaTextMeasurer(new Typeface(family, FontStyle.Normal, ParseFontWeight(profile.FontWeight)), profile.LetterSpacing);

        if (!profile.AutoFitText)
        {
            _fit = new FitResult(profile.VerseFontSize, true);
        }
        else
        {
            // One size for the hymn, or - when the profile asks - for the slide on screen.
            IEnumerable<Verse> verses = profile.UniformSizePerHymn || _viewModel?.CurrentVerseContent is null
                ? _viewModel?.Verses ?? []
                : _viewModel.Verses.Where(v => v.Content == _viewModel.CurrentVerseContent).Take(1);
            _fit = LyricsFitter.FitHymn(verses.Select(v => SlideFor(v, profile)), Settings(profile, safeWidth, safeHeight), measurer);
        }

        var title = _viewModel?.HymnTitle;
        if (!string.IsNullOrEmpty(title))
        {
            var titleFit = LyricsFitter.FitTitle(title, safeWidth, TitleMaxSize, TitleMinOneLine,
                new AvaloniaTextMeasurer(new Typeface(family, FontStyle.Normal, ParseFontWeight(profile.FontWeight))));
            HymnTitleText.FontSize = titleFit.FontSize;
            HymnTitleText.MaxWidth = safeWidth;
        }

        VerseContentText.FontSize = _fit.FontSize;
        VerseContentText.LineHeight = profile.LineHeight * _fit.FontSize;
        VerseContentText.TextWrapping = _fit.Wrap ? TextWrapping.Wrap : TextWrapping.NoWrap;
        VerseContentText.MaxWidth = _fit.Wrap ? safeWidth : double.PositiveInfinity;

        ApplySlideStyles();
    }

    private static FitSettings Settings(DisplayProfile profile, double width, double height) =>
        new(width, height,
            LineHeight: profile.LineHeight > 0 ? profile.LineHeight : 1.2,
            MinSize: profile.MinFontSize > 0 ? profile.MinFontSize : 40,
            MaxSize: profile.MaxFontSize > 0 ? profile.MaxFontSize : 150);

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
        return new SlideText(text, verse.Content, inline, ScaleOf(kind, profile));
    }

    private (double Width, double Height) CanvasSize() =>
        _viewModel is null ? (1920, 1080) : (_viewModel.DisplayWidth, _viewModel.DisplayHeight);

    /// <summary>The slide on screen now: its caption, its text, refrain styling, the end line.</summary>
    private void ApplySlideStyles()
    {
        var profile = _profile ?? new DisplayProfile();
        var current = CurrentVerse();
        var (kind, caption) = current is null
            ? (CaptionKind.None, null)
            : CaptionOf(current.Label, current.VerseNumber, current.IsContinuation, profile);
        var inline = kind == CaptionKind.StanzaNumber && NumberInline(profile);
        var family = ProjectionFonts.Resolve(profile.FontFamily);
        var numberBrush = Brush(string.IsNullOrEmpty(profile.VerseNumberColor) ? profile.TextColor : profile.VerseNumberColor);

        EndOfShowText.Text = Strings.EndOfShow;
        EndOfShowText.FontFamily = family;

        // Lyrics, with the stanza number as a coloured run at the start when it is inline.
        VerseContentText.Inlines?.Clear();
        var content = _viewModel?.CurrentVerseContent ?? string.Empty;
        if (inline && caption is not null)
        {
            VerseContentText.Inlines ??= [];
            VerseContentText.Inlines.Add(new Run(caption)
            {
                Foreground = numberBrush,
                FontWeight = profile.VerseNumberStyle == "InlineBold" ? FontWeight.Bold : VerseContentText.FontWeight,
            });
            VerseContentText.Inlines.Add(new Run(" " + content));
        }
        else
        {
            VerseContentText.Text = content;
        }

        // A caption on its own line: "Refren:", "(continuare – 1)", or the number when the
        // profile puts it above.
        VerseLabelText.IsVisible = false;
        VerseLabelBadge.IsVisible = false;
        VerseLabelText.Opacity = 1;
        VerseLabelContainer.IsVisible = caption is not null && !inline;
        var captionSize = _fit.FontSize * ScaleOf(kind, profile);
        VerseLabelContainer.Margin = new Thickness(0, 0, 0, _fit.FontSize * 0.35 * Math.Min(1, ScaleOf(kind, profile) * 2));
        VerseLabelContainer.HorizontalAlignment = VerseContentText.TextAlignment switch
        {
            TextAlignment.Center => HorizontalAlignment.Center,
            TextAlignment.Right => HorizontalAlignment.Right,
            _ => HorizontalAlignment.Left,
        };

        if (kind == CaptionKind.Continuation)
        {
            Caption(VerseLabelText, family, captionSize, Brush(profile.LabelColor), FontWeight.Normal);
        }
        else if (kind == CaptionKind.Label)
        {
            Caption(VerseLabelText, family, captionSize, numberBrush, VerseContentText.FontWeight);
            VerseLabelText.Text = caption;
        }
        else if (kind == CaptionKind.StanzaNumber && !inline)
        {
            switch (profile.VerseNumberStyle)
            {
                case "Badge":
                    VerseLabelBadge.IsVisible = true;
                    VerseLabelBadge.Background = Brush(profile.AccentColor);
                    VerseLabelBadgeText.FontFamily = family;
                    VerseLabelBadgeText.FontSize = captionSize;
                    VerseLabelBadgeText.FontWeight = FontWeight.Bold;
                    break;

                case "LargeDecorative":
                    Caption(VerseLabelText, family, captionSize * 1.6, numberBrush, FontWeight.Light);
                    VerseLabelText.Opacity = 0.6;
                    break;

                default:
                    Caption(VerseLabelText, family, captionSize, numberBrush,
                        profile.VerseNumberStyle == "InlineBold" ? FontWeight.Bold : FontWeight.Normal);
                    break;
            }
        }

        ApplyChorusFormatting(profile, current?.Label);
    }

    private Verse? CurrentVerse() =>
        _viewModel is { Verses.Count: > 0 } vm && vm.ShowVerseContent && vm.CurrentVerseIndex >= 0 && vm.CurrentVerseIndex < vm.Verses.Count
            ? vm.Verses[vm.CurrentVerseIndex]
            : null;

    private static void Caption(TextBlock block, FontFamily family, double size, IBrush brush, FontWeight weight)
    {
        block.IsVisible = true;
        block.FontFamily = family;
        block.FontSize = size;
        block.Foreground = brush;
        block.FontWeight = weight;
    }

    /// <summary>Refrain styling, per slide: the profile decides how a refrain differs from a stanza.</summary>
    private void ApplyChorusFormatting(DisplayProfile profile, string? caption)
    {
        var isRefrain = caption?.Contains("Refren", StringComparison.OrdinalIgnoreCase) == true;
        var style = isRefrain ? profile.ChorusStyle : "SameAsVerse";
        var pad = _fit.FontSize * 0.4;

        ChorusBackground.Background = Brushes.Transparent;
        ChorusBackground.Padding = default;
        VerseContentText.Foreground = Brush(profile.TextColor);
        VerseContentText.FontStyle = FontStyle.Normal;
        VerseContentText.Margin = default;

        switch (style)
        {
            case "Indented":
                VerseContentText.Margin = new Thickness(profile.ChorusIndentAmount, 0, 0, 0);
                break;

            case "Italic":
                VerseContentText.FontStyle = FontStyle.Italic;
                break;

            case "ColoredText":
                VerseContentText.Foreground = Brush(profile.ChorusTextColor);
                break;

            case "BackgroundHighlight":
                ChorusBackground.Background = Brush(profile.ChorusBackgroundColor);
                ChorusBackground.Padding = new Thickness(pad, pad * 0.6);
                break;

            case "Combined":
                ChorusBackground.Background = Brush(profile.ChorusBackgroundColor);
                ChorusBackground.Padding = new Thickness(pad, pad * 0.6);
                VerseContentText.Foreground = Brush(profile.ChorusTextColor);
                VerseContentText.FontStyle = profile.ChorusItalic ? FontStyle.Italic : FontStyle.Normal;
                VerseContentText.Margin = new Thickness(profile.ChorusIndentAmount, 0, 0, 0);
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
        "bold" => FontWeight.Bold,
        "semibold" => FontWeight.SemiBold,
        _ => FontWeight.Normal,
    };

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
