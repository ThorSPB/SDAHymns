using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Channels;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SDAHymns.Core.Data;
using SDAHymns.Desktop.Rendering;
using SDAHymns.Desktop.ViewModels;
using SDAHymns.Desktop.Views;

namespace SDAHymns.Desktop.Services;

/// <summary>
/// Where the time of a press goes, on the machine the app is used on (D27). Always on, so a delay felt
/// during a service can be looked up afterwards: presses.log beside the user's database (2 MB, then the
/// older half goes to presses.1.log), read with <c>tools/installed/presses.py</c>.
/// <list type="bullet">
/// <item>One line per key or click that moved the show (or a slide key that moved nothing while it was
/// open). Times are from the moment Windows got the press: <c>wait</c> until the app's code saw it (the UI
/// thread busy), <c>run</c> the code, <c>frame</c> until the frame that draws the change, <c>shown</c>
/// until that frame was done. Plus garbage collections and their pauses meanwhile, and memory.</item>
/// <item>While a show is open: <c>stall</c> when the UI thread could not take input for over 150 ms,
/// <c>background</c> / <c>foreground</c> when another program took the keyboard (a clicker's keys then
/// go to it), with what lies over each projector then ("none": nothing, whatever the screen shows), <c>covered</c>
/// when a projector was hidden by another program and brought forward (D43), and at the show's close a summary.</item>
/// </list>
/// It costs a few timestamps a press, a frame callback until the change is drawn, and a line written
/// off the UI thread. Logging never throws into the app: the first failure goes to errors.log and the
/// log turns itself off.
/// </summary>
public sealed partial class PressLog
{
    public static string PathFor(string directory) => Path.Combine(directory, "presses.log");

    private const long RollAt = 2 * 1024 * 1024;
    private static readonly TimeSpan GiveUpAfter = TimeSpan.FromMilliseconds(1500);
    private static readonly TimeSpan StallAt = TimeSpan.FromMilliseconds(150);

    private readonly MainWindowViewModel _show;
    private readonly DisplayHost _host;
    private readonly string _path;
    private readonly Channel<string> _lines = Channel.CreateUnbounded<string>(new UnboundedChannelOptions { SingleReader = true });
    private readonly List<Press> _pending = [];
    private readonly List<double> _shownThisShow = [];
    private int _nothingThisShow;
    private int _stallsThisShow;
    private DateTime _openedAt;
    private TopLevel? _lastTop;
    private bool _frameRequested;
    private bool _broken;

    /// <summary>The app's log, once started.</summary>
    public static PressLog? Current { get; private set; }

    public string FilePath => _path;

    public static void Start(MainWindowViewModel show, DisplayHost host, string version) => Current ??= new PressLog(show, host, version);

    private PressLog(MainWindowViewModel show, DisplayHost host, string version)
    {
        _show = show;
        _host = host;
        _path = PathFor(UserDatabase.DefaultDirectory());
        _ = Task.Run(WriteLinesAsync);

        InputElement.KeyDownEvent.AddClassHandler<TopLevel>((top, e) => Safe(() => KeyArrived(top, e)), RoutingStrategies.Tunnel, handledEventsToo: true);
        InputElement.KeyDownEvent.AddClassHandler<TopLevel>((top, _) => Safe(() => Handled(top)), RoutingStrategies.Bubble, handledEventsToo: true);
        InputElement.PointerPressedEvent.AddClassHandler<TopLevel>((top, e) => Safe(() => PointerArrived(top, e, released: false)), RoutingStrategies.Tunnel, handledEventsToo: true);
        InputElement.PointerPressedEvent.AddClassHandler<TopLevel>((top, _) => Safe(() => Handled(top)), RoutingStrategies.Bubble, handledEventsToo: true);
        InputElement.PointerReleasedEvent.AddClassHandler<TopLevel>((top, e) => Safe(() => PointerArrived(top, e, released: true)), RoutingStrategies.Tunnel, handledEventsToo: true);
        InputElement.PointerReleasedEvent.AddClassHandler<TopLevel>((top, _) => Safe(() => Handled(top)), RoutingStrategies.Bubble, handledEventsToo: true);
        WindowBase.IsActiveProperty.Changed.AddClassHandler<WindowBase>((_, _) => Safe(ActiveChanged));
        _host.IsOpenChanged += () => Safe(ShowOpenedOrClosed);
        _host.Uncovered += (window, by, when) => Safe(() => Write("covered", $"screen={ScreenOf(window)}", $"by={by}", $"at={when}"));

        Write("start", $"version={version}", $"os={RuntimeInformation.OSDescription}", $"cores={Environment.ProcessorCount}",
            $"ram={GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / (1024 * 1024)}");
    }

