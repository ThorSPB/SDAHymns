using Avalonia.Markup.Xaml;

namespace SDAHymns.Desktop.Localization;

/// <summary>
/// <c>{l:Str remote.show}</c> in XAML: the string for a key in the UI language
/// (Localization/Strings*.resx, generated from the design's string table).
/// </summary>
public sealed class StrExtension : MarkupExtension
{
    public StrExtension()
    {
    }

    public StrExtension(string key) => Key = key;

    public string Key { get; set; } = "";

    public override object ProvideValue(IServiceProvider serviceProvider) => Strings.Get(Key);
}
