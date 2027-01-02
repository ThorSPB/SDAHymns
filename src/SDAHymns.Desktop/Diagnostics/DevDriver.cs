using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SDAHymns.Desktop.ViewModels;

namespace SDAHymns.Desktop.Diagnostics;

/// <summary>
/// Drives the remote from a script so it can be recorded and checked on a real Windows desktop:
/// animations, hover, dragging. Off unless SDAHYMNS_DRIVE names a script file. Pointer steps move
/// the real cursor (SetCursorPos / mouse_event), so hover and drag go through Windows like a hand's.
/// </summary>
/// <remarks>
/// One step per line: <c>wait 800</c>, <c>mark label</c> (logged with a timestamp, to find it in the
/// video), <c>vm Command [argument]</c> (a remote command, e.g. <c>vm ToggleMenu</c>,
/// <c>vm SetQueueLayout side</c>), <c>type 471</c>, <c>hover Name</c>, <c>click Name</c>,
/// <c>hover-class CLASS N</c>, <c>hover-row N</c>, <c>click-row N</c>, <c>drag-row FROM TO</c>, <c>drag-row-hold FROM TO</c> + <c>release</c>, <c>key alt+down</c> (a real key press), <c>move X Y</c> (window pixels), <c>hits</c> (does a click inside / outside the frame reach the remote), <c>fps MS</c> (frames rendered over the next MS), <c>order</c> (the queue's numbers), <c>slide</c> (where the show is), <c>activate</c> (bring the remote to the front), <c>layout</c> (where the remote's parts are), <c>open-app</c> / <c>app-at X Y</c> (move the main window, screen pixels) / <c>close-app</c> / <c>close-remote</c> / <c>open-remote</c> / <c>windows</c> (the window lifecycle), <c>remote-size normal|compact|bar</c> (as Setări does), <c>click-screen X Y [right]</c> (screen pixels), <c>update downloading 42|ready|restarting|installing|failed|none</c> (a simulated update), <c>settings-page NAME</c>, <c>channel dev|stable</c> (the update channel, D22), <c>projector-window on|off</c> / <c>display-window X Y W H</c> (a windowed projector standing in for a second screen), <c>update-window</c> / <c>update-window-close</c> / <c>update-window-dump</c> (the startup update window over the hidden remote), <c>dump</c> (the window's
/// and the frame's bounds), <c>trace on|off</c> (log every change of those, frame by frame), <c>quit</c>.
/// </remarks>
public static partial class DevDriver
{
    public static string? ScriptPath => Environment.GetEnvironmentVariable("SDAHYMNS_DRIVE");

    private static readonly Stopwatch Clock = Stopwatch.StartNew();

