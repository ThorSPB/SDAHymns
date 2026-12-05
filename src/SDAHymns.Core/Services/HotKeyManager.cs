using System.Text.Json;

namespace SDAHymns.Core.Services;

public class HotKeyManager : IHotKeyManager
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private readonly Dictionary<string, KeyGesture> _hotKeys = new();
    private readonly Dictionary<string, Action> _actions = new();
    private readonly Dictionary<string, ShortcutInfo> _shortcutInfo = new();
    private readonly string _defaultConfigPath;

    public HotKeyManager()
    {
        // Beside the user's database (honours SDAHYMNS_DATA, so a test run never touches real data).
        var appDataPath = Data.UserDatabase.DefaultDirectory();
        Directory.CreateDirectory(appDataPath);
        _defaultConfigPath = Path.Combine(appDataPath, "keyboard-shortcuts.json");

        RegisterDefaultHotKeys();
    }

    /// <summary>
    /// The design's table (SPEC §9, Setări › Scurtături): one table for the remote and the main
    /// window. Categories are the groups the settings page shows: "presentation" and "windows"
    /// act in both windows, "remote" only in the remote, "library" only in the main window.
    /// The display names are English; the app shows its own localised labels.
    /// </summary>
    private void RegisterDefaultHotKeys()
    {
        // The live show: both windows.
        Register("NextVerse", "Next slide", "presentation", "Space", "", "Next slide");
        Register("NextVerseArrow", "Next slide (arrow)", "presentation", "Right", "", "Next slide");
        Register("NextVersePage", "Next slide (Page Down)", "presentation", "PageDown", "", "Next slide");
        Register("PreviousVerse", "Previous slide", "presentation", "Space", "Shift", "Previous slide");
        Register("PreviousVerseArrow", "Previous slide (arrow)", "presentation", "Left", "", "Previous slide");
        Register("PreviousVersePage", "Previous slide (Page Up)", "presentation", "PageUp", "", "Previous slide");
        Register("FirstVerse", "First slide", "presentation", "Home", "", "Jump to the first slide");
        Register("LastVerse", "Last slide", "presentation", "End", "", "Jump to the last slide");
        Register("BlankDisplay", "Blank / unblank", "presentation", "B", "", "Black screen; again brings the slide back");
        Register("CloseDisplay", "Close the display", "presentation", "Escape", "", "Close the display window");
        Register("ShowHymn", "Show the typed hymn", "presentation", "Enter", "", "Show the typed or selected hymn now");
        Register("NextQueued", "Next hymn in the queue", "presentation", "N", "", "Start the next queued hymn now");
        Register("AddToQueue", "Add to queue", "presentation", "Enter", "Ctrl", "Add the typed or selected hymn to the queue");

        // The remote's field.
        Register("FocusField", "Go to the field", "remote", "F", "Ctrl", "Put the keyboard in the remote's field");
        Register("CollapseRemote", "Collapse to bar", "remote", "Down", "Ctrl", "Collapse the remote to its bar");
        Register("ToggleQueue", "Open / close the queue", "remote", "Q", "", "Open or close the remote's queue");

        // The main window's library.
        Register("FocusSearch", "Search", "library", "F", "Ctrl", "Focus the search box");
        Register("ToggleFavorite", "Favourite", "library", "D", "Ctrl", "Mark the hymn as a favourite");
        Register("LoadRecent1", "Preview recent hymn 1", "library", "D1", "Ctrl", "Preview the first recent hymn");
        Register("LoadRecent2", "Preview recent hymn 2", "library", "D2", "Ctrl", "Preview the second recent hymn");
        Register("LoadRecent3", "Preview recent hymn 3", "library", "D3", "Ctrl", "Preview the third recent hymn");
        Register("LoadRecent4", "Preview recent hymn 4", "library", "D4", "Ctrl", "Preview the fourth recent hymn");
        Register("LoadRecent5", "Preview recent hymn 5", "library", "D5", "Ctrl", "Preview the fifth recent hymn");
        Register("BookPicker", "Book picker", "library", "B", "Ctrl", "Choose the hymn book");
        Register("ShowHistory", "History", "library", "H", "Ctrl", "Show the hymns put on screen");

        // Windows: both.
        Register("ToggleDisplay", "Open / close the display", "windows", "F5", "", "Open or close the display window");
        Register("SwitchWindow", "Remote / app", "windows", "M", "Ctrl", "Switch between the remote and the app");
        Register("OpenSettings", "Settings", "windows", "OemComma", "Ctrl", "Open the settings");
        Register("ShowHelpOverlay", "Keyboard shortcuts", "windows", "F1", "", "Show the keyboard shortcuts");
        Register("QuitApp", "Quit", "windows", "Q", "Ctrl", "Close the application");
    }

    private void Register(string action, string displayName, string category, string key, string modifiers, string? description = null)
    {
        var gesture = new KeyGesture(key, modifiers);
        _hotKeys[action] = gesture;
        _shortcutInfo[action] = new ShortcutInfo(action, displayName, category, gesture, description);
    }

    public void RegisterHotKey(string action, KeyGesture gesture)
    {
        _hotKeys[action] = gesture;
    }

    public void UnregisterHotKey(string action)
    {
        _hotKeys.Remove(action);
    }

    public void RegisterAction(string actionName, Action callback)
    {
        _actions[actionName] = callback;
    }

    public void UnregisterAction(string actionName)
    {
        _actions.Remove(actionName);
    }

    public bool HandleKeyPress(string key, string modifiers)
    {
        // Find matching action
        var action = _hotKeys.FirstOrDefault(kvp =>
            kvp.Value.Key.Equals(key, StringComparison.OrdinalIgnoreCase) &&
            kvp.Value.Modifiers.Equals(modifiers, StringComparison.OrdinalIgnoreCase)
        ).Key;

        if (!string.IsNullOrEmpty(action) && _actions.TryGetValue(action, out var callback))
        {
            try
            {
                callback?.Invoke();
                return true; // Handled
            }
            catch (Exception ex)
            {
                // Log error but don't crash
                Console.WriteLine($"Error executing hotkey action '{action}': {ex.Message}");
                return false;
            }
        }

        return false; // Not handled
    }

    public Dictionary<string, KeyGesture> GetAllHotKeys()
    {
        return new Dictionary<string, KeyGesture>(_hotKeys);
    }

    public List<ShortcutInfo> GetShortcutsByCategory(string category)
    {
        return _shortcutInfo.Values
            .Where(s => s.Category.Equals(category, StringComparison.OrdinalIgnoreCase))
            .OrderBy(s => s.DisplayName)
            .ToList();
    }

    public List<string> GetAllCategories()
    {
        return _shortcutInfo.Values
            .Select(s => s.Category)
            .Distinct()
            .OrderBy(c => c)
            .ToList();
    }

    public void LoadCustomBindings(string? filePath = null)
    {
        var path = filePath ?? _defaultConfigPath;

        if (!File.Exists(path))
            return;

        try
        {
            var json = File.ReadAllText(path);
            var customBindings = JsonSerializer.Deserialize<Dictionary<string, string>>(json);

            if (customBindings == null)
                return;

            foreach (var (action, gestureString) in customBindings)
            {
                if (_hotKeys.ContainsKey(action))
                {
                    try
                    {
                        var gesture = KeyGesture.Parse(gestureString);
                        _hotKeys[action] = gesture;

                        // Update shortcut info if it exists
                        if (_shortcutInfo.TryGetValue(action, out var info))
                        {
                            _shortcutInfo[action] = info with { Gesture = gesture };
                        }
                    }
                    catch
                    {
                        // Invalid gesture, skip
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Error loading custom shortcuts: {ex.Message}");
        }
    }

    public void SaveCustomBindings(string? filePath = null)
    {
        var path = filePath ?? _defaultConfigPath;

        try
        {
            var bindings = _hotKeys.ToDictionary(
                kvp => kvp.Key,
                kvp => kvp.Value.ToString()
            );

            var json = JsonSerializer.Serialize(bindings, JsonOptions);

            File.WriteAllText(path, json);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Error saving custom shortcuts: {ex.Message}");
        }
    }

    public void ResetToDefaults()
    {
        _hotKeys.Clear();
        _shortcutInfo.Clear();
        RegisterDefaultHotKeys();
    }

    public bool HasConflict(KeyGesture gesture, out string? conflictingAction)
    {
        conflictingAction = _hotKeys.FirstOrDefault(kvp =>
            kvp.Value.Key.Equals(gesture.Key, StringComparison.OrdinalIgnoreCase) &&
            kvp.Value.Modifiers.Equals(gesture.Modifiers, StringComparison.OrdinalIgnoreCase)
        ).Key;

        return !string.IsNullOrEmpty(conflictingAction);
    }
}
