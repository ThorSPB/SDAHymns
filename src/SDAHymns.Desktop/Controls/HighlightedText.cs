using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace SDAHymns.Desktop.Controls;

/// <summary>A piece of text, highlighted when a search matched it.</summary>
public sealed record TextPart(string Text, bool IsMatch);

/// <summary>
/// A TextBlock that draws <see cref="Parts"/>, the matched ones in <see cref="MatchBrush"/> and
/// (optionally) bold: why a search result is there, at a glance.
/// </summary>
public sealed class HighlightedText : TextBlock
{
    public static readonly StyledProperty<IReadOnlyList<TextPart>?> PartsProperty =
        AvaloniaProperty.Register<HighlightedText, IReadOnlyList<TextPart>?>(nameof(Parts));

    public static readonly StyledProperty<IBrush?> MatchBrushProperty =
        AvaloniaProperty.Register<HighlightedText, IBrush?>(nameof(MatchBrush));

    public static readonly StyledProperty<bool> BoldMatchesProperty =
        AvaloniaProperty.Register<HighlightedText, bool>(nameof(BoldMatches));

    protected override Type StyleKeyOverride => typeof(TextBlock);

    public IReadOnlyList<TextPart>? Parts
    {
        get => GetValue(PartsProperty);
        set => SetValue(PartsProperty, value);
    }

    public IBrush? MatchBrush
    {
        get => GetValue(MatchBrushProperty);
        set => SetValue(MatchBrushProperty, value);
    }

    public bool BoldMatches
    {
        get => GetValue(BoldMatchesProperty);
        set => SetValue(BoldMatchesProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == PartsProperty || change.Property == MatchBrushProperty || change.Property == BoldMatchesProperty)
        {
            Rebuild();
        }
    }

    private void Rebuild()
    {
        var inlines = new InlineCollection();
        foreach (var part in Parts ?? [])
        {
            var run = new Run(part.Text);
            if (part.IsMatch)
            {
                if (MatchBrush is not null)
                {
                    run.Foreground = MatchBrush;
                }

                if (BoldMatches)
                {
                    run.FontWeight = FontWeight.SemiBold;
                }
            }

            inlines.Add(run);
        }

        Inlines = inlines;
    }
}
