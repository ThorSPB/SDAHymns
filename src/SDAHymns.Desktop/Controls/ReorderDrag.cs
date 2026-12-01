using System.Runtime.CompilerServices;
using System.Windows.Input;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Transformation;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace SDAHymns.Desktop.Controls;

/// <summary>A row moved by dragging: the item, where it was and where it goes (indexes in the list).</summary>
public sealed record ReorderMove(object Item, int From, int To);

/// <summary>
/// Drag to reorder, live: press anywhere on a row (not on its buttons) and move, and the row lifts and
/// follows the pointer while the rows it passes slide out of its way; let go and it settles into the
/// gap, then the list is reordered. Esc puts everything back. Near the list's top or bottom edge the
/// list scrolls. Set <c>c:ReorderDrag.MoveCommand</c> on an ItemsControl; the command gets a
/// <see cref="ReorderMove"/> (D15: replaces the drag-and-drop with a grip and a dotted drop line).
/// </summary>
public static class ReorderDrag
{
    public static readonly AttachedProperty<ICommand?> MoveCommandProperty =
        AvaloniaProperty.RegisterAttached<ItemsControl, ICommand?>("MoveCommand", typeof(ReorderDrag));

    /// <summary>How far the pointer moves before a press becomes a drag (a click stays a click).</summary>
    public const double Threshold = 5;

    private static readonly TimeSpan Slide = TimeSpan.FromMilliseconds(150);
    private static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(130);
    private static readonly ConditionalWeakTable<ItemsControl, Session> Sessions = new();

    static ReorderDrag()
    {
        MoveCommandProperty.Changed.AddClassHandler<ItemsControl>((list, e) =>
        {
            if (e.OldValue is null && e.NewValue is not null)
            {
                list.AddHandler(InputElement.PointerPressedEvent, OnPressed, RoutingStrategies.Bubble);
                list.AddHandler(InputElement.PointerMovedEvent, OnMoved, RoutingStrategies.Bubble);
                list.AddHandler(InputElement.PointerReleasedEvent, OnReleased, RoutingStrategies.Bubble);
                list.AddHandler(InputElement.PointerCaptureLostEvent, OnCaptureLost, RoutingStrategies.Bubble);
            }
        });
    }

    public static ICommand? GetMoveCommand(ItemsControl list) => list.GetValue(MoveCommandProperty);

    public static void SetMoveCommand(ItemsControl list, ICommand? value) => list.SetValue(MoveCommandProperty, value);

    /// <summary>
    /// Where the dragged row lands. Going down, it takes the place of every row below whose middle its
    /// bottom edge has passed; going up, of every row above whose middle its top edge has passed - so
    /// a row steps aside as soon as the dragged one covers half of it. <paramref name="tops"/> and
    /// <paramref name="heights"/> are the rows as laid out before the drag; <paramref name="from"/> is
    /// the dragged one, now with its top at <paramref name="draggedTop"/>.
    /// </summary>
    public static int TargetIndex(IReadOnlyList<double> tops, IReadOnlyList<double> heights, int from, double draggedTop)
    {
        var bottom = draggedTop + heights[from];
        var target = from;
        for (var i = from + 1; i < tops.Count && tops[i] + heights[i] / 2 < bottom; i++)
        {
            target = i;
        }

        if (target != from)
        {
            return target;
        }

        for (var i = from - 1; i >= 0 && tops[i] + heights[i] / 2 > draggedTop; i--)
        {
            target = i;
        }

        return target;
    }

    /// <summary>How far row <paramref name="i"/> moves aside while the dragged row hovers at <paramref name="target"/>.</summary>
    public static double ShiftFor(int i, int from, int target, double draggedHeight) =>
        from < target && i > from && i <= target ? -draggedHeight
        : from > target && i >= target && i < from ? draggedHeight
        : 0;

    // ------------------------------------------------------------------ one drag

