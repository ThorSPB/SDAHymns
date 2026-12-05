using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using SDAHymns.Desktop.ViewModels;

namespace SDAHymns.Desktop.Diagnostics;

/// <summary>
/// The performance audit's driver steps (D25), all logged with their numbers:
/// <list type="bullet">
/// <item><c>perf-keys KEY N GAPMS [LABEL]</c>: N real presses of KEY (pgdn, pgup, right, left, space). Each
/// is timed from the injected key to the handler's start (input), through the handler (everything synchronous
/// on it: the model, every slide view's refit), to the next two frames of the projector. It bounces between
/// the end slide and the title slide so the show never closes. Medians, p95 and maxima at the end.</item>
/// <item><c>perf-mem LABEL</c>: working set, private bytes, GC heap, CPU time, GC counts and pauses.</item>
/// <item><c>perf-gc LABEL</c>: a full blocking GC, then perf-mem (what stays alive).</item>
/// <item><c>perf-idle SECONDS LABEL</c>: CPU used while nothing happens.</item>
/// <item><c>perf-show N1 N2 …</c>: each hymn shown as Enter would, timed to the projector's next frames.</item>
/// <item><c>perf-type TEXT</c>: the field typed into a letter at a time, each timed to the last change of the
/// results (it includes the search's 120 ms pause) and to the second frame after it (the rows laid out).</item>
/// <item><c>perf-search TEXT</c>: the search alone (no UI) for each prefix of TEXT, best of three.</item>
/// <item><c>perf-step STEP …</c>: any other step, timed to the next frames.</item>
/// <item><c>perf-focus display|remote|app|field</c>: which window has the keyboard (field: the remote's field).</item>
/// <item><c>perf-press KEY …</c>: real presses of each key (0-9, enter, escape and the keys above), then the
/// field's text, whether it has the keyboard, and the slide on show.</item>
/// <item><c>perf-size hymn|balanced|slide</c>: the text-size mode.</item>
/// </list>
/// </summary>
public static partial class DevDriver
{
    private static async Task PerfStepAsync(Window window, RemoteWidgetViewModel vm, string[] parts)
    {
        switch (parts[0])
        {
            case "perf-keys":
                await PerfKeysAsync(window, vm, parts[1], int.Parse(parts[2], CultureInfo.InvariantCulture),
                    int.Parse(parts[3], CultureInfo.InvariantCulture), parts.Length > 4 ? string.Join(' ', parts.Skip(4)) : parts[1]);
                break;
            case "perf-mem":
                await Log(Memory(string.Join(' ', parts.Skip(1))));
                break;
            case "perf-gc":
                GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
                GC.WaitForPendingFinalizers();
                GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
                await Log(Memory("after a full GC: " + string.Join(' ', parts.Skip(1))));
                break;
            case "perf-idle":
                await IdleAsync(int.Parse(parts[1], CultureInfo.InvariantCulture), string.Join(' ', parts.Skip(2)));
                break;
            case "perf-show":
                foreach (var number in parts.Skip(1))
                {
                    await PerfShowAsync(window, vm, number);
                }

                break;
            case "perf-type":
                await PerfTypeAsync(window, vm, string.Join(' ', parts.Skip(1)));
                break;
            case "perf-search":
                await PerfSearchAsync(window, vm, string.Join(' ', parts.Skip(1)));
                break;
            case "perf-step":
                var started = PerfProbe.Now;
                await StepAsync(window, vm, parts.Skip(1).ToArray());
                var done = PerfProbe.Now;
                // a step in the main window (opening it, a settings page, the look editor) is timed to its frames
                TopLevel stepTarget = (parts[1] is "open-app" or "settings-page" || parts[1].StartsWith("profile", StringComparison.Ordinal)) && Windows().OfType<Views.AppWindow>().FirstOrDefault() is { } app
                    ? app
                    : Target(window);
                var frame = await NextFrameAsync(stepTarget);
                await Log($"perf-step {string.Join(' ', parts.Skip(1))}: {PerfProbe.Ms(started, done):0.0} ms to run, {PerfProbe.Ms(started, frame):0.0} ms to the next frame");
                break;
            case "perf-blur":
                // the keyboard off the remote's field (its caret stops blinking)
                window.FindControl<Control>("Root")?.Focus();
                break;
            case "perf-hide":
                window.Hide();
                break;
            case "perf-unhide":
                window.Show();
                break;
            case "perf-size":
                // the text-size mode, as Setări › Mărimea sets it: hymn, balanced, slide
                Rendering.TextSize.Set(parts[1], 0);
                await Log($"text size now {Rendering.TextSize.Mode}");
                break;
            case "perf-focus" when parts[1] == "field":
                // the remote's field takes the keyboard, as a click into it or a digit typed anywhere does
                window.Activate();
                (window as Views.RemoteWidget)?.FocusField();
                await Task.Delay(100);
                await Log($"field focused: {FieldFocused(window)}");
                break;
            case "perf-focus":
                (parts[1] switch
                {
                    "display" => Displays().FirstOrDefault(),
                    "app" => Windows().OfType<Views.AppWindow>().FirstOrDefault(),
                    _ => window,
                })?.Activate();
                break;
            case "perf-press":
                // real key presses, one after another (digits, enter, escape, the clicker's keys)
                foreach (var name in parts.Skip(1))
                {
                    var vk = VirtualKey(name);
                    keybd_event(vk, 0, 0, 0);
                    keybd_event(vk, 0, KeyUp, 0);
                    await Task.Delay(120);
                }

                await Task.Delay(200);
                await Log($"pressed {string.Join(' ', parts.Skip(1))}: field \"{vm.Input}\", focused {FieldFocused(window)}, slide {SlideOf(vm)}");
                break;
        }
    }

