using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using SDAHymns.Core.Models;
using SDAHymns.Desktop.Localization;
using SDAHymns.Desktop.ViewModels;

namespace SDAHymns.Desktop.Views;

/// <summary>
/// The startup update window (D17, SPEC §6 Updates): in the remote's place; downloads, installs and
/// the new version opens the remote. Pornește fără actualizare, a failed download (after 5 s or on
/// Pornește acum) and Alt+F4 all open the current version instead.
/// </summary>
public partial class UpdateWindow : Window
{
    private const double EdgeGap = 6;
    private const int AutoStartSeconds = 5;
    private bool _quiet;
    private DispatcherTimer? _countdown;
    private UpdateNotice? _notice;

    public UpdateWindow()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (_notice is not null)
            {
                _notice.PropertyChanged -= OnNoticeChanged;
            }

            _notice = DataContext as UpdateNotice;
            if (_notice is not null)
            {
                _notice.PropertyChanged += OnNoticeChanged;
            }
        };
    }

    /// <summary>Open the current version now (the update, if it downloads, installs on close).</summary>
    public event Action? StartWithout;

    /// <summary>
    /// Where the remote opens: its saved corner and anchoring, else the working area's bottom-right
    /// corner <see cref="EdgeGap"/> from the edges; the frame kept on the screen.
    /// </summary>
    public void Place(RemoteWidgetSettings remote)
    {
        var saved = remote.PositionX is { } sx && remote.PositionY is { } sy ? new PixelPoint((int)sx, (int)sy) : (PixelPoint?)null;
        var screen = (saved is { } s ? Screens.ScreenFromPoint(s) : null) ?? Screens.Primary;
        if (screen is null)
        {
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            return;
        }

        var (right, bottom) = saved is null ? (true, true) : (remote.AnchorRight, remote.AnchorBottom);
        var scale = screen.Scaling;
        var area = screen.WorkingArea;
        int Px(double dip) => (int)Math.Round(dip * scale, MidpointRounding.AwayFromZero);
        var (frameW, frameH, margin) = (Px(Width - 16), Px(Height - 16), Px(8));
        var corner = saved ?? new PixelPoint(area.Right - Px(EdgeGap), area.Bottom - Px(EdgeGap));

        var left = right ? corner.X - frameW : corner.X;
        var top = bottom ? corner.Y - frameH : corner.Y;
        left = Math.Clamp(left, area.X, Math.Max(area.X, area.Right - frameW));
        top = Math.Clamp(top, area.Y, Math.Max(area.Y, area.Bottom - frameH));
        Position = new PixelPoint(left - margin, top - margin);
    }

    /// <summary>Closed (by any route): closing it again does nothing.</summary>
    public bool IsClosed { get; private set; }

    /// <summary>Close without starting anything (the caller decides what opens next).</summary>
    public void CloseQuietly()
    {
        if (IsClosed)
        {
            return;
        }

        _quiet = true;
        Close();
    }

    /// <summary>The frame fades as it came.</summary>
    public async Task FadeOutAsync()
    {
        Frame.Opacity = 0;
        await Task.Delay(180);
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        Dispatcher.UIThread.Post(() => Frame.Opacity = 1, DispatcherPriority.Render);
        if (_notice?.IsFailed == true)
        {
            StartCountdown();
        }
    }

    private void OnNoticeChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(UpdateNotice.IsFailed) && _notice?.IsFailed == true && IsVisible)
        {
            StartCountdown();
        }
    }

    /// <summary>Failed: "Pornește singură în 5 s", then the current version starts.</summary>
    private void StartCountdown()
    {
        if (_countdown is not null)
        {
            return;
        }

        var left = AutoStartSeconds;
        Countdown.Text = Strings.Format("update.window.autoStart", ("s", left));
        _countdown = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _countdown.Tick += (_, _) =>
        {
            left--;
            if (left <= 0)
            {
                Start();
                return;
            }

            Countdown.Text = Strings.Format("update.window.autoStart", ("s", left));
        };
        _countdown.Start();
    }

    private void Skip_Click(object? sender, RoutedEventArgs e) => Start();

    private void StartNow_Click(object? sender, RoutedEventArgs e) => Start();

    private void Start()
    {
        _countdown?.Stop();
        _notice?.DoNotRestart();
        CloseQuietly();
        StartWithout?.Invoke();
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        IsClosed = true;
        _countdown?.Stop();
        if (_notice is not null)
        {
            _notice.PropertyChanged -= OnNoticeChanged;
        }

        // Closed some other way (Alt+F4): the app must still open.
        if (!_quiet)
        {
            _notice?.DoNotRestart();
            StartWithout?.Invoke();
        }
    }
}
