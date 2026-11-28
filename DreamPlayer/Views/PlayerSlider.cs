using DreamPlayer.Services;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Shapes;

namespace DreamPlayer.Views;

public sealed class PlayerSlider : Slider
{
    private readonly Grid _surface = new() { Background = Ui.Res("DpSurface") };
    private readonly Grid _line = new() { VerticalAlignment = VerticalAlignment.Bottom };
    private readonly Rectangle _track = new() { Fill = Ui.Res("DpBorder") };
    private readonly Rectangle _filled = new() { Fill = Ui.Accent, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly Rectangle _shade = new() { Fill = Ui.Accent, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly Canvas _ticks = new() { IsHitTestVisible = false };
    private readonly TextBlock _caption = new() { Margin = new Thickness(8, 0, 8, 2),
        VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    private bool _hover;
    private bool _volume;
    private bool _ready;
    private uint? _pointer;
    private string _status = "";
    private LogLevel _statusLevel;

    public bool IsVolume
    {
        get => _volume;
        set { _volume = value; if (_ready) Configure(); }
    }

    public bool IsDragging => _pointer.HasValue;
    public event Action<double>? Committed;
    public event Action? DragCanceled;

    public PlayerSlider()
    {
        DefaultStyleKey = typeof(Slider);
        SizeChanged += (_, _) => Draw();
        ValueChanged += (_, _) => Draw();
        IsEnabledChanged += (_, _) => Draw();
    }

    protected override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        if (GetTemplateChild("SurfaceHost") is not Panel host)
            return;
        if (_surface.Parent is Panel former)
            former.Children.Remove(_surface);
        host.Children.Add(_surface);
        _ready = true;
        Configure();
    }

    private void Configure()
    {
        MinHeight = _volume ? 28 : 10;
        ProtectedCursor = InputSystemCursor.Create(_volume ? InputSystemCursorShape.SizeWestEast : InputSystemCursorShape.Hand);
        _surface.Children.Clear();
        _line.Children.Clear();
        _surface.Children.Add(_shade);
        _surface.Children.Add(_line);
        _surface.Children.Add(_ticks);
        _surface.Children.Add(_caption);
        _line.Children.Add(_track);
        _line.Children.Add(_filled);
        _line.Margin = new Thickness(0, 0, 0, _volume ? 0 : 3);
        _line.Height = _volume ? 2 : 1;
        _shade.Visibility = Ui.Visible(_volume);
        _caption.Visibility = Ui.Visible(_volume);
        _caption.FontFamily = Appearance.BodyFont;
        _caption.SetBinding(TextBlock.FontSizeProperty, Appearance.FontBinding(13));
        _ticks.Children.Clear();
        if (_volume)
            for (var i = 1; i < 10; i++)
                _ticks.Children.Add(new Rectangle { Width = 1, Height = 3, Fill = Ui.Res("DpBorder") });
        Draw();
    }

    public void SetStatus(string text, LogLevel level)
    {
        _status = string.Join(" ", text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        _statusLevel = level;
        Draw();
    }

    private void Draw()
    {
        if (!_ready)
            return;
        var active = _hover || IsDragging;
        var span = Maximum - Minimum;
        var width = span > 0 ? Math.Clamp((Value - Minimum) / span, 0, 1) * ActualWidth : 0;
        _filled.Width = width;
        _filled.Opacity = !_volume || active ? 1 : 0.6;
        _shade.Width = width;
        _shade.Opacity = active ? 0.14 : 0.07;
        if (_volume)
        {
            _caption.Text = active || FocusState == FocusState.Keyboard ? $"{Value:0}%" : _status;
            _caption.Foreground = active || FocusState == FocusState.Keyboard ? Ui.Accent : Ui.LevelBrush(_statusLevel);
            for (var i = 0; i < _ticks.Children.Count; i++)
            {
                Canvas.SetLeft(_ticks.Children[i], Math.Floor(ActualWidth * (i + 1) / 10));
                Canvas.SetTop(_ticks.Children[i], Math.Max(0, ActualHeight - 5));
            }
        }
    }

    private void Animate()
    {
        if (!_ready || _volume)
            return;
        var animation = new DoubleAnimation
        {
            To = _hover || IsDragging ? 4 : 1,
            Duration = new Duration(TimeSpan.FromMilliseconds(110)),
            EnableDependentAnimation = true,
        };
        var storyboard = new Storyboard();
        Storyboard.SetTarget(animation, _line);
        Storyboard.SetTargetProperty(animation, "Height");
        storyboard.Children.Add(animation);
        storyboard.Begin();
    }

    protected override void OnPointerEntered(PointerRoutedEventArgs e)
    {
        _hover = true;
        Draw();
        Animate();
    }

    protected override void OnPointerExited(PointerRoutedEventArgs e)
    {
        _hover = false;
        Draw();
        Animate();
    }

    protected override void OnPointerPressed(PointerRoutedEventArgs e)
    {
        if (!IsEnabled || _pointer.HasValue || e.GetCurrentPoint(this).Properties.IsRightButtonPressed)
            return;
        Focus(FocusState.Pointer);
        if (!CapturePointer(e.Pointer))
            return;
        _pointer = e.Pointer.PointerId;
        SetFromPointer(e);
        Draw();
        Animate();
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerRoutedEventArgs e)
    {
        if (_pointer != e.Pointer.PointerId)
            return;
        SetFromPointer(e);
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerRoutedEventArgs e)
    {
        if (_pointer != e.Pointer.PointerId)
            return;
        SetFromPointer(e);
        _pointer = null;
        ReleasePointerCapture(e.Pointer);
        Committed?.Invoke(Value);
        Draw();
        Animate();
        e.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerRoutedEventArgs e)
    {
        if (_pointer != e.Pointer.PointerId)
            return;
        _pointer = null;
        DragCanceled?.Invoke();
        Draw();
        Animate();
    }

    protected override void OnPointerWheelChanged(PointerRoutedEventArgs e)
    {
        if (!_volume || !IsEnabled)
            return;
        Value += Math.Sign(e.GetCurrentPoint(this).Properties.MouseWheelDelta) * AppSettings.Current.VolumeStep;
        e.Handled = true;
    }

    protected override void OnGotFocus(RoutedEventArgs e) { base.OnGotFocus(e); Draw(); }
    protected override void OnLostFocus(RoutedEventArgs e) { base.OnLostFocus(e); Draw(); }

    private void SetFromPointer(PointerRoutedEventArgs e)
    {
        if (ActualWidth <= 0)
            return;
        var fraction = Math.Clamp(e.GetCurrentPoint(this).Position.X / ActualWidth, 0, 1);
        Value = Math.Round(Minimum + fraction * (Maximum - Minimum));
    }
}
