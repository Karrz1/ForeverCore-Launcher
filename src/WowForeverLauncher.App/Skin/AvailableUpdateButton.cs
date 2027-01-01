using System;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Path = Avalonia.Controls.Shapes.Path;

namespace WowForeverLauncher.App.Skin;

internal sealed class AvailableUpdateButton : Button
{
    private static readonly IBrush Gold = Brush.Parse("#E4C89B");
    private static readonly IBrush PaleGold = Brush.Parse("#FFEBBC");
    private readonly Path _arrow;
    private readonly Ellipse _halo;
    private readonly TextBlock _caption;
    private readonly TextBlock _version;
    private bool _attached, _pulsing;

    public AvailableUpdateButton()
    {
        Width = 244;
        Height = 44;
        Focusable = true;
        IsVisible = false;
        AutomationProperties.SetAutomationId(this, "AvailableUpdate");
        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            VerticalAlignment = VerticalAlignment.Center
        };
        var icon = new Grid { Width = 28, Height = 30 };
        _halo = new Ellipse
        {
            Width = 28, Height = 28,
            Fill = new RadialGradientBrush
            {
                GradientStops =
                {
                    new GradientStop(Color.Parse("#D9E9BB76"), 0),
                    new GradientStop(Color.Parse("#73C3985C"), .46),
                    new GradientStop(Color.Parse("#00C3985C"), 1)
                }
            }
        };
        icon.Children.Add(_halo);
        _arrow = new Path
        {
            Data = Geometry.Parse("M9 1 V11 M4.5 7 L9 11.5 L13.5 7 M1.5 12 V15.5 H16.5 V12"),
            Width = 16, Height = 16, Stretch = Stretch.Uniform, StrokeThickness = 1.5,
            Stroke = PaleGold, VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        icon.Children.Add(_arrow);
        row.Children.Add(icon);
        _caption = new TextBlock
        {
            FontFamily = SkinFonts.Reading, FontSize = 13, MaxWidth = 145,
            Foreground = Gold, FontWeight = FontWeight.SemiBold,
            TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center
        };
        row.Children.Add(_caption);
        _version = new TextBlock
        {
            FontFamily = SkinFonts.Mono, FontSize = 10, Foreground = Brush.Parse("#D2C6B4"),
            MaxWidth = 55, TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center
        };
        row.Children.Add(_version);
        var hitArea = new Grid { Background = Brushes.Transparent };
        hitArea.Children.Add(row);
        Template = new FuncControlTemplate<Button>((_, _) => hitArea);
        Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand);
        FocusAdorner = null;
        GotFocus += (_, _) => _caption.TextDecorations = TextDecorations.Underline;
        LostFocus += (_, _) => _caption.TextDecorations = null;
    }

    public void ShowVersion(string caption, string? version, bool show)
    {
        string number=version ?? "";
        if (_caption.Text!=caption || _version.Text!=number)
        {
            _caption.Text=caption;
            _version.Text=number;
            AutomationProperties.SetName(this,caption+" "+number);
        }
        IsVisible=show;
        SyncPulse();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _attached=true;
        SyncPulse();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _attached=false;
        SyncPulse();
        base.OnDetachedFromVisualTree(e);
    }

    private void SyncPulse()
    {
        bool active=_attached && IsVisible;
        if (active==_pulsing) return;
        _pulsing=active;
        if (active) { ElfClock.Tick+=Pulse; ElfClock.Join(); }
        else { ElfClock.Tick-=Pulse; ElfClock.Leave(); }
    }

    private void Pulse()
    {
        if (!IsEffectivelyVisible) return;
        double wave = .5 + .5 * Math.Sin(ElfClock.Seconds * 1.9);
        bool highlighted = IsPointerOver || IsFocused;
        _halo.Opacity = IsEffectivelyEnabled ? .12 + .88 * wave : 0;
        _arrow.Opacity = highlighted ? 1 : .7 + .3 * wave;
        _caption.Foreground = highlighted ? PaleGold : Gold;
    }
}
