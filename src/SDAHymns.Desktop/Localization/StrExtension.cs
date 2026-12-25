using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Avalonia.Markup.Xaml;

namespace SDAHymns.Desktop.Localization;

/// <summary>
/// <c>{l:Str remote.show}</c> in XAML: the string for a key in the UI language. It is a binding,
/// so switching the language in Setări changes every label at once, without a restart.
/// </summary>
public sealed class StrExtension : MarkupExtension
{
    public StrExtension()
    {
    }

    public StrExtension(string key) => Key = key;

    public string Key { get; set; } = "";

    // The binding finds Version by name: the setup program is trimmed, and without this its labels were empty (D38).
    [DynamicDependency(DynamicallyAccessedMemberTypes.PublicProperties, typeof(LanguageSource))]
    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "The one property it reads is kept above.")]
    public override object ProvideValue(IServiceProvider serviceProvider) =>
        new Binding(nameof(LanguageSource.Version))
        {
            Source = LanguageSource.Instance,
            Mode = BindingMode.OneWay,
            Converter = KeyToString.Instance,
            ConverterParameter = Key,
        };

    private sealed class KeyToString : IValueConverter
    {
        public static readonly KeyToString Instance = new();

        public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
            Strings.Get(parameter as string ?? "");

        public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }
}

/// <summary>Changes when the UI language does; every <see cref="StrExtension"/> binding listens to it.</summary>
public sealed class LanguageSource : INotifyPropertyChanged
{
    public static readonly LanguageSource Instance = new();

    public int Version { get; private set; }

    public event PropertyChangedEventHandler? PropertyChanged;

    internal void Bump()
    {
        Version++;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Version)));
    }
}