    /// <summary>The show's state a press can change.</summary>
    private readonly record struct ShowState(int? Hymn, int Slide, bool Blank, bool Open);

    private ShowState State() => new(_show.CurrentHymn?.Id, _show.SlidePosition, _show.IsBlanked, _show.IsDisplayWindowOpen);

    private sealed class Press
    {
        public required DateTime At { get; init; }
        public required string What { get; init; }
        public required string Where { get; init; }
        public required long Start { get; init; }
        public required double? Wait { get; init; }
        public required ShowState Before { get; init; }
        public required bool LogIfNothing { get; init; }
        public required (int G0, int G1, int G2, TimeSpan Pause) Gc { get; init; }
        public long? HandlerEnd { get; set; }
        public long? ChangedAt { get; set; }
        public ShowState After { get; set; }
    }

    // ------------------------------------------------------------------ presses

    private void KeyArrived(TopLevel top, KeyEventArgs e)
    {
        if (IsModifier(e.Key))
        {
            return;
        }

        var typing = IsTyping(e);
        var state = State();

        // Typing a number or a search with no show open is not a press of the show.
        if (typing && !state.Open)
        {
            return;
        }

        var modifiers = e.KeyModifiers == KeyModifiers.None ? "" : e.KeyModifiers.ToString().Replace(", ", "+", StringComparison.Ordinal) + "+";
        Begin(top, modifiers + e.Key, Where(top, FocusOf(top)), MessageWait(), state, logIfNothing: state.Open && !typing);
    }

    private void PointerArrived(TopLevel top, PointerEventArgs e, bool released)
    {
        // A projector window acts on the press; everything else (buttons) on the release.
        if (released == top is DisplayWindow)
        {
            return;
        }

        var source = (e.Source as Visual)?.GetSelfAndVisualAncestors().OfType<Button>().FirstOrDefault();
        if (source is null && top is not DisplayWindow)
        {
            return;
        }

        var what = source is null ? "click" : "click " + (source.Name ?? source.Classes.FirstOrDefault(c => !c.StartsWith(':')) ?? "button");
        var wait = unchecked((uint)Environment.TickCount - (uint)e.Timestamp);
        // A click on a projector that did nothing is logged (the first click on it only activates it).
        var state = State();
        Begin(top, what, Where(top, null), wait < 60_000 ? wait : null, state, logIfNothing: state.Open && top is DisplayWindow);
    }

