using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using SDAHymns.Desktop.Localization;
using SDAHymns.Desktop.Rendering;
using SDAHymns.Desktop.ViewModels;
using SDAHymns.Desktop.ViewModels.Settings;

namespace SDAHymns.Desktop.Views.Settings;

/// <summary>
/// Setări › Profiluri de afișare. The view's part: the three columns narrow on a small window,
/// the preview keeps its format, the fitter's numbers are read from the drawn preview, Ctrl S
/// saves, and the file pickers (import, export, background image).
/// </summary>
public partial class ProfilesPage : UserControl
{
    private ProfilesViewModel? _vm;
    private TopLevel? _top;

    public ProfilesPage()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Attach(DataContext as ProfilesViewModel);
        AttachedToVisualTree += async (_, _) =>
        {
            if (_vm is null)
            {
                Attach(DataContext as ProfilesViewModel);
            }

            _top = TopLevel.GetTopLevel(this);
            _top?.AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
            if (_vm is { } vm)
            {
                if (vm.Fonts.Count <= 3)
                {
                    vm.AddFonts(FontManager.Current.SystemFonts.Select(f => f.Name));
                }

                await vm.LoadAsync();
            }
        };
        DetachedFromVisualTree += (_, _) =>
        {
            _top?.RemoveHandler(KeyDownEvent, OnKeyDown);
            _top = null;
            // The editor's model lives as long as the app: a page no longer shown lets go of it, or the
            // page, its previews and its window are never freed (D25).
            Attach(null);
        };
        Root.SizeChanged += (_, _) => Lay();
        PreviewColumn.SizeChanged += (_, _) => SizePreview();
    }

    private void Attach(ProfilesViewModel? vm)
    {
        if (_vm is not null)
        {
            _vm.PropertyChanged -= OnViewModelChanged;
        }

        _vm = vm;
        if (_vm is not null)
        {
            _vm.PropertyChanged += OnViewModelChanged;
        }
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ProfilesViewModel.PreviewFourByThree) or "")
        {
            SizePreview();
        }

        if (e.PropertyName is nameof(ProfilesViewModel.Preview) or "")
        {
            ScheduleFit();
        }
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.S && e.KeyModifiers == KeyModifiers.Control && IsEffectivelyVisible && _vm is { CanSave: true } vm)
        {
            e.Handled = true;
            vm.SaveCommand.Execute(null);
        }
    }

    /// <summary>At the minimum window the list and the editor give the preview room.</summary>
    private void Lay()
    {
        var narrow = Root.Bounds.Width < 1000;
        Root.Classes.Set("narrow", narrow);
        Root.ColumnDefinitions[0].Width = new GridLength(narrow ? 200 : 248);
        Root.ColumnDefinitions[1].Width = new GridLength(narrow ? 364 : 412);
    }

    /// <summary>16:9 fills the column; 4:3 keeps the same height, as a projector would.</summary>
    private void SizePreview()
    {
        var width = PreviewColumn.Bounds.Width;
        if (width <= 0 || _vm is null)
        {
            return;
        }

        var height = Math.Round(width * 9 / 16);
        Frame.Height = height;
        Frame.Width = _vm.PreviewFourByThree ? Math.Round(height * 4 / 3) : width;
    }

    private bool _fitPending;

    private void ScheduleFit()
    {
        if (_fitPending)
        {
            return;
        }

        _fitPending = true;
        Dispatcher.UIThread.Post(() =>
        {
            _fitPending = false;
            UpdateFit();
        }, DispatcherPriority.Background);
    }

    /// <summary>
    /// POTRIVIRE: the size the preview was drawn at, its lines and how much of the safe area's
    /// width the longest one takes (the numbers SPEC §8 quotes).
    /// </summary>
    private void UpdateFit()
    {
        if (_vm is not { Preview: { } preview } vm)
        {
            return;
        }

        var profile = preview.ActiveProfile ?? new Core.Data.Models.DisplayProfile();
        var hymn = vm.Sample?.Hymn;
        string line;
        string help;
        if (preview.ShowTitleSlide && PreviewSlide.FindControl<TextBlock>("HymnTitleText") is { } title)
        {
            var lines = title.TextLayout?.TextLines.Count ?? 1;
            line = Strings.Format("profiles.fitTitle", ("s", Math.Round(title.FontSize)), ("l", lines));
            help = Strings.Get("profiles.fitTitleHelp");
        }
        else if (preview.IsOnEndingSlide)
        {
            line = Strings.Get("profiles.fitEnd");
            help = "";
        }
        else if (preview.ShowVerseContent)
        {
            var size = PreviewSlide.LyricsFontSize;
            var measurer = new AvaloniaTextMeasurer(new Typeface(ProjectionFonts.Resolve(profile.FontFamily), FontStyle.Normal,
                (FontWeight)WeightOf.Instance.Convert(profile.FontWeight, typeof(FontWeight), null, System.Globalization.CultureInfo.InvariantCulture)!),
                profile.LetterSpacing);
            var safe = Math.Max(1, preview.DisplayWidth - profile.MarginLeft - profile.MarginRight);
            var hanging = !profile.VerseNumberSeparateLine && profile.TextAlignment == "Left" && profile.ShowVerseNumbers;
            var gutter = hanging ? measurer.Width($"{preview.Verses.Where(v => v.VerseNumber > 0).Select(v => v.VerseNumber).DefaultIfEmpty(1).Max()}. ", size) : 0;
            var bodyLines = preview.CurrentScreen.SelectMany(s => s.Content.Split('\n')).Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
            var widest = bodyLines.Count == 0 ? 0 : bodyLines.Max(l => measurer.Width(l, size)) + gutter;
            line = Strings.Format("profiles.fitLyrics", ("s", Math.Round(size)), ("l", bodyLines.Count),
                ("w", Math.Min(100, Math.Round(widest * 100 / safe))));
            help = TextSize.UniformFor(profile)
                ? Strings.Format("profiles.fitHymn", ("n", hymn?.Number), ("k", vm.ScreenCount))
                : Strings.Format("profiles.fitSlide", ("n", hymn?.Number));
        }
        else
        {
            return;
        }

        vm.FitLine = line;
        vm.FitHelp = help;
    }

    // ------------------------------------------------------------------ files

    private static readonly FilePickerFileType JsonFiles = new("JSON") { Patterns = ["*.json"], MimeTypes = ["application/json"] };

    private static readonly FilePickerFileType Images = new("Images") { Patterns = ["*.png", "*.jpg", "*.jpeg", "*.bmp", "*.webp"] };

    private IStorageProvider? Storage => TopLevel.GetTopLevel(this)?.StorageProvider;

    private async void Import_Click(object? sender, RoutedEventArgs e)
    {
        if (Storage is not { CanOpen: true } storage || _vm is not { } vm)
        {
            return;
        }

        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Strings.Get("profiles.import"),
            AllowMultiple = false,
            FileTypeFilter = [JsonFiles],
        });
        if (files.Count == 0)
        {
            return;
        }

        await using var stream = await files[0].OpenReadAsync();
        using var reader = new StreamReader(stream);
        await vm.ImportAsync(await reader.ReadToEndAsync());
    }

    private async void Export_Click(object? sender, RoutedEventArgs e)
    {
        if (Storage is not { CanSave: true } storage || _vm is not { } vm || await vm.ExportAsync() is not { } json)
        {
            return;
        }

        var file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = Strings.Get("profiles.export"),
            SuggestedFileName = vm.ExportFileName,
            DefaultExtension = "json",
            FileTypeChoices = [JsonFiles],
        });
        if (file is null)
        {
            return;
        }

        await using (var stream = await file.OpenWriteAsync())
        await using (var writer = new StreamWriter(stream))
        {
            await writer.WriteAsync(json);
        }

        vm.Exported(file.TryGetLocalPath() ?? file.Name);
    }

    private async void ChooseImage_Click(object? sender, RoutedEventArgs e)
    {
        if (Storage is not { CanOpen: true } storage || _vm is not { } vm)
        {
            return;
        }

        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Strings.Get("profiles.bg.choose"),
            AllowMultiple = false,
            FileTypeFilter = [Images],
        });
        if (files.Count > 0 && files[0].TryGetLocalPath() is { } path)
        {
            vm.ImagePath = path;
        }
    }
}