    private static bool FieldFocused(Window remote) =>
        TopLevel.GetTopLevel(remote)?.FocusManager?.GetFocusedElement() is TextBox;

    private static string SlideOf(RemoteWidgetViewModel vm) =>
        vm.Presentation.CurrentHymn is null ? "none"
        : vm.Presentation.IsOnEndingSlide ? "end"
        : vm.Presentation.IsTitleSlide ? "title"
        : vm.Presentation.SlidePosition.ToString(CultureInfo.InvariantCulture);

    private static IEnumerable<Window> Windows() =>
        (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.Windows ?? [];

    private static List<Views.DisplayWindow> Displays() => Windows().OfType<Views.DisplayWindow>().ToList();

    /// <summary>The window whose frames tell that a slide is on screen: the first projector, else the remote.</summary>
    private static TopLevel Target(Window remote) => (TopLevel?)Displays().FirstOrDefault() ?? remote;

    private static Task<long> NextFrameAsync(TopLevel top)
    {
        var done = new TaskCompletionSource<long>();
        top.RequestAnimationFrame(_ => done.TrySetResult(PerfProbe.Now));
        return done.Task;
    }

    private static byte VirtualKey(string name) => name.ToLowerInvariant() switch
    {
        "pgdn" or "pagedown" => 0x22,
        "pgup" or "pageup" => 0x21,
        "right" => 0x27,
        "left" => 0x25,
        "down" => 0x28,
        "up" => 0x26,
        "space" => 0x20,
        "enter" => 0x0D,
        "escape" or "esc" => 0x1B,
        [var digit] when char.IsAsciiDigit(digit) => (byte)digit,
        _ => throw new ArgumentException($"unknown key {name}"),
    };

    private static bool Backwards(string key) => key is "pgup" or "pageup" or "left" or "up";

    private static string Opposite(string key) => key switch
    {
        "pgdn" or "pagedown" => "pgup",
        "pgup" or "pageup" => "pgdn",
        "right" => "left",
        "left" => "right",
        "down" => "up",
        "up" => "down",
        _ => key,
    };

    private sealed record Press(string Key, string Slide, double Input, double Handler, double Frame1, double Frame2, double Total,
        int Refits, double RefitMs, int Restyles, double RestyleMs, int Gc0, int Gc1, int Gc2, double GcPauseMs,
        double KeyKb, double RestyleKb, double AllocKb, bool Moved);

    private static async Task PerfKeysAsync(Window remote, RemoteWidgetViewModel vm, string firstKey, int count, int gapMs, string label)
    {
        var show = vm.Presentation;
        var key = firstKey;
        var presses = new List<Press>();
        PerfProbe.Active = true;
        try
        {
            for (var i = 0; i < count; i++)
            {
                // Bounce: forward to the end slide, back to the title slide (the next press there would close).
                if (!Backwards(key) && show.IsOnEndingSlide)
                {
                    key = Opposite(key);
                }
                else if (Backwards(key) && show.IsTitleSlide)
                {
                    key = Opposite(key);
                }

                PerfProbe.Reset();
                var (g0, g1, g2) = (GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2));
                var pause = GC.GetTotalPauseDuration();
                var allocated = GC.GetTotalAllocatedBytes(false);
                var was = SlideOf(vm);
                var vk = VirtualKey(key);
                var t0 = PerfProbe.Now;
                keybd_event(vk, 0, 0, 0);
                var waited = Stopwatch.StartNew();
                while (PerfProbe.KeyEnd == 0 && waited.ElapsedMilliseconds < 2000)
                {
                    await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
                }

                keybd_event(vk, 0, KeyUp, 0);
                var top = Target(remote);
                var f1 = await NextFrameAsync(top);
                var f2 = await NextFrameAsync(top);
                var start = PerfProbe.KeyStart == 0 ? t0 : PerfProbe.KeyStart;
                var end = PerfProbe.KeyEnd == 0 ? t0 : PerfProbe.KeyEnd;
                var slide = show.IsOnEndingSlide ? "end" : show.IsTitleSlide ? "title" : show.SlidePosition.ToString(CultureInfo.InvariantCulture);
                presses.Add(new Press(key, slide, PerfProbe.Ms(t0, start), PerfProbe.Ms(start, end), PerfProbe.Ms(end, f1), PerfProbe.Ms(f1, f2),
                    PerfProbe.Ms(t0, f2), PerfProbe.Refits, PerfProbe.RefitMs, PerfProbe.Restyles, PerfProbe.RestyleMs,
                    GC.CollectionCount(0) - g0, GC.CollectionCount(1) - g1, GC.CollectionCount(2) - g2,
                    (GC.GetTotalPauseDuration() - pause).TotalMilliseconds,
                    PerfProbe.KeyBytes / 1024.0, PerfProbe.RestyleBytes / 1024.0, (GC.GetTotalAllocatedBytes(false) - allocated) / 1024.0,
                    SlideOf(vm) != was));
                var p = presses[^1];
                await Log(string.Create(CultureInfo.InvariantCulture,
                    $"press {i + 1} {p.Key} -> {p.Slide}: input {p.Input:0.0} handler {p.Handler:0.0} (refit {p.Refits}x {p.RefitMs:0.0}, restyle {p.Restyles}x {p.RestyleMs:0.0}) frame1 {p.Frame1:0.0} frame2 {p.Frame2:0.0} total {p.Total:0.0} ms; gc {p.Gc0}/{p.Gc1}/{p.Gc2} pause {p.GcPauseMs:0.0}; alloc handler {p.KeyKb:0} KB restyle {p.RestyleKb:0} KB all {p.AllocKb:0} KB"));
                var rest = gapMs - (int)PerfProbe.Ms(t0, PerfProbe.Now);
                if (rest > 0)
                {
                    await Task.Delay(rest);
                }
            }
        }
        finally
        {
            PerfProbe.Active = false;
        }

        static string Stats(IEnumerable<double> values)
        {
            var v = values.OrderBy(x => x).ToList();
            if (v.Count == 0)
            {
                return "-";
            }

            double At(double q) => v[Math.Min(v.Count - 1, (int)Math.Ceiling(q * v.Count) - 1)];
            return string.Create(CultureInfo.InvariantCulture, $"median {At(0.5):0.0} p95 {At(0.95):0.0} max {v[^1]:0.0}");
        }

        var lyrics = presses.Where(p => p.Slide is not ("end" or "title")).ToList();
        await Log($"perf-keys {label} ({presses.Count} presses, {lyrics.Count} onto lyrics, {Displays().Count} projector window(s)):");
        await Log($"  total   {Stats(lyrics.Select(p => p.Total))}");
        await Log($"  input   {Stats(lyrics.Select(p => p.Input))}");
        await Log($"  handler {Stats(lyrics.Select(p => p.Handler))}");
        await Log($"  moved   {presses.Count(p => p.Moved)} of {presses.Count} presses changed the slide");
        await Log($"  refits  {Stats(lyrics.Select(p => p.RefitMs))} ({lyrics.Sum(p => p.Refits)} in all)");
        await Log($"  restyle {Stats(lyrics.Select(p => p.RestyleMs))} ({lyrics.Sum(p => p.Restyles)} in all)");
        await Log($"  frame1  {Stats(lyrics.Select(p => p.Frame1))}");
        await Log($"  frame2  {Stats(lyrics.Select(p => p.Frame2))}");
        await Log($"  gc      {lyrics.Sum(p => p.Gc0)}/{lyrics.Sum(p => p.Gc1)}/{lyrics.Sum(p => p.Gc2)} collections, {lyrics.Sum(p => p.GcPauseMs):0.0} ms paused");
        await Log($"  alloc   all {Stats(lyrics.Select(p => p.AllocKb))} KB; handler {Stats(lyrics.Select(p => p.KeyKb))} KB; restyle {Stats(lyrics.Select(p => p.RestyleKb))} KB");
    }

