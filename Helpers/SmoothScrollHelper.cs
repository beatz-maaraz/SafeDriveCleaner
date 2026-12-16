using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace SafeDriveCleaner.Helpers;

/// <summary>
/// Provides smooth pixel-interpolated mouse wheel scrolling across ScrollViewers, DataGrids, and TreeViews.
/// </summary>
public static class SmoothScrollHelper
{
    public static readonly DependencyProperty EnableSmoothScrollProperty =
        DependencyProperty.RegisterAttached(
            "EnableSmoothScroll",
            typeof(bool),
            typeof(SmoothScrollHelper),
            new PropertyMetadata(false, OnEnableChanged));

    public static bool GetEnableSmoothScroll(DependencyObject obj) => (bool)obj.GetValue(EnableSmoothScrollProperty);
    public static void SetEnableSmoothScroll(DependencyObject obj, bool value) => obj.SetValue(EnableSmoothScrollProperty, value);

    private static readonly Dictionary<ScrollViewer, SmoothState> States = new();
    private static bool _renderingHooked;

    private sealed class SmoothState
    {
        public double TargetOffset;
        public double CurrentOffset;
        public bool IsAnimating;
    }

    private static void OnEnableChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not UIElement el) return;

        el.PreviewMouseWheel -= OnPreviewMouseWheel;
        if ((bool)e.NewValue)
        {
            el.PreviewMouseWheel += OnPreviewMouseWheel;
        }
    }

    private static void OnPreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (e.Delta == 0) return;
        var sv = FindScrollViewer(sender as DependencyObject);
        if (sv is null || sv.ScrollableHeight <= 0) return;

        // Leave horizontal wheel tilt or Ctrl+wheel zoom untouched.
        if ((Keyboard.Modifiers & ModifierKeys.Control) != 0) return;

        if (!States.TryGetValue(sv, out var state))
        {
            state = new SmoothState
            {
                CurrentOffset = sv.VerticalOffset,
                TargetOffset = sv.VerticalOffset
            };
            States[sv] = state;
        }
        else if (!state.IsAnimating)
        {
            state.CurrentOffset = sv.VerticalOffset;
            state.TargetOffset = sv.VerticalOffset;
        }

        double step = -(e.Delta / 120.0) * 76.0;
        state.TargetOffset = Math.Clamp(state.TargetOffset + step, 0, sv.ScrollableHeight);
        state.IsAnimating = true;
        EnsureRenderingLoop();

        e.Handled = true;
    }

    private static void EnsureRenderingLoop()
    {
        if (_renderingHooked) return;
        _renderingHooked = true;
        CompositionTarget.Rendering += OnRenderFrame;
    }

    private static void OnRenderFrame(object? sender, EventArgs e)
    {
        List<ScrollViewer>? completed = null;

        foreach (var (sv, state) in States)
        {
            if (!state.IsAnimating || !sv.IsVisible)
            {
                completed ??= [];
                completed.Add(sv);
                continue;
            }

            double diff = state.TargetOffset - state.CurrentOffset;
            if (Math.Abs(diff) < 0.45)
            {
                sv.ScrollToVerticalOffset(state.TargetOffset);
                state.CurrentOffset = state.TargetOffset;
                state.IsAnimating = false;
                completed ??= [];
                completed.Add(sv);
            }
            else
            {
                state.CurrentOffset += diff * 0.28;
                sv.ScrollToVerticalOffset(state.CurrentOffset);
            }
        }

        if (completed is not null)
        {
            foreach (var sv in completed)
            {
                States.Remove(sv);
            }
        }

        if (States.Count == 0 && _renderingHooked)
        {
            CompositionTarget.Rendering -= OnRenderFrame;
            _renderingHooked = false;
        }
    }

    private static ScrollViewer? FindScrollViewer(DependencyObject? root)
    {
        if (root is null) return null;
        if (root is ScrollViewer direct) return direct;

        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var found = FindScrollViewer(VisualTreeHelper.GetChild(root, i));
            if (found is not null) return found;
        }
        return null;
    }
}
