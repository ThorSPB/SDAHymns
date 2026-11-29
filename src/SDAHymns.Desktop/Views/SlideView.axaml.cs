using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using SDAHymns.Core.Data.Models;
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
                ApplySlideStyles();
                break;
        }
    }

    /// <summary>Applies a display profile: colours, fonts, background, margins, then refits.</summary>
    public void ApplyProfile(DisplayProfile profile)
    {
        _profile = profile;

        RootBorder.Background = BackgroundBrush(profile);

        var family = new FontFamily(profile.FontFamily);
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

        var typeface = new Typeface(new FontFamily(profile.FontFamily), FontStyle.Normal, ParseFontWeight(profile.FontWeight));
        var measurer = new AvaloniaTextMeasurer(typeface, profile.LetterSpacing);

        var slides = _viewModel?.Verses.Select(v => new SlideText(CaptionFor(v), v.Content)) ?? [];
        _fit = LyricsFitter.FitHymn(slides, Settings(profile, safeWidth, safeHeight), measurer);

        var title = _viewModel?.HymnTitle;
        if (!string.IsNullOrEmpty(title))
        {
            var titleFit = LyricsFitter.FitTitle(title, safeWidth, TitleMaxSize, TitleMinOneLine,
                new AvaloniaTextMeasurer(new Typeface(new FontFamily(profile.FontFamily), FontStyle.Normal, FontWeight.SemiBold)));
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
        new(width, height, LineHeight: profile.LineHeight > 0 ? profile.LineHeight : 1.3);

    /// <summary>What the fitter has to leave room for above a slide's lyrics.</summary>
    private string? CaptionFor(Verse verse)
    {
        if (_profile is { ShowVerseNumbers: false } || _profile?.VerseNumberStyle == "None")
        {
            return null;
        }

        if (!string.IsNullOrEmpty(verse.Label))
        {
            return verse.Label;
        }

        return verse.VerseNumber > 0 && !verse.IsContinuation ? $"{verse.VerseNumber}." : null;
    }

    private (double Width, double Height) CanvasSize() =>
        _viewModel is null ? (1920, 1080) : (_viewModel.DisplayWidth, _viewModel.DisplayHeight);

    /// <summary>Caption and refrain styling for the slide on screen now.</summary>
    private void ApplySlideStyles()
    {
        var profile = _profile ?? new DisplayProfile();
        var captionSize = _fit.FontSize * 0.5;
        var caption = _viewModel?.CurrentVerseLabel;

        VerseLabelText.IsVisible = false;
        VerseLabelBadge.IsVisible = false;
        VerseLabelText.Opacity = 1;
        VerseLabelText.Margin = default;
        VerseLabelContainer.IsVisible = !string.IsNullOrEmpty(caption) && profile.ShowVerseNumbers && profile.VerseNumberStyle != "None";
        VerseLabelContainer.Margin = new Thickness(0, 0, 0, _fit.FontSize * 0.35);
        VerseLabelContainer.Orientation = Orientation.Horizontal;

        var family = new FontFamily(profile.FontFamily);
        var numberColor = Brush(string.IsNullOrEmpty(profile.VerseNumberColor) ? profile.LabelColor : profile.VerseNumberColor);

        switch (profile.VerseNumberStyle)
        {
            case "InlineBold":
                Caption(VerseLabelText, family, captionSize, Brush(profile.AccentColor), FontWeight.Bold);
                break;

            case "Badge":
                VerseLabelBadge.IsVisible = true;
                VerseLabelBadge.Background = Brush(profile.AccentColor);
                VerseLabelBadgeText.FontFamily = family;
                VerseLabelBadgeText.FontSize = captionSize;
                VerseLabelBadgeText.FontWeight = FontWeight.Bold;
                break;

            case "LargeDecorative":
                Caption(VerseLabelText, family, captionSize * 1.6, numberColor, FontWeight.Light);
                VerseLabelText.Opacity = 0.6;
                break;

            case "Superscript":
                Caption(VerseLabelText, family, captionSize * 0.7, numberColor, FontWeight.Normal);
                break;

            default:   // InlinePlain, and profiles saved before the style existed
                Caption(VerseLabelText, family, captionSize, numberColor, FontWeight.Normal);
                break;
        }

        ApplyChorusFormatting(profile, caption);
    }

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
