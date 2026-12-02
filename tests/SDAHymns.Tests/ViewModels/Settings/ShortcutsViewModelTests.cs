using FluentAssertions;
using SDAHymns.Core.Services;
using SDAHymns.Desktop.Localization;
using SDAHymns.Desktop.ViewModels.Settings;
using SDAHymns.Desktop.Views.Settings;

namespace SDAHymns.Tests.ViewModels.Settings;

/// <summary>
/// Setări › Scurtături (design board 08): one table for both windows; a key press on a waiting
/// line assigns it; a clash in a shared window is offered as a swap; every change is saved.
/// </summary>
public sealed class ShortcutsViewModelTests : IDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"sdahymns-keys-{Guid.NewGuid()}.json");
    private readonly HotKeyManager _manager = new();
    private readonly TempKeys _keys;

    public ShortcutsViewModelTests()
    {
        Strings.Use("ro");
        _keys = new TempKeys(_manager, _file);
    }

    public void Dispose()
    {
        if (File.Exists(_file))
        {
            File.Delete(_file);
        }
    }

    private Dictionary<string, string> Saved() =>
        System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(_file))!;

    private ShortcutLine Line(ShortcutsViewModel vm, string labelKey) =>
        vm.Groups.SelectMany(g => g.Lines).First(l => l.Row.LabelKey == labelKey);

    [Fact]
    public void The_table_has_the_designs_groups_and_keys()
    {
        using var vm = new ShortcutsViewModel(_keys);

        vm.Groups.Select(g => g.Id).Should().Equal("presentation", "remote", "library", "windows");
        Line(vm, "keys.next").Chips.Select(c => c.Text).Should().Equal("Space", "", "PgDn");
        Line(vm, "keys.next").Chips[1].Icon.Should().Be("Icon.ArrowRight");
        Line(vm, "keys.prev").Chips[0].Text.Should().Be("Shift Space");
        Line(vm, "keys.addQueue").Chips.Single().Text.Should().Be("Ctrl+Enter");
        Line(vm, "keys.collapse").Chips.Single().Text.Should().Be("Ctrl");
        Line(vm, "keys.collapse").Chips.Single().Icon.Should().Be("Icon.ArrowDown");
        Line(vm, "keys.settings").Chips.Single().Text.Should().Be("Ctrl ,");
        Line(vm, "keys.recent").IsEditable.Should().BeFalse();
        Line(vm, "keys.recent").Chips.Single().Text.Should().Be("Ctrl 1–5");
    }

    [Fact]
    public void A_free_key_is_assigned_and_saved()
    {
        using var vm = new ShortcutsViewModel(_keys);

        vm.CaptureCommand.Execute(Line(vm, "keys.fav"));
        vm.IsCapturing.Should().BeTrue();
        vm.Press("G", "Ctrl").Should().BeTrue();

        vm.IsCapturing.Should().BeFalse();
        _manager.GetAllHotKeys()["ToggleFavorite"].Should().Be(new KeyGesture("G", "Ctrl"));
        Line(vm, "keys.fav").Chips.Single().Text.Should().Be("Ctrl G");
        Saved()["ToggleFavorite"].Should().Be("Ctrl+G");
    }

    [Fact]
    public void A_clash_in_the_same_window_is_offered_as_a_swap()
    {
        using var vm = new ShortcutsViewModel(_keys);

        vm.CaptureCommand.Execute(Line(vm, "keys.fav"));
        vm.Press("B", "Ctrl");

        vm.Library.Conflict.Should().NotBeNull();
        vm.Library.Conflict!.Other.Should().Be("BookPicker");
        vm.Library.Conflict.Message.Should().Be(Strings.Format("settings.keys.conflictOf", ("keys", "Ctrl+B"), ("action", Strings.Get("keys.book"))));
        _manager.GetAllHotKeys()["ToggleFavorite"].Key.Should().Be("D", "nothing changes before Schimbă");

        vm.SwapCommand.Execute(vm.Library);

        _manager.GetAllHotKeys()["ToggleFavorite"].Should().Be(new KeyGesture("B", "Ctrl"));
        _manager.GetAllHotKeys()["BookPicker"].Should().Be(new KeyGesture("D", "Ctrl"));
        vm.Library.HasConflict.Should().BeFalse();
    }

    [Fact]
    public void The_remote_and_the_app_may_share_keys_they_never_both_see()
    {
        using var vm = new ShortcutsViewModel(_keys);

        // Ctrl+Down collapses the remote; the main window's search can have it too.
        vm.CaptureCommand.Execute(Line(vm, "keys.search"));
        vm.Press("Down", "Ctrl");

        vm.Library.HasConflict.Should().BeFalse();
        _manager.GetAllHotKeys()["FocusSearch"].Should().Be(new KeyGesture("Down", "Ctrl"));
        ShortcutKeys.Action(_keys, new KeyGesture("Down", "Ctrl"), ShortcutScope.Remote).Should().Be("CollapseRemote");
        ShortcutKeys.Action(_keys, new KeyGesture("Down", "Ctrl"), ShortcutScope.App).Should().Be("FocusSearch");
    }

    [Fact]
    public void A_bare_digit_is_refused_because_digits_type_the_number()
    {
        using var vm = new ShortcutsViewModel(_keys);

        vm.CaptureCommand.Execute(Line(vm, "keys.blank"));
        vm.Press("D5", "");

        vm.Presentation.Conflict!.CanSwap.Should().BeFalse();
        vm.IsCapturing.Should().BeTrue("the line still waits for a usable key");
        _manager.GetAllHotKeys()["BlankDisplay"].Key.Should().Be("B");
    }

    [Fact]
    public void A_chip_of_a_multi_key_line_changes_only_its_own_action()
    {
        using var vm = new ShortcutsViewModel(_keys);
        var next = Line(vm, "keys.next");

        vm.CaptureCommand.Execute(next.Chips[2]);
        vm.Press("Next", "");   // Avalonia's other name for PageDown: unchanged, nothing to do
        vm.CaptureCommand.Execute(next.Chips[2]);
        vm.Press("J", "");

        _manager.GetAllHotKeys()["NextVersePage"].Key.Should().Be("J");
        _manager.GetAllHotKeys()["NextVerse"].Key.Should().Be("Space");
        _manager.GetAllHotKeys()["NextVerseArrow"].Key.Should().Be("Right");
    }

    [Fact]
    public void Reset_brings_back_the_defaults_and_saves_them()
    {
        using var vm = new ShortcutsViewModel(_keys);
        vm.CaptureCommand.Execute(Line(vm, "keys.fav"));
        vm.Press("G", "Ctrl");

        vm.ResetDefaultsCommand.Execute(null);

        _manager.GetAllHotKeys()["ToggleFavorite"].Should().Be(new KeyGesture("D", "Ctrl"));
        Saved()["ToggleFavorite"].Should().Be("Ctrl+D");
    }

    [Fact]
    public void The_filter_forgives_case_and_diacritics()
    {
        using var vm = new ShortcutsViewModel(_keys);

        vm.Filter = "INCHIDE";

        Line(vm, "keys.close").IsVisible.Should().BeTrue();
        Line(vm, "keys.next").IsVisible.Should().BeFalse();
        Line(vm, "keys.queueToggle").IsVisible.Should().BeTrue("Deschide / închide coada");
        Line(vm, "keys.collapse").IsVisible.Should().BeFalse();
        vm.Windows.IsVisible.Should().BeTrue("Deschide / închide ecranul");
        vm.Library.IsVisible.Should().BeFalse();
    }

    [Fact]
    public void Saved_bindings_come_back_on_the_next_start()
    {
        using (var vm = new ShortcutsViewModel(_keys))
        {
            vm.CaptureCommand.Execute(Line(vm, "keys.fav"));
            vm.Press("G", "Ctrl");
        }

        var again = new HotKeyManager();
        again.LoadCustomBindings(_file);

        again.GetAllHotKeys()["ToggleFavorite"].Should().Be(new KeyGesture("G", "Ctrl"));
    }

    /// <summary>The real manager, saving to a scratch file instead of the user's.</summary>
    private sealed class TempKeys(HotKeyManager inner, string file) : IHotKeyManager
    {
        public void RegisterHotKey(string action, KeyGesture gesture) => inner.RegisterHotKey(action, gesture);

        public void UnregisterHotKey(string action) => inner.UnregisterHotKey(action);

        public void RegisterAction(string actionName, Action callback) => inner.RegisterAction(actionName, callback);

        public void UnregisterAction(string actionName) => inner.UnregisterAction(actionName);

        public bool HandleKeyPress(string key, string modifiers) => inner.HandleKeyPress(key, modifiers);

        public Dictionary<string, KeyGesture> GetAllHotKeys() => inner.GetAllHotKeys();

        public List<ShortcutInfo> GetShortcutsByCategory(string category) => inner.GetShortcutsByCategory(category);

        public List<string> GetAllCategories() => inner.GetAllCategories();

        public void LoadCustomBindings(string? filePath = null) => inner.LoadCustomBindings(filePath ?? file);

        public void SaveCustomBindings(string? filePath = null) => inner.SaveCustomBindings(filePath ?? file);

        public void ResetToDefaults() => inner.ResetToDefaults();

        public bool HasConflict(KeyGesture gesture, out string? conflictingAction) => inner.HasConflict(gesture, out conflictingAction);
    }
}
