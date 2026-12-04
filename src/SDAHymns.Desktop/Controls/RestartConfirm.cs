using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using SDAHymns.Desktop.Localization;
using SDAHymns.Desktop.ViewModels;

namespace SDAHymns.Desktop.Controls;

/// <summary>
/// Repornește on the update chip (SPEC §6 Updates): with the display closed it restarts at once; with
/// it open, a flyout under the chip asks first ("Repornești acum?"), since the projector goes dark until
/// the app is back. Esc or a click elsewhere means later. The remote and the main window share it.
/// </summary>
public static class RestartConfirm
{
    private const double Width = 264;
    private static Flyout? _open;

    /// <summary>"Repornești acum?" is open.</summary>
    public static bool IsOpen => _open is { IsOpen: true };

    /// <summary>
    /// A key from inside the flyout. Its key events also pass through the window it opened from, whose
    /// shortcuts (Enter = show, Space = next) must leave them to the flyout's buttons.
    /// </summary>
    public static bool Owns(object? source) =>
        _open is { IsOpen: true, Content: Visual content } && source is Visual visual
        && (ReferenceEquals(content, visual) || content.IsVisualAncestorOf(visual));

    /// <summary>
    /// A key in either window while "Repornești acum?" is open; true = the window must leave it alone.
    /// Inside the flyout it is its buttons' (Enter / Space press the focused one, Tab moves). From the
    /// window: Esc, Enter and Space mean "later" and nothing else (Enter shows a hymn and Space moves the
    /// slide: never by accident while the question is up); any other key closes it and acts as usual,
    /// like a click elsewhere.
    /// </summary>
    public static bool TakesKey(KeyEventArgs e)
    {
        if (_open is not { IsOpen: true } open)
        {
            return false;
        }

        if (Owns(e.Source))
        {
            return true;
        }

        open.Hide();
        if (e.Key is Key.Escape or Key.Enter or Key.Space)
        {
            e.Handled = true;
            return true;
        }

        return false;
    }
    private const double Inset = 12;

    /// <param name="chip">The chip (or the 28-px icon, or the ⋯ row's button) it opens under.</param>
    /// <param name="within">What it must stay inside (the remote's frame); null = the chip's window.</param>
    public static void Ask(Control chip, UpdateNotice notice, bool displayOpen, Control? within = null)
    {
        Diagnostics.DevDriver.Note($"confirm asked: display {(displayOpen ? "open" : "closed")}, one already open: {IsOpen}");
        if (!displayOpen)
        {
            notice.RestartNowCommand.Execute(null);
            return;
        }

        var flyout = new Flyout { Placement = PlacementMode.BottomEdgeAlignedLeft, ShowMode = FlyoutShowMode.Standard, VerticalOffset = 4 };
        flyout.FlyoutPresenterClasses.Add("ds-confirm");

        // Under the chip, moved left as far as it takes to stay inside the frame (the remote's chip
        // sits 75 px in; 264 from there would hang over its right edge and the screen's).
        if ((within ?? TopLevel.GetTopLevel(chip)) is { } box && chip.TranslatePoint(default, box) is { } at)
        {
            var overflow = at.X + Width - (box.Bounds.Width - Inset);
            if (overflow > 0)
            {
                flyout.HorizontalOffset = -Math.Min(overflow, Math.Max(0, at.X - Inset));
            }
        }

        var later = new Button { Classes = { "secondary" }, Height = 32, Padding = new(12, 0), Content = Strings.Get("update.confirm.later") };
        var restart = new Button { Classes = { "primary" }, Height = 32, Padding = new(12, 0), Content = Strings.Get("update.restart") };
        later.Click += (_, _) => flyout.Hide();
        restart.Click += (_, _) =>
        {
            flyout.Hide();
            notice.RestartNowCommand.Execute(null);
        };
        var content = new Border
        {
            Classes = { "ds", "confirm" },
            Width = Width - 2, // inside the presenter's 1-px border: the body wraps at this width
            Child = new StackPanel
            {
                Spacing = 6,
                Children =
                {
                    new TextBlock { Classes = { "body-strong" }, Text = Strings.Get("update.confirm.title") },
                    new TextBlock { Classes = { "small", "muted" }, Text = Strings.Get("update.confirm.body"), TextWrapping = Avalonia.Media.TextWrapping.Wrap },
                    new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        Spacing = 8,
                        Margin = new(0, 10, 0, 0),
                        HorizontalAlignment = HorizontalAlignment.Right,
                        Children = { later, restart },
                    },
                },
            },
        };

        // Esc means later, and only that: it must not reach the remote (where Esc closes the display).
        content.AddHandler(InputElement.KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                flyout.Hide();
                e.Handled = true;
            }
        }, RoutingStrategies.Tunnel);
        flyout.Opened += (_, _) =>
        {
            _open = flyout;
            Diagnostics.DevDriver.Note("confirm opened");

            // The keyboard stays with the window (the popup is never activated: focusing a button in
            // it is refused), so TakesKey decides what keys do while it is open.
        };
        flyout.Closed += (_, _) =>
        {
            Diagnostics.DevDriver.Note("confirm closed");
            if (ReferenceEquals(_open, flyout))
            {
                _open = null;
            }
        };
        flyout.Content = content;
        flyout.ShowAt(chip);
    }
}