    private sealed class Session
    {
        public required ItemsControl List { get; init; }
        public required Panel Panel { get; init; }
        public required Control Row { get; init; }
        public required int From { get; init; }
        public required Point Start { get; init; }
        public required IPointer Pointer { get; init; }
        public bool Dragging { get; set; }
        public List<Control> Rows { get; } = [];
        public List<double> Tops { get; } = [];
        public List<double> Heights { get; } = [];
        public int Target { get; set; }
        public double Offset { get; set; }
        public Point LastInViewer { get; set; }
        public ScrollViewer? Viewer { get; init; }
        public DispatcherTimer? Scroller { get; set; }
        public TopLevel? Top { get; set; }
    }

    private static void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not ItemsControl list || list.ItemsPanelRoot is not Panel panel
            || !e.GetCurrentPoint(list).Properties.IsLeftButtonPressed
            || (e.Source as Visual)?.FindAncestorOfType<Button>(includeSelf: true) is not null
            || RowOf(e.Source as Visual, panel) is not { } row)
        {
            return;
        }

        var from = list.IndexFromContainer(row);
        if (from < 0)
        {
            return;
        }

        Sessions.AddOrUpdate(list, new Session
        {
            List = list,
            Panel = panel,
            Row = row,
            From = from,
            Start = e.GetPosition(panel),
            Pointer = e.Pointer,
            Viewer = list.FindAncestorOfType<ScrollViewer>(),
        });
    }

    private static void OnMoved(object? sender, PointerEventArgs e)
    {
        if (sender is not ItemsControl list || !Sessions.TryGetValue(list, out var s) || e.Pointer != s.Pointer)
        {
            return;
        }

        if (s.Viewer is { } viewer)
        {
            s.LastInViewer = e.GetPosition(viewer);
        }

        var dy = e.GetPosition(s.Panel).Y - s.Start.Y;
        if (!s.Dragging)
        {
            if (Math.Abs(dy) < Threshold)
            {
                return;
            }

            Begin(s);
        }

        Follow(s, dy);
        e.Handled = true;
    }

    private static void OnReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (sender is not ItemsControl list || !Sessions.TryGetValue(list, out var s))
        {
            return;
        }

        Sessions.Remove(list);
        if (s.Dragging)
        {
            e.Handled = true;
            Finish(s, commit: true);
        }
    }

    private static void OnCaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        if (sender is ItemsControl list && Sessions.TryGetValue(list, out var s) && s.Dragging)
        {
            Sessions.Remove(list);
            Finish(s, commit: false);
        }
    }

    /// <summary>The row (the item's container) under a visual.</summary>
    private static Control? RowOf(Visual? visual, Panel panel)
    {
        for (var v = visual; v is not null; v = v.GetVisualParent())
        {
            if (v.GetVisualParent() == panel)
            {
                return v as Control;
            }
        }

        return null;
    }

    private static void Begin(Session s)
    {
        s.Dragging = true;
        s.Pointer.Capture(s.List);
        foreach (var row in s.Panel.Children.OfType<Control>().Where(c => c.IsVisible).OrderBy(c => s.List.IndexFromContainer(c)))
        {
            s.Rows.Add(row);
            s.Tops.Add(row.Bounds.Y);
            s.Heights.Add(row.Bounds.Height);
            row.RenderTransform = TransformOperations.Parse("translateY(0px)");
            if (row != s.Row)
            {
                row.Transitions = [new TransformOperationsTransition { Property = Visual.RenderTransformProperty, Duration = Slide, Easing = new CubicEaseOut() }];
            }
        }

        s.Target = s.From;
        s.Row.ZIndex = 1;
        Lift(s.Row, true);

        // Esc puts everything back.
        s.Top = TopLevel.GetTopLevel(s.List);
        s.Top?.AddHandler(InputElement.KeyDownEvent, OnKey(s), RoutingStrategies.Tunnel);

        if (s.Viewer is not null)
        {
            s.Scroller = new DispatcherTimer(TimeSpan.FromMilliseconds(16), DispatcherPriority.Input, (_, _) => AutoScroll(s));
            s.Scroller.Start();
        }
    }

    private static EventHandler<KeyEventArgs> OnKey(Session s)
    {
        void Handler(object? sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape && s.Dragging)
            {
                e.Handled = true;
                Sessions.Remove(s.List);
                Finish(s, commit: false);
            }
        }

        _keyHandlers.AddOrUpdate(s, Handler);
        return Handler;
    }

    private static readonly ConditionalWeakTable<Session, EventHandler<KeyEventArgs>> _keyHandlers = new();

    /// <summary>The dragged row follows the pointer; the rows it has passed move out of its way.</summary>
    private static void Follow(Session s, double dy)
    {
        var top = s.Tops[s.From];
        var height = s.Heights[s.From];
        var first = s.Tops[0];
        var last = s.Tops[^1] + s.Heights[^1];
        dy = Math.Clamp(dy, first - top, last - height - top);
        s.Offset = dy;
        s.Row.RenderTransform = TransformOperations.Parse($"translateY({dy:0.##}px)");

        var target = TargetIndex(s.Tops, s.Heights, s.From, top + dy);
        if (target == s.Target)
        {
            return;
        }

        s.Target = target;
        for (var i = 0; i < s.Rows.Count; i++)
        {
            if (i != s.From)
            {
                s.Rows[i].RenderTransform = TransformOperations.Parse($"translateY({ShiftFor(i, s.From, target, height):0.##}px)");
            }
        }
    }

    /// <summary>Near the list's top or bottom edge the list scrolls, faster the nearer the pointer.</summary>
    private static void AutoScroll(Session s)
    {
        if (s.Viewer is not { } viewer || !s.Dragging)
        {
            return;
        }

        const double zone = 28;
        var y = s.LastInViewer.Y;
        var speed = y < zone ? -(zone - y) / zone * 10 : y > viewer.Bounds.Height - zone ? (y - (viewer.Bounds.Height - zone)) / zone * 10 : 0;
        if (Math.Abs(speed) < 0.5)
        {
            return;
        }

        var before = viewer.Offset.Y;
        viewer.Offset = viewer.Offset.WithY(Math.Clamp(before + speed, 0, Math.Max(0, viewer.Extent.Height - viewer.Viewport.Height)));
        var moved = viewer.Offset.Y - before;
        if (Math.Abs(moved) > 0.01)
        {
            Follow(s, s.Offset + moved);
        }
    }

    /// <summary>
    /// Let go: the row settles into its gap, then the list is reordered and every row is put back
    /// as laid out, in the same frame, so nothing jumps. Cancelled: everything slides back.
    /// </summary>
    private static void Finish(Session s, bool commit)
    {
        s.Dragging = false;
        s.Scroller?.Stop();
        if (s.Top is { } top && _keyHandlers.TryGetValue(s, out var handler))
        {
            top.RemoveHandler(InputElement.KeyDownEvent, handler);
        }

        if (s.Pointer.Captured == s.List)
        {
            s.Pointer.Capture(null);
        }

        var target = commit ? s.Target : s.From;
        var slot = target > s.From
            ? s.Tops[target] + s.Heights[target] - s.Heights[s.From]
            : s.Tops[target];
        s.Row.Transitions = [new TransformOperationsTransition { Property = Visual.RenderTransformProperty, Duration = Settle, Easing = new CubicEaseOut() }];
        s.Row.RenderTransform = TransformOperations.Parse($"translateY({slot - s.Tops[s.From]:0.##}px)");
        if (!commit)
        {
            foreach (var row in s.Rows.Where(r => r != s.Row))
            {
                row.RenderTransform = TransformOperations.Parse("translateY(0px)");
            }
        }

        DispatcherTimer.RunOnce(() =>
        {
            foreach (var row in s.Rows)
            {
                row.Transitions = null;
                row.RenderTransform = null;
                row.ZIndex = 0;
            }

            Lift(s.Row, false);
            if (commit && target != s.From && s.List.ItemsView.Count > s.From
                && s.List.ItemsView[s.From] is { } item && GetMoveCommand(s.List) is { } command)
            {
                var move = new ReorderMove(item, s.From, target);
                if (command.CanExecute(move))
                {
                    command.Execute(move);
                }
            }
        }, Settle + TimeSpan.FromMilliseconds(10), DispatcherPriority.Render);
    }

    /// <summary>The lifted look is the row's own style (class <c>lifted</c> on the item's root).</summary>
    private static void Lift(Control row, bool on)
    {
        var root = row is ContentPresenter { Child: Control child } ? child : row;
        root.Classes.Set("lifted", on);
    }
}