    private static string Memory(string label)
    {
        using var process = Process.GetCurrentProcess();
        var info = GC.GetGCMemoryInfo();
        const double MB = 1024 * 1024;
        return string.Create(CultureInfo.InvariantCulture,
            $"mem {label}: working set {process.WorkingSet64 / MB:0} MB, private {process.PrivateMemorySize64 / MB:0} MB, gc heap {GC.GetTotalMemory(false) / MB:0.0} MB (committed {info.TotalCommittedBytes / MB:0.0}), cpu {process.TotalProcessorTime.TotalMilliseconds:0} ms, threads {process.Threads.Count}, handles {process.HandleCount}, gc {GC.CollectionCount(0)}/{GC.CollectionCount(1)}/{GC.CollectionCount(2)} pause {GC.GetTotalPauseDuration().TotalMilliseconds:0} ms");
    }

    private static async Task IdleAsync(int seconds, string label)
    {
        using var process = Process.GetCurrentProcess();
        var cpu0 = process.TotalProcessorTime;
        var wall = Stopwatch.StartNew();
        await Task.Delay(TimeSpan.FromSeconds(seconds));
        process.Refresh();
        var used = (process.TotalProcessorTime - cpu0).TotalMilliseconds;
        await Log(string.Create(CultureInfo.InvariantCulture,
            $"idle {label}: {used:0} ms of CPU in {wall.ElapsedMilliseconds} ms = {used * 100 / wall.ElapsedMilliseconds:0.00} % of one core"));
    }

