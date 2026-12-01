using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using SDAHymns.Desktop.ViewModels.Settings;

namespace SDAHymns.Desktop.Views.Settings;

/// <summary>
/// Record timings (design board 13). Space marks the next screen; Esc cancels. Closes with the
/// timing map's JSON on Salvează timpii, null otherwise.
/// </summary>
public partial class RecordTimingsWindow : Window
{
    public RecordTimingsWindow()
    {
        InitializeComponent();
        Header.PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed
                && (e.Source as Avalonia.Visual)?.FindAncestorOfType<Button>(includeSelf: true) is null)
            {
                BeginMoveDrag(e);
            }
        };
        AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        DataContextChanged += (_, _) =>
        {
            if (DataContext is RecordTimingsViewModel vm)
            {
                vm.PropertyChanged += OnViewModelChanged;
            }

            DrawMarks();
        };
        Marks.SizeChanged += (_, _) => DrawMarks();
        Closed += (_, _) => (DataContext as IDisposable)?.Dispose();
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (DataContext is not RecordTimingsViewModel vm)
        {
            return;
        }

        switch (e.Key)
        {
            case Key.Space:
                vm.TapCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.Escape:
                Close(null);
                e.Handled = true;
                break;
        }
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(RecordTimingsViewModel.Marks))
        {
            DrawMarks();
        }
    }

    /// <summary>A tick on the seek bar where each timed screen begins.</summary>
    private void DrawMarks()
    {
        Marks.Children.Clear();
        if (DataContext is not RecordTimingsViewModel vm)
        {
            return;
        }

        var width = Marks.Bounds.Width - 14;
        foreach (var mark in vm.Marks)
        {
            var tick = new Rectangle { Width = 1.5, Height = 10, Fill = this.FindResource("Brush.Text3") as Avalonia.Media.IBrush };
            Canvas.SetLeft(tick, 7 + (mark * width));
            Canvas.SetTop(tick, 5);
            Marks.Children.Add(tick);
        }
    }

    private void Close_Click(object? sender, RoutedEventArgs e) => Close(null);

    private void Save_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is RecordTimingsViewModel { CanSave: true } vm)
        {
            Close(vm.TimingMapJson());
        }
    }
}