    private void Begin(TopLevel top, string what, string where, double? wait, ShowState before, bool logIfNothing)
    {
        _lastTop = top;

        // An earlier press that has changed nothing by now did nothing: what changes from here on is
        // this press's doing.
        foreach (var earlier in _pending.Where(p => p.ChangedAt is null && p.Before == before).ToList())
        {
            earlier.After = before;
            Finish(earlier, null, null);
            _pending.Remove(earlier);
        }

        _pending.Add(new Press
        {
            At = DateTime.Now,
            What = what,
            Where = where,
            Start = Stopwatch.GetTimestamp(),
            Wait = wait,
            Before = before,
            LogIfNothing = logIfNothing,
            Gc = (GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2), GC.GetTotalPauseDuration()),
        });
    }

    /// <summary>Every handler has run (the event is back at the window): follow it to the screen.</summary>
    private void Handled(TopLevel top)
    {
        var now = Stopwatch.GetTimestamp();
        foreach (var press in _pending.Where(p => p.HandlerEnd is null))
        {
            press.HandlerEnd = now;
        }

        if (_pending.Count > 0)
        {
            RequestFrame(top);
        }
    }

    private void RequestFrame(TopLevel? fallback)
    {
        if (_frameRequested)
        {
            return;
        }

        // The frames that matter are the projector's; with none open, the window pressed.
        var top = _host.Windows.FirstOrDefault(w => w.IsVisible) ?? fallback ?? _lastTop;
        if (top is null)
        {
            _pending.Clear();
            return;
        }

        _frameRequested = true;
        top.RequestAnimationFrame(_ => Safe(OnFrame));
    }

    /// <summary>
    /// A frame is about to be drawn. The first frame that sees the change draws it; the one after that
    /// means it was drawn and handed to the screen.
    /// </summary>
    private void OnFrame()
    {
        _frameRequested = false;
        var now = Stopwatch.GetTimestamp();
        var state = State();
        foreach (var press in _pending.ToList())
        {
            if (press.ChangedAt is { } changed && changed != now)
            {
                press.After = state;
                Finish(press, changed, now);
                _pending.Remove(press);
            }
            else if (press.ChangedAt is null && state != press.Before)
            {
                press.ChangedAt = now;
            }
            else if (press.ChangedAt is null && Stopwatch.GetElapsedTime(press.Start, now) > GiveUpAfter)
            {
                press.After = state;
                Finish(press, null, null);
                _pending.Remove(press);
            }
        }

        if (_pending.Count > 0)
        {
            RequestFrame(null);
        }
    }

    private void Finish(Press press, long? frame, long? shown)
    {
        var result = Result(press.Before, press.After);
        if (result == "nothing")
        {
            if (!press.LogIfNothing)
            {
                return;
            }

            _nothingThisShow++;
        }
        else if (shown is { } s && result is "moved" or "blank" or "unblank")
        {
            _shownThisShow.Add(Ms(press.Start, s) + (press.Wait ?? 0));
        }

        var fields = new List<string>
        {
            $"key={press.What}",
            $"in={press.Where}",
            $"hymn={(_show.CurrentHymn is { } h ? $"{h.Category?.Slug ?? "?"} {h.Number}" : "-")}",
            $"slide={press.Before.Slide}>{press.After.Slide}",
            $"result={result}",
            $"wait={F(press.Wait)}",
            $"run={F(press.HandlerEnd is { } end ? Ms(press.Start, end) : null)}",
        };
        if (frame is { } f && shown is { } sh)
        {
            fields.Add($"frame={F(Ms(press.Start, f))}");
            fields.Add($"shown={F(Ms(press.Start, sh))}");
        }

        fields.Add(GcSince(press.Gc));
        fields.Add($"ws={Environment.WorkingSet / (1024 * 1024)}");
        Write(press.At, "press", [.. fields]);
    }

    /// <summary>What a press did to the show.</summary>
    private static string Result(ShowState before, ShowState after) =>
        (before, after) switch
        {
            _ when !before.Open && after.Open => "opened",
            _ when before.Open && !after.Open => "closed",
            _ when before.Hymn != after.Hymn => "hymn",
            _ when before.Blank != after.Blank => after.Blank ? "blank" : "unblank",
            _ when before.Slide != after.Slide => "moved",
            _ => "nothing",
        };

    // ------------------------------------------------------------------ while a show is open

    private System.Threading.Timer? _watch;
    private long _postedAt;
    private int _posted;
    private (int G0, int G1, int G2, TimeSpan Pause) _postedGc;

    private void ShowOpenedOrClosed()
    {
        if (_host.IsOpen)
        {
            _openedAt = DateTime.Now;
            _shownThisShow.Clear();
            _nothingThisShow = _stallsThisShow = 0;
            _watch ??= new System.Threading.Timer(_ => Safe(Watch), null, TimeSpan.FromMilliseconds(250), TimeSpan.FromMilliseconds(250));

            // The windows are placed a moment after they open.
            DispatcherTimer.RunOnce(() => Safe(DescribeShow), TimeSpan.FromSeconds(1));
        }
        else
        {
            _watch?.Dispose();
            _watch = null;
            var shown = _shownThisShow.Order().ToList();
            Write("closed", $"open={(DateTime.Now - _openedAt).TotalMinutes:0.0}min", $"presses={shown.Count}",
                $"median={F(Percentile(shown, 0.5))}", $"p95={F(Percentile(shown, 0.95))}", $"max={F(shown.Count > 0 ? shown[^1] : null)}",
                $"nothing={_nothingThisShow}", $"stalls={_stallsThisShow}");
        }
    }

    /// <summary>"3840x2160: obs64 'Projector - …', 1600x1200: none": what hides each projector now.</summary>
    private string Covers() => string.Join(", ", _host.Windows.Select(w => $"{ScreenOf(w)}: {Controls.WindowOrder.Cover(w) ?? "none"}"
        + (Controls.WindowBounds.WrongPicture(w) is { } drawn ? $" (drawn {drawn.Width}x{drawn.Height})" : "")));

    private static string ScreenOf(Window w)
    {
        var screen = w.Screens.ScreenFromWindow(w);
        return screen is null
            ? $"window {w.ClientSize.Width:0}x{w.ClientSize.Height:0}"
            : $"{screen.Bounds.Width}x{screen.Bounds.Height}@{screen.Scaling * 100:0}%{(w.WindowState == WindowState.FullScreen ? "" : " windowed")}";
    }

    private void DescribeShow()
    {
        var look = _show.ActiveProfile;
        Write("opened", $"screens={string.Join(", ", _host.Windows.Select(ScreenOf))}", $"ontop={string.Join(",", _host.Windows.Select(w => w.Topmost ? "yes" : "no"))}", $"look={look?.Name ?? "-"}", $"size={TextSize.Mode}",
            $"ceiling={TextSize.Ceiling}", $"aspect={DisplayHost.AspectMode}");
    }

    /// <summary>
    /// Off the UI thread, four times a second while a show is open: a post at input priority, and how
    /// long it waited. One still waiting is not posted again, so a long stall is one line with its length.
    /// </summary>
    private void Watch()
    {
        if (Interlocked.CompareExchange(ref _posted, 1, 0) != 0)
        {
            return;
        }

        _postedAt = Stopwatch.GetTimestamp();
        _postedGc = (GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2), GC.GetTotalPauseDuration());
        Dispatcher.UIThread.Post(() => Safe(() =>
        {
            var waited = Stopwatch.GetElapsedTime(_postedAt);
            Volatile.Write(ref _posted, 0);
            if (waited > StallAt && _host.IsOpen)
            {
                _stallsThisShow++;
                Write("stall", $"ms={waited.TotalMilliseconds:0}", GcSince(_postedGc), $"ws={Environment.WorkingSet / (1024 * 1024)}");
            }
        }), DispatcherPriority.Input);
    }

    private bool _inBackground;
    private DateTime _backgroundSince;

    /// <summary>
    /// None of the app's windows has the keyboard (checked 300 ms later: moving between its own
    /// windows passes through none).
    /// </summary>
    private void ActiveChanged()
    {
        DispatcherTimer.RunOnce(() => Safe(() =>
        {
            var active = Application.Current?.ApplicationLifetime is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desktop
                && desktop.Windows.Any(w => w.IsActive);
            if (!active && !_inBackground && _host.IsOpen)
            {
                _inBackground = true;
                _backgroundSince = DateTime.Now;
                Write("background", $"foreground={ForegroundTitle()}", $"over={Covers()}");
            }
            else if (active && _inBackground)
            {
                _inBackground = false;
                Write("foreground", $"after={(DateTime.Now - _backgroundSince).TotalSeconds:0.0}s");
            }
        }), TimeSpan.FromMilliseconds(300));
    }

    // ------------------------------------------------------------------ helpers

    private static bool IsModifier(Key key) => key is Key.LeftShift or Key.RightShift or Key.LeftCtrl or Key.RightCtrl
        or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin or Key.System or Key.None;

    /// <summary>A key that types into a field (digits, letters, punctuation) rather than drives the show.</summary>
    public static bool IsTyping(KeyEventArgs e) =>
        (e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Alt | KeyModifiers.Meta)) == 0
        && e.Key is (>= Key.D0 and <= Key.D9) or (>= Key.NumPad0 and <= Key.NumPad9) or (>= Key.A and <= Key.Z)
            or (>= Key.OemSemicolon and <= Key.OemBackslash) or Key.Delete;

    private static IInputElement? FocusOf(TopLevel top) => top.FocusManager?.GetFocusedElement();

    private static string Where(TopLevel top, IInputElement? focus)
    {
        var window = top switch
        {
            RemoteWidget => "remote",
            AppWindow => "app",
            DisplayWindow => "projector",
            _ => top.GetType().Name,
        };
        return focus is null ? window : $"{window}/{focus.GetType().Name}";
    }

    /// <summary>How long Windows had the key message before the app's code saw it (null elsewhere).</summary>
    private static double? MessageWait()
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        var wait = unchecked(Environment.TickCount - GetMessageTime());
        return wait is >= 0 and < 60_000 ? wait : null;
    }

    private static unsafe string ForegroundTitle()
    {
        if (!OperatingSystem.IsWindows())
        {
            return "?";
        }

        var buffer = stackalloc char[256];
        var length = GetWindowTextW(GetForegroundWindow(), buffer, 256);
        return length > 0 ? new string(buffer, 0, length).Replace('\t', ' ') : "?";
    }

    [LibraryImport("user32.dll")]
    private static partial int GetMessageTime();

    [LibraryImport("user32.dll")]
    private static partial IntPtr GetForegroundWindow();

    [LibraryImport("user32.dll")]
    private static unsafe partial int GetWindowTextW(IntPtr hWnd, char* text, int max);

    private static double Ms(long from, long to) => (to - from) * 1000.0 / Stopwatch.Frequency;

    private static string F(double? ms) => ms is { } v ? v.ToString("0.0", CultureInfo.InvariantCulture) : "-";

    private static string GcSince((int G0, int G1, int G2, TimeSpan Pause) before) =>
        $"gc={GC.CollectionCount(0) - before.G0}/{GC.CollectionCount(1) - before.G1}/{GC.CollectionCount(2) - before.G2}"
        + $"\tpause={(GC.GetTotalPauseDuration() - before.Pause).TotalMilliseconds.ToString("0.0", CultureInfo.InvariantCulture)}";

    /// <summary>The value at <paramref name="p"/> of a sorted list (nearest rank); null when empty.</summary>
    public static double? Percentile(IReadOnlyList<double> sorted, double p) =>
        sorted.Count == 0 ? null : sorted[Math.Clamp((int)Math.Ceiling(p * sorted.Count) - 1, 0, sorted.Count - 1)];

    /// <summary>One line: local time, kind, tab-separated key=value fields.</summary>
    public static string Line(DateTime at, string kind, params string[] fields) =>
        $"{at.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture)}\t{kind}\t{string.Join('\t', fields)}";

    private void Write(string kind, params string[] fields) => Write(DateTime.Now, kind, fields);

    private void Write(DateTime at, string kind, params string[] fields)
    {
        if (!_broken)
        {
            _lines.Writer.TryWrite(Line(at, kind, fields));
        }
    }

    private async Task WriteLinesAsync()
    {
        var batch = new StringBuilder();
        while (await _lines.Reader.WaitToReadAsync())
        {
            batch.Clear();
            while (_lines.Reader.TryRead(out var line))
            {
                batch.Append(line).Append(Environment.NewLine);
            }

            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
                if (File.Exists(_path) && new FileInfo(_path).Length > RollAt)
                {
                    File.Move(_path, Path.ChangeExtension(_path, ".1.log"), overwrite: true);
                }

                await File.AppendAllTextAsync(_path, batch.ToString());
            }
            catch (Exception ex)
            {
                Fail(ex);
                return;
            }
        }
    }

    private void Safe(Action action)
    {
        if (_broken)
        {
            return;
        }

        try
        {
            action();
        }
        catch (Exception ex)
        {
            Fail(ex);
        }
    }

    private void Fail(Exception ex)
    {
        if (!_broken)
        {
            _broken = true;
            ErrorLog.Write("press log", ex);
        }
    }
}