    private static async Task PerfShowAsync(Window remote, RemoteWidgetViewModel vm, string number)
    {
        var opened = Displays().Count > 0;
        vm.Input = number;
        PerfProbe.Active = true;
        PerfProbe.Reset();
        var t0 = PerfProbe.Now;
        try
        {
            await vm.ShowCommand.ExecuteAsync(null);
        }
        finally
        {
            PerfProbe.Active = false;
        }

        var done = PerfProbe.Now;
        var f1 = await NextFrameAsync(Target(remote));
        var f2 = await NextFrameAsync(Target(remote));
        await Log(string.Create(CultureInfo.InvariantCulture,
            $"perf-show {number} ({(opened ? "display open" : "display closed")}): show {PerfProbe.Ms(t0, done):0.0} ms (refit {PerfProbe.Refits}x {PerfProbe.RefitMs:0.0}), frame1 {PerfProbe.Ms(t0, f1):0.0}, frame2 {PerfProbe.Ms(t0, f2):0.0} ms"));
    }

    private static async Task PerfTypeAsync(Window remote, RemoteWidgetViewModel vm, string text)
    {
        vm.Input = "";
        await Task.Delay(300);
        var changes = 0;
        long last = 0;
        void Changed(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
        {
            changes++;
            last = PerfProbe.Now;
        }

        vm.Results.CollectionChanged += Changed;
        try
        {
            var typed = "";
            foreach (var c in text)
            {
                typed += c;
                changes = 0;
                var t0 = PerfProbe.Now;
                vm.Input = typed;
                var set = PerfProbe.Now;
                var waited = Stopwatch.StartNew();
                // the results are filled in one go on the UI thread: settled once nothing changed for 80 ms
                while (waited.ElapsedMilliseconds < 3000 && (changes == 0 || PerfProbe.Ms(last, PerfProbe.Now) < 80))
                {
                    await Task.Delay(5);
                }

                var results = changes == 0 ? t0 : last;
                await NextFrameAsync(remote);
                var f2 = await NextFrameAsync(remote);
                await Log(string.Create(CultureInfo.InvariantCulture,
                    $"perf-type '{typed}': setter {PerfProbe.Ms(t0, set):0.0} ms, results {PerfProbe.Ms(t0, results):0.0} ms ({vm.Results.Count} rows, {changes} changes), frame2 {PerfProbe.Ms(t0, f2):0.0} ms"));
                await Task.Delay(150);
            }
        }
        finally
        {
            vm.Results.CollectionChanged -= Changed;
        }
    }

    private static async Task PerfSearchAsync(Window remote, RemoteWidgetViewModel vm, string text)
    {
        if (remote is not Views.RemoteWidget { Services: { } services })
        {
            return;
        }

        var search = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<SDAHymns.Core.Services.ISearchService>(services);
        for (var n = 1; n <= text.Length; n++)
        {
            var query = text[..n];
            var times = new List<double>();
            var found = 0;
            for (var run = 0; run < 3; run++)
            {
                var t0 = PerfProbe.Now;
                var results = await search.SearchAsync(query, vm.Book?.Slug);
                times.Add(PerfProbe.Ms(t0, PerfProbe.Now));
                found = results.Titles.Count + results.Lyrics.Count;
            }

            await Log(string.Create(CultureInfo.InvariantCulture,
                $"perf-search '{query}': best {times.Min():0.0} ms, first {times[0]:0.0} ms, {found} found"));
        }
    }
}