    public static async Task RunAsync(Window window, RemoteWidgetViewModel vm)
    {
        if (ScriptPath is not { } path || !File.Exists(path))
        {
            return;
        }

        var log = Path.ChangeExtension(path, ".log");
        await File.WriteAllTextAsync(log, "");
        _log = log;
        await Log($"the remote opened {(DateTime.Now - Process.GetCurrentProcess().StartTime).TotalMilliseconds:0} ms after the process started");
        foreach (var raw in await File.ReadAllLinesAsync(path))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            await Log(line);
            try
            {
                await StepAsync(window, vm, parts);
            }
            catch (Exception ex)
            {
                await Log($"! {ex.Message}");
            }

            if (parts[0] == "quit")
            {
                return;
            }
        }
    }

    private static async Task StepAsync(Window window, RemoteWidgetViewModel vm, string[] parts)
    {
        switch (parts[0])
        {
            case "wait":
                await Task.Delay(int.Parse(parts[1]));
                break;
            case "mark":
                break;
            case "dump":
                await Log(Bounds(window));
                break;
            case "fps":
                CountFrames(window, int.Parse(parts[1]));
                break;
            case "hits":
                LogHits(window);
                break;
            case "trace":
                Trace(window, parts[1] == "on");
                break;
            case "vm":
                var command = vm.GetType().GetProperty(parts[1] + "Command")?.GetValue(vm) as System.Windows.Input.ICommand;
                var argument = parts.Length > 2 ? parts[2] : null;
                if (command?.CanExecute(argument) == true)
                {
                    command.Execute(argument);
                }

                break;
            case "type":
                vm.Input = parts.Length > 1 ? parts[1] : "";
                break;
            case "hover":
                MoveTo(window, Find(window, parts[1]));
                break;
            case "click":
                MoveTo(window, Find(window, parts[1]));
                await Task.Delay(60);
                Click();
                break;
            case "move":
                MoveCursor(window.PointToScreen(new Point(double.Parse(parts[1]), double.Parse(parts[2]))));
                break;
            case "hover-class":
                MoveTo(window, WithClass(window, parts[1])[int.Parse(parts[2])]);
                break;
            case "hover-gap":
                // the pointer in the gap after the Nth control with the class (between two strip segments)
                {
                    var items = WithClass(window, parts[1]);
                    var n = int.Parse(parts[2]);
                    var left = items[n];
                    var right = items[n + 1];
                    var edge = left.TranslatePoint(new Point(left.Bounds.Width, left.Bounds.Height / 2), window) ?? default;
                    var next = right.TranslatePoint(new Point(0, right.Bounds.Height / 2), window) ?? edge;
                    var gap = new Point((edge.X + next.X) / 2, edge.Y);
                    _ = Log($"gap {next.X - edge.X:0.#} px wide");
                    MoveCursor(window.PointToScreen(gap));
                }

                break;
            case "preview":
                await Log($"preview {(vm.IsPreviewing ? vm.PreviewTag : "-")}; book picker {(vm.IsBookPickerOpen ? "open" : "closed")}; queue {(vm.IsQueueOpen ? (vm.SideQueue ? "beside" : vm.PadQueue ? "in the pad" : "open") : "closed")}");
                break;
            case "scale":
                vm.SetScale(int.Parse(parts[1]));
                break;
            case "compact-single":
                vm.SetCompactSingle(parts[1] == "on");
                break;
            case "panels":
                vm.SetPanelsBeside(parts[1] == "beside");
                break;
                        case "hover-row":
                MoveTo(window, Rows(window)[int.Parse(parts[1])]);
                break;
            case "click-row":
                MoveTo(window, Rows(window)[int.Parse(parts[1])]);
                await Task.Delay(60);
                Click();
                break;
            case "key":
                await PressAsync(parts[1]);
                break;
            case "drag-row":
                await DragRowAsync(window, int.Parse(parts[1]), int.Parse(parts[2]));
                break;
            case "drag-row-hold":
                await DragRowAsync(window, int.Parse(parts[1]), int.Parse(parts[2]), release: false);
                break;
            case "release":
                mouse_event(LeftUp, 0, 0, 0, 0);
                break;
            case "layout":
                await Log(Layout(window));
                break;
            case "open-app":
                if (window is Views.RemoteWidget { Services: { } openServices })
                {
                    App.OpenAppWindow(openServices);
                }

                break;
            case "app-at":
                if ((Application.Current?.ApplicationLifetime as Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime)?
                    .Windows.OfType<Views.AppWindow>().FirstOrDefault() is { } appWindow)
                {
                    appWindow.WindowState = WindowState.Normal;
                    appWindow.Position = new PixelPoint(int.Parse(parts[1]), int.Parse(parts[2]));
                }

                break;
            case "close-app":
                (Application.Current?.ApplicationLifetime as Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime)?
                    .Windows.OfType<Views.AppWindow>().FirstOrDefault()?.Close();
                break;
            case "close-remote":
                window.Close();
                break;
            case "open-remote":
                if (window is Views.RemoteWidget { Services: { } remoteServices })
                {
                    App.OpenRemote(remoteServices);
                }

                break;
            case "windows":
                var lifetime = Application.Current?.ApplicationLifetime as Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime;
                await Log("windows: remote " + (window.IsVisible ? "shown" : "hidden") + ", app " +
                    (lifetime?.Windows.OfType<Views.AppWindow>().Any() == true ? "open" : "closed"));
                break;
            case "remote-size":
                if (window is Views.RemoteWidget { Services: { } sizeServices }
                    && Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetService<SettingsViewModel>(sizeServices) is { } settings)
                {
                    settings.SetRemoteSizeCommand.Execute(parts[1]);
                }

                break;
            case "activate":
                window.Activate();
                break;
            case "slide":
                await Log($"slide {vm.Presentation.SlidePosition} of hymn {vm.Presentation.CurrentHymn?.Number.ToString() ?? "-"}, display {(vm.Presentation.IsDisplayWindowOpen ? "open" : "closed")}, remote {(window.IsActive ? "active" : "inactive")}");
                break;
            case "click-screen":
                MoveCursor(new PixelPoint(int.Parse(parts[1]), int.Parse(parts[2])));
                await Task.Delay(60);
                if (parts.Length > 3 && parts[3] == "right")
                {
                    mouse_event(RightDown, 0, 0, 0, 0);
                    mouse_event(RightUp, 0, 0, 0, 0);
                }
                else
                {
                    Click();
                }

                break;
            case "update":
                vm.Update?.Simulate(parts[1], parts.Length > 2 ? int.Parse(parts[2]) : 0);
                break;
            case "update-window":
                if (vm.Update is { } notice)
                {
                    var updateWindow = new Views.UpdateWindow { DataContext = notice };
                    updateWindow.Place(vm.Settings);
                    updateWindow.StartWithout += () => _ = Log("update window: start without");
                    window.Hide();
                    updateWindow.Show();
                    _updateWindow = updateWindow;
                }

                break;
            case "update-window-close":
                _updateWindow?.CloseQuietly();
                window.Show();
                break;
            case "update-window-dump":
                if (_updateWindow is { } shown)
                {
                    await Log($"update window at {shown.Position} {shown.Bounds.Width}x{shown.Bounds.Height} dip, scale {shown.RenderScaling}");
                }

                break;
            case "confirm":
                await Log($"confirm {(Controls.RestartConfirm.IsOpen ? "open" : "closed")}, focus on {TopLevel.GetTopLevel(window)?.FocusManager?.GetFocusedElement()?.GetType().Name ?? "-"}");
                break;
            case "projector-window":
                Services.DisplayHost.WindowedProjector = parts[1] == "on";
                break;
            case "display-window":
                // the windowed projector at X Y, W x H (screen pixels), to stand in for a second screen
                if ((Application.Current?.ApplicationLifetime as Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime)?
                    .Windows.OfType<Views.DisplayWindow>().FirstOrDefault(w => w.WindowState != WindowState.FullScreen) is { } windowed)
                {
                    var scale = windowed.RenderScaling;
                    windowed.Position = new PixelPoint(int.Parse(parts[1]), int.Parse(parts[2]));
                    windowed.Width = int.Parse(parts[3]) / scale;
                    windowed.Height = int.Parse(parts[4]) / scale;
                }

                break;
            case "settings-page":
                // the main window on a settings page ("about": the version and the update channel)
                if (window is Views.RemoteWidget { Services: { } pageServices })
                {
                    App.OpenAppWindow(pageServices);
                    var shell = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<AppShellViewModel>(pageServices);
                    if (!shell.IsSettings)
                    {
                        shell.ShowSettingsCommand.Execute(null);
                    }

                    Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<SettingsViewModel>(pageServices).ShowPageCommand.Execute(parts[1]);
                }

                break;
            case "channel":
                // Setări › Despre › Canal de actualizări (D22): "dev" or "stable"
                if (window is Views.RemoteWidget { Services: { } channelServices })
                {
                    Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<SettingsViewModel>(channelServices).SetUpdateChannelCommand.Execute(parts[1]);
                    await Log($"channel now {vm.Update?.Channel}");
                }

                break;
            case "profile":
            case "profile-set":
            case "profile-cmd":
            case "profile-state":
                // The look editor (Profiluri de afișare): select a look of one's own by name, set a field
                // as its control would, run a command (Save, Use, Revert), and log what the show uses.
                if (window is Views.RemoteWidget { Services: { } editorServices })
                {
                    var editor = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<SDAHymns.Desktop.ViewModels.Settings.ProfilesViewModel>(editorServices);
                    switch (parts[0])
                    {
                        case "profile":
                            await editor.LoadAsync();
                            var wanted = string.Join(' ', parts.Skip(1));
                            editor.Select(editor.Mine.FirstOrDefault(i => i.Name == wanted));
                            break;
                        case "profile-set":
                            var property = editor.GetType().GetProperty(parts[1])!;
                            object value = property.PropertyType == typeof(bool) ? bool.Parse(parts[2])
                                : property.PropertyType == typeof(double) ? double.Parse(parts[2], System.Globalization.CultureInfo.InvariantCulture)
                                : parts[2];
                            property.SetValue(editor, value);
                            break;
                        case "profile-cmd":
                            if (editor.GetType().GetProperty(parts[1] + "Command")?.GetValue(editor) is System.Windows.Input.ICommand editorCommand)
                            {
                                editorCommand.Execute(null);
                            }

                            break;
                    }

                    var draft = editor.Draft;
                    var live = vm.Presentation.ActiveProfile;
                    await Log($"editor: '{draft.Name}' #{draft.Id} margins {draft.MarginLeft}/{draft.MarginTop} number above {draft.TitleNumberSeparateLine} background {draft.BackgroundColor}, unsaved {editor.IsDirty}; " +
                              $"projector: '{live?.Name}' #{live?.Id} margins {live?.MarginLeft}/{live?.MarginTop} number above {live?.TitleNumberSeparateLine} background {live?.BackgroundColor}");
                }

                break;
            case "app-color":
                // the Nth colour field of the main window (reading order): click its swatch, as a hand would
                if ((Application.Current?.ApplicationLifetime as Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime)?
                    .Windows.OfType<Views.AppWindow>().FirstOrDefault() is { } colourWindow)
                {
                    var fields = colourWindow.GetVisualDescendants().OfType<Views.Settings.ColorField>().Where(Shown)
                        .OrderBy(c => Math.Round(c.TranslatePoint(default, colourWindow)?.Y ?? 0)).ToList();
                    _openColour = fields[int.Parse(parts[1])];
                    MoveTo(_openColour.FindControl<Button>("Swatch")!);
                    await Task.Delay(80);
                    Click();
                    await Log($"colour field {parts[1]} of {fields.Count}: {_openColour.Value}");
                }

                break;
            case "app-color-swatch":
                // the Kth colour of the open colour field's palette (in its flyout)
                if (_openColour?.FindControl<ItemsControl>("Palette") is { } palette)
                {
                    var swatch = palette.GetVisualDescendants().OfType<Button>().ElementAt(int.Parse(parts[1]));
                    MoveTo(swatch);
                    await Task.Delay(80);
                    Click();
                    await Task.Delay(300);
                    await Log($"colour field now {_openColour.Value}");
                }

                break;
            case "slideviews":
                // every slide drawn anywhere (projectors, the preview, thumbnails): its window, canvas and text size
                foreach (var top in (Application.Current?.ApplicationLifetime as Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime)?.Windows ?? [])
                {
                    foreach (var slide in top.GetVisualDescendants().OfType<Views.SlideView>().Where(v => v.IsEffectivelyVisible))
                    {
                        await Log($"slideview in {top.GetType().Name} {top.ClientSize.Width:0}x{top.ClientSize.Height:0} {top.WindowState}: canvas {slide.Canvas.Width:0}x{slide.Canvas.Height:0} (set {slide.CanvasWidth:0}), text {slide.LyricsFontSize:0.#} px, on screen {slide.Bounds.Width:0}x{slide.Bounds.Height:0}, source {slide.DataContext?.GetType().Name}");
                    }
                }

                await Log($"format {Services.DisplayHost.AspectMode}, 4:3 flag {vm.Presentation.IsAspectRatio43}, display width {vm.Presentation.DisplayWidth}");
                break;
            case "app-aspect":
                // the main window's title-bar Auto | 16:9 | 4:3
                if (window is Views.RemoteWidget { Services: { } aspectServices })
                {
                    Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<AppShellViewModel>(aspectServices).SetAspectCommand.Execute(parts[1]);
                }

                break;
            case "click-class":
                // the Nth visible control with a class (reading order), clicked with the real mouse
                MoveTo(window, WithClass(window, parts[1])[int.Parse(parts[2])]);
                await Task.Delay(60);
                Click();
                break;
            case "app-click":
                // a named control of the main window, clicked with the real mouse
                if ((Application.Current?.ApplicationLifetime as Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime)?
                    .Windows.OfType<Views.AppWindow>().FirstOrDefault() is { } clickWindow)
                {
                    MoveTo(clickWindow, Find(clickWindow, parts[1]));
                    await Task.Delay(60);
                    Click();
                }

                break;
            case "app-cmd":
                // a command of the main window's view model (no parameter)
                if (window is Views.RemoteWidget { Services: { } cmdServices }
                    && Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<AppShellViewModel>(cmdServices) is { } shellVm
                    && shellVm.GetType().GetProperty(parts[1] + "Command")?.GetValue(shellVm) is System.Windows.Input.ICommand shellCommand)
                {
                    shellCommand.Execute(null);
                }

                break;
            case "app-state":
                if (window is Views.RemoteWidget { Services: { } stateServices }
                    && Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<AppShellViewModel>(stateServices) is { } appShell)
                {
                    await Log($"app: list folded {appShell.IsListCollapsed}, staged {appShell.StageHymn?.Number.ToString() ?? "-"}, preview at {appShell.Preview?.Position.ToString() ?? "-"}, live slide {vm.Presentation.SlidePosition}, remote shown {App.RemoteShown}");
                }

                break;
            case "shot":
                // the remote window as drawn now, in logical pixels: shots/NAME.png beside the run's data
                {
                    var name = parts.Length > 1 ? parts[1] : "shot";
                    var dir = Path.Combine(Core.Data.UserDatabase.DefaultDirectory(), "shots");
                    Directory.CreateDirectory(dir);
                    var size = new PixelSize((int)Math.Ceiling(window.Bounds.Width), (int)Math.Ceiling(window.Bounds.Height));
                    using var bitmap = new Avalonia.Media.Imaging.RenderTargetBitmap(size, new Vector(96, 96));
                    bitmap.Render(window);
                    bitmap.Save(Path.Combine(dir, name + ".png"));
                    await Log($"shot {name} {size.Width}x{size.Height}");
                }

                break;
            case "foreground":
                // which window has the keyboard, by Windows and by Avalonia
                {
                    var front = GetForegroundWindow();
                    var name = new char[128];
                    var length = GetWindowTextW(front, name, name.Length);
                    _ = GetWindowThreadProcessId(front, out var owner);
                    var active = (Application.Current?.ApplicationLifetime as Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime)?
                        .Windows.Where(w => w.IsActive).Select(w => w.GetType().Name);
                    await Log($"foreground '{new string(name, 0, Math.Max(0, length))}' {(owner == Environment.ProcessId ? "ours" : $"pid {owner}")}; active here: {string.Join(", ", active ?? [])}");
                }

                break;
            case "alt-tab":
                // Alt+Tab held open for MS, then dismissed (Esc), or let go with "alt-tab MS switch"
                keybd_event(0x12, 0, 0, 0);
                keybd_event(0x09, 0, 0, 0);
                keybd_event(0x09, 0, KeyUp, 0);
                await Task.Delay(int.Parse(parts[1]));
                if (parts.Length < 3)
                {
                    keybd_event(0x1B, 0, 0, 0);
                    keybd_event(0x1B, 0, KeyUp, 0);
                }

                keybd_event(0x12, 0, KeyUp, 0);
                break;
            case "alt-tab-shot":
                // the picture Alt+Tab would get now, at up to 400x400: shots/NAME.png
                if (window is Views.RemoteWidget remote && Controls.AltTabPicture.Draw(remote, remote.AltTabPart(), new PixelSize(400, 400)) is { } drawn)
                {
                    var folder = Path.Combine(Core.Data.UserDatabase.DefaultDirectory(), "shots");
                    Directory.CreateDirectory(folder);
                    drawn.Save(Path.Combine(folder, parts[1] + ".png"));
                    drawn.Dispose();
                }

                break;
            case "projector-screens":
                // "others" = every screen but the primary one; "primary" = only that one; "none" = the default choice
                Services.DisplayHost.PreferredScreens = parts[1] != "none" && TopLevel.GetTopLevel(window)?.Screens is { } all
                    ? [.. all.All.Where(s => s.IsPrimary == (parts[1] == "primary")).Select(Services.DisplayHost.Bounds)]
                    : [];
                await Log("projector-screens " + string.Join(" ", Services.DisplayHost.PreferredScreens));
                break;
            case "projector-on-top":
                Services.DisplayHost.KeepOnTop = parts[1] == "on";
                break;
            case "projector-alt-tab":
                Services.DisplayHost.ProjectorInAltTab = parts[1] == "on";
                break;
            case "windows-list":
                foreach (var w in TopWindows())
                {
                    await Log("window " + w);
                }

                break;
            case "press-log":
                // the last N lines of presses.log (D27), after its writer has had a moment
                await Task.Delay(300);
                if (Services.PressLog.Current is { } pressLog && File.Exists(pressLog.FilePath))
                {
                    foreach (var line in File.ReadLines(pressLog.FilePath).TakeLast(parts.Length > 1 ? int.Parse(parts[1]) : 20))
                    {
                        await Log("press-log " + line.Replace('\t', ' '));
                    }
                }
                else
                {
                    await Log("press-log: no log");
                }

                break;
                        case "field":
                // the remote's number field: its text, caret, selection and whether it has the keyboard
                var field = window.GetVisualDescendants().OfType<TextBox>().FirstOrDefault(t => t.Name == (vm.IsCollapsed ? "BarInput" : "Input"));
                await Log($"field '{field?.Text}' caret {field?.CaretIndex} selection {field?.SelectionStart}-{field?.SelectionEnd} focused {field?.IsFocused}; focus on {TopLevel.GetTopLevel(window)?.FocusManager?.GetFocusedElement()?.GetType().Name ?? "-"}");
                break;
            case "order":
                await Log("queue " + string.Join(" ", vm.Queue.Items.Select(i => i.Number)));
                break;
            case var perf when perf.StartsWith("perf-", StringComparison.Ordinal):
                await PerfStepAsync(window, vm, parts);
                break;
            case "quit":
                Dispatcher.UIThread.Post(() => (Application.Current?.ApplicationLifetime as Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime)?.Shutdown());
                break;
        }
    }

    private static string? _log;
    private static Views.Settings.ColorField? _openColour;
    private static Views.UpdateWindow? _updateWindow;
    private static DispatcherTimer? _tracer;

    private static readonly object Gate = new();

    /// <summary>One line in the run's log; several writers (steps, the tracer, frame counts) share it.</summary>
    private static Task Log(string text)
    {
        if (_log is { } log)
        {
            lock (Gate)
            {
                File.AppendAllText(log, $"{Clock.ElapsedMilliseconds,7}   {text}{Environment.NewLine}");
            }
        }

        return Task.CompletedTask;
    }

    /// <summary>A note from the app itself (e.g. how long a window resize took); ignored outside a run.</summary>
    public static void Note(string text) => Log(text);

    /// <summary>The window (screen pixels) and the drawn frame inside it (window pixels).</summary>
    private static string Bounds(Window window)
    {
        var frame = window.GetVisualDescendants().OfType<Control>().FirstOrDefault(c => c.Name == "Frame");
        var scale = window.RenderScaling;
        var f = frame?.TranslatePoint(default, window) is { } at ? new Rect(at, frame.Bounds.Size) : frame?.Bounds ?? default;
        var size = window.FrameSize ?? window.ClientSize;
        return $"window {window.Position.X},{window.Position.Y} {size.Width * scale:0}x{size.Height * scale:0}"
             + $" frame {f.X * scale:0},{f.Y * scale:0} {f.Width * scale:0}x{f.Height * scale:0}";
    }

    /// <summary>Logs the bounds whenever they change, polled faster than the screen refreshes.</summary>
    private static void Trace(Window window, bool on)
    {
        _tracer?.Stop();
        _tracer = null;
        if (!on)
        {
            return;
        }

        var last = "";
        _tracer = new DispatcherTimer(TimeSpan.FromMilliseconds(4), DispatcherPriority.Background, (_, _) =>
        {
            var now = Bounds(window);
            if (now != last)
            {
                last = now;
                _ = Log(now);
            }
        });
        _tracer.Start();
    }

    /// <summary>Which of a few points the remote's window takes clicks at: inside the frame (it should), just outside it (it should not).</summary>
    private static void LogHits(Window window)
    {
        if (window.GetVisualDescendants().OfType<Control>().FirstOrDefault(c => c.Name == "Frame") is not { } frame)
        {
            return;
        }

        var b = frame.TranslatePoint(default, window) is { } at ? new Rect(at, frame.Bounds.Size) : frame.Bounds;
        string At(string label, Point p) => $"{label}={(Controls.WindowBounds.Hits(window, window.PointToScreen(p)) ? "remote" : "through")}";
        var hits = new List<string> { At("centre", b.Center), At("above", new Point(b.Center.X, b.Y - 30)),
            At("left", new Point(b.X - 30, b.Center.Y)), At("window-corner", new Point(3, 3)) };

        // The side panel, when open: just inside its outer edge (the region must cover all of it).
        if (window.GetVisualDescendants().OfType<Control>().FirstOrDefault(c => c.Name == "SideFrame") is { Opacity: > 0.99 } side
            && side.GetVisualParent() is Visual parent && parent.TranslatePoint(side.Bounds.Position, window) is { } s)
        {
            var outer = s.X < b.X ? s.X + 3 : s.X + side.Bounds.Width - 3;
            hits.Add(At("side-outer-edge", new Point(outer, s.Y + side.Bounds.Height / 2)));
        }

        _ = Log(string.Join(" ", hits));
    }

    /// <summary>The remote's parts, top and height in DIP from the frame's top (to compare with the design's numbers).</summary>
    private static string Layout(Window window)
    {
        var frame = window.GetVisualDescendants().OfType<Control>().FirstOrDefault(c => c.Name == "Frame");
        if (frame is null)
        {
            return "no frame";
        }

        var parts = new[] { "Header", "MenuPush", "Field", "Normal", "Transport", "PadSlot", "SearchPanel", "BookOverlay" };
        var text = $"frame {frame.Bounds.Width:0.#}x{frame.Bounds.Height:0.#}";
        foreach (var name in parts)
        {
            if (window.GetVisualDescendants().OfType<Control>().FirstOrDefault(c => c.Name == name) is { IsEffectivelyVisible: true } c
                && c.TranslatePoint(default, frame) is { } at)
            {
                text += $" | {name} {at.Y:0.#}+{c.Bounds.Height:0.#}";
            }
        }

        return text;
    }

    /// <summary>Counts the frames the remote renders over the next few milliseconds (runs alongside).</summary>
    private static void CountFrames(Window window, int milliseconds)
    {
        var frames = 0;
        var started = Clock.ElapsedMilliseconds;
        var last = started;
        var gaps = new List<string>();
        void Next(TimeSpan time)
        {
            frames++;
            var now = Clock.ElapsedMilliseconds;
            if (now - last > 24)
            {
                gaps.Add($"{now - started}:{now - last}");
            }

            last = now;
            if (Clock.ElapsedMilliseconds - started < milliseconds)
            {
                window.RequestAnimationFrame(Next);
            }
            else
            {
                _ = Log($"rendered {frames} frames in {Clock.ElapsedMilliseconds - started} ms; gaps (at:length ms) {string.Join(" ", gaps)}");
            }
        }

        window.RequestAnimationFrame(Next);
    }

    private static Control Find(Window window, string name) =>
        window.GetVisualDescendants().OfType<Control>().FirstOrDefault(c => c.Name == name && Shown(c))
        ?? throw new InvalidOperationException($"no visible control named {name}");

    /// <summary>The visible controls with a class, in reading order (top to bottom, left to right).</summary>
    private static List<Control> WithClass(Window window, string name) =>
        window.GetVisualDescendants().OfType<Control>()
            .Where(c => c.Classes.Contains(name) && Shown(c) && c.Bounds.Width > 0)
            .OrderBy(c => Math.Round(c.TranslatePoint(default, window)?.Y ?? 0))
            .ThenBy(c => c.TranslatePoint(default, window)?.X ?? 0)
            .ToList();

    /// <summary>On screen: visible, and no ancestor faded out or in a closed drawer.</summary>
    private static bool Shown(Control control) =>
        control.IsEffectivelyVisible
        && control.GetSelfAndVisualAncestors().All(v => v.Opacity > 0 && v is not Controls.Drawer { IsOpen: false });

    /// <summary>The queue rows on screen, top to bottom.</summary>
    private static List<Control> Rows(Window window) =>
        window.GetVisualDescendants().OfType<Control>()
            .Where(c => c.Classes.Contains("queue-row") && Shown(c))
            .OrderBy(c => c.TranslatePoint(default, window)?.Y ?? 0)
            .ToList();

    private static void MoveTo(Window window, Control control) => MoveTo(control);

    /// <summary>The real cursor onto a control in any top level (a window, or a flyout's popup).</summary>
    private static void MoveTo(Control control)
    {
        var top = TopLevel.GetTopLevel(control) ?? throw new InvalidOperationException("not on screen");
        var window = top;
        var centre = new Point(control.Bounds.Width / 2, control.Bounds.Height / 2);
        var inWindow = control.TranslatePoint(centre, top) ?? centre;
        var screen = top.PointToScreen(inWindow);
        _ = Log($"pointer at {screen.X},{screen.Y} on {control.GetType().Name} {control.Bounds.Width * window.RenderScaling:0}x{control.Bounds.Height * window.RenderScaling:0}");
        MoveCursor(screen);
    }

    /// <summary>Press on a row, move in small steps (as a hand would) to another row, release.</summary>
    private static async Task DragRowAsync(Window window, int from, int to, bool release = true)
    {
        var rows = Rows(window);
        var start = rows[from];
        var end = rows[to];
        var a = window.PointToScreen(start.TranslatePoint(new Point(start.Bounds.Width * 0.6, start.Bounds.Height / 2), window) ?? default);
        var b = window.PointToScreen(end.TranslatePoint(new Point(end.Bounds.Width * 0.6, end.Bounds.Height / 2), window) ?? default);
        MoveCursor(a);
        await Task.Delay(120);
        mouse_event(LeftDown, 0, 0, 0, 0);
        const int steps = 40;
        for (var i = 1; i <= steps; i++)
        {
            MoveCursor(new PixelPoint(a.X + (b.X - a.X) * i / steps, a.Y + (b.Y - a.Y) * i / steps));
            await Task.Delay(16);
        }

        await Task.Delay(150);
        if (release)
        {
            mouse_event(LeftUp, 0, 0, 0, 0);
        }
    }

    /// <summary>A real key press: "down", "alt+up", "delete", "enter", "esc", "space".</summary>
    private static async Task PressAsync(string chord)
    {
        var keys = chord.ToLowerInvariant().Split('+').Select(k => k switch
        {
            "alt" => (byte)0x12,
            "ctrl" => (byte)0x11,
            "shift" => (byte)0x10,
            "up" => (byte)0x26,
            "down" => (byte)0x28,
            "left" => (byte)0x25,
            "right" => (byte)0x27,
            "delete" => (byte)0x2E,
            "enter" => (byte)0x0D,
            "esc" => (byte)0x1B,
            "tab" => (byte)0x09,
            "space" => (byte)0x20,
            "pagedown" => (byte)0x22,
            "pageup" => (byte)0x21,
            "home" => (byte)0x24,
            "end" => (byte)0x23,
            _ when k.Length == 1 => (byte)char.ToUpperInvariant(k[0]),
            _ => throw new ArgumentException($"unknown key {k}"),
        }).ToList();
        foreach (var key in keys)
        {
            keybd_event(key, 0, 0, 0);
        }

        await Task.Delay(30);
        foreach (var key in Enumerable.Reverse(keys))
        {
            keybd_event(key, 0, KeyUp, 0);
        }
    }

    /// <summary>
    /// This app's visible top-level windows, front to back, and whether OBS's Window Capture would list each
    /// (the check in its window-helpers.c: visible, no tool-window style, not a child, not empty).
    /// </summary>
    private static List<string> TopWindows()
    {
        var found = new List<string>();
        var title = new char[128];
        for (var h = GetWindow(GetDesktopWindow(), 5); h != 0; h = GetWindow(h, 2))
        {
            _ = GetWindowThreadProcessId(h, out var pid);
            if (pid != Environment.ProcessId || !IsWindowVisible(h))
            {
                continue;
            }

            var ex = GetWindowLongPtrW(h, -20).ToInt64();
            var style = GetWindowLongPtrW(h, -16).ToInt64();
            var length = GetWindowTextW(h, title, title.Length);
            var obs = (ex & 0x80) == 0 && (style & 0x40000000) == 0;
            found.Add($"'{new string(title, 0, Math.Max(0, length))}' ex=0x{ex:X} owner={(GetWindow(h, 4) != 0 ? "yes" : "no")} obs={(obs ? "listed" : "HIDDEN")}");
        }

        return found;
    }

    [LibraryImport("user32.dll")]
    private static partial nint GetForegroundWindow();

    [LibraryImport("user32.dll")]
    private static partial nint GetDesktopWindow();

    [LibraryImport("user32.dll")]
    private static partial nint GetWindow(nint window, uint which);

    [LibraryImport("user32.dll")]
    private static partial uint GetWindowThreadProcessId(nint window, out int process);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsWindowVisible(nint window);

    [LibraryImport("user32.dll")]
    private static partial nint GetWindowLongPtrW(nint window, int index);

    [LibraryImport("user32.dll")]
    private static partial int GetWindowTextW(nint window, [Out, MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.U2)] char[] text, int max);

    private const uint KeyUp = 0x0002;

    [LibraryImport("user32.dll")]
    private static partial void keybd_event(byte key, byte scan, uint flags, nint extra);

    private static void Click()
    {
        mouse_event(LeftDown, 0, 0, 0, 0);
        mouse_event(LeftUp, 0, 0, 0, 0);
    }

    private static void MoveCursor(PixelPoint point)
    {
        if (OperatingSystem.IsWindows())
        {
            SetCursorPos(point.X, point.Y);
        }
    }

    private const uint LeftDown = 0x0002;
    private const uint LeftUp = 0x0004;
    private const uint RightDown = 0x0008;
    private const uint RightUp = 0x0010;

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetCursorPos(int x, int y);

    [LibraryImport("user32.dll")]
    private static partial void mouse_event(uint flags, uint dx, uint dy, uint data, nint extra);
}
