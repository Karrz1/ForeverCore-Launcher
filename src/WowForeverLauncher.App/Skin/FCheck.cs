using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace WowForeverLauncher.App.Skin;

/// <summary>The original's FCheck: a check box drawn from art.checks (a golden tick in a dark box) with an outlined label.</summary>
public sealed class FCheck : Control
{
    public static readonly StyledProperty<bool> IsCheckedProperty = AvaloniaProperty.Register<FCheck, bool>(nameof(IsChecked), defaultBindingMode: Avalonia.Data.BindingMode.TwoWay);
    public static readonly StyledProperty<string?> TextProperty = AvaloniaProperty.Register<FCheck, string?>(nameof(Text), "");

    public static readonly RoutedEvent<RoutedEventArgs> ClickEvent = RoutedEvent.Register<FCheck, RoutedEventArgs>(nameof(Click), RoutingStrategies.Bubble);

    private bool _hover, _keyboardFocus, _pressed;

    static FCheck()
    {
        AffectsRender<FCheck>(IsCheckedProperty, TextProperty, IsEnabledProperty);
        FocusableProperty.OverrideDefaultValue<FCheck>(true);
        CursorProperty.OverrideDefaultValue<FCheck>(new Cursor(StandardCursorType.Hand));
    }

    public bool IsChecked { get => GetValue(IsCheckedProperty); set => SetValue(IsCheckedProperty, value); }
    public string? Text { get => GetValue(TextProperty); set => SetValue(TextProperty, value); }

    /// <summary>Raised after a click or Space toggled <see cref="IsChecked"/>.</summary>
    public event EventHandler<RoutedEventArgs>? Click { add => AddHandler(ClickEvent, value); remove => RemoveHandler(ClickEvent, value); }

    private void Toggle()
    {
        if (!IsEnabled)
            return;
        IsChecked = !IsChecked;
        RaiseEvent(new RoutedEventArgs(ClickEvent, this));
    }

    protected override void OnPointerEntered(PointerEventArgs e)
    {
        _hover = true;
        InvalidateVisual();
        base.OnPointerEntered(e);
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        _hover = false;
        InvalidateVisual();
        base.OnPointerExited(e);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            _keyboardFocus = false;
            _pressed = true;
            Focus();
            e.Pointer.Capture(this);
            e.Handled = true;
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!_pressed)
            return;
        _pressed = false;
        e.Pointer.Capture(null);
        if (new Rect(Bounds.Size).Contains(e.GetPosition(this)))
            Toggle();
        e.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        _pressed = false;
        base.OnPointerCaptureLost(e);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Space)
        {
            Toggle();
            e.Handled = true;
        }
        base.OnKeyDown(e);
    }

    protected override void OnGotFocus(FocusChangedEventArgs e)
    {
        _keyboardFocus = e.NavigationMethod is NavigationMethod.Tab or NavigationMethod.Directional;
        InvalidateVisual();
        base.OnGotFocus(e);
    }

    protected override void OnLostFocus(FocusChangedEventArgs e)
    {
        _keyboardFocus = false;
        InvalidateVisual();
        base.OnLostFocus(e);
    }

    // A compact charcoal box with a bronze fill and a light tick when on, a focus ring for the keyboard, then the label.
    public override void Render(DrawingContext context)
    {
        // the control's hit area is its whole rectangle
        var row = new Rect(Bounds.Size);
        context.DrawRectangle(Brushes.Transparent, null, row);
        CheckArt.DrawIndicator(context, new Point(13, row.Height / 2), IsChecked, _hover, IsFocused && _keyboardFocus, IsEffectivelyEnabled);
        var color = !IsEffectivelyEnabled ? Color.FromRgb(150, 147, 142) : _hover ? Colors.White : Color.FromRgb(229, 222, 212);
        // long translations (French, Spanish) shrink a little, then wrap when the row has room for two lines, before they are cut
        var text = Text ?? "";
        var labelWidth = Math.Max(0, row.Width - 27);
        var size = 13.0;
        while (size > 11 && text.Length > 0 && SkinText.Measure(text, SkinFonts.ReadingFace, size) > labelWidth)
            size -= 0.5;
        var wrap = row.Height >= size * 2.6 && SkinText.Measure(text, SkinFonts.ReadingFace, size) > labelWidth;
        SkinText.Draw(context, text, SkinFonts.ReadingFace, size, color, new Rect(27, 0, labelWidth, row.Height),
            centerVertically: true, wrap: wrap, outline: false);
    }
}
