using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace WowForeverLauncher.App.Skin;

public enum LampKind { Green = 0, Amber = 1, Red = 2, Off = 3 }

/// <summary>A round lamp with a glow ring, drawn like the original's Lamp(): a radial-lit gem in the state colour (grey when off).</summary>
public sealed class Lamp : Control
{
    public static readonly StyledProperty<LampKind> KindProperty = AvaloniaProperty.Register<Lamp, LampKind>(nameof(Kind), LampKind.Off);
    public static readonly StyledProperty<double> RadiusProperty = AvaloniaProperty.Register<Lamp, double>(nameof(Radius), 4.5);

    /// <summary>Space around the gem for the glow ring.</summary>
    private const double Pad = 4;

    static Lamp()
    {
        AffectsRender<Lamp>(KindProperty, RadiusProperty);
        AffectsMeasure<Lamp>(RadiusProperty);
        IsHitTestVisibleProperty.OverrideDefaultValue<Lamp>(false);
    }

    public LampKind Kind { get => GetValue(KindProperty); set => SetValue(KindProperty, value); }
    public double Radius { get => GetValue(RadiusProperty); set => SetValue(RadiusProperty, value); }

    /// <summary>The lamp is centred on the point you position it at: left/top = centre - <see cref="Offset"/>.</summary>
    public double Offset => Radius + Pad;

    public static Color ColorOf(LampKind kind) => kind switch
    {
        LampKind.Red => Color.FromRgb(214, 57, 42),
        LampKind.Amber => Color.FromRgb(232, 160, 42),
        LampKind.Green => Color.FromRgb(47, 191, 98),
        _ => Color.FromRgb(110, 110, 110),
    };

    protected override Size MeasureOverride(Size availableSize) => new((Radius + Pad) * 2, (Radius + Pad) * 2);

    // A green lamp breathes softly (the shared clock; still while motion is off).
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        ElfClock.Tick += Pulse;
        ElfClock.Join();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        ElfClock.Tick -= Pulse;
        ElfClock.Leave();
        base.OnDetachedFromVisualTree(e);
    }

    private void Pulse()
    {
        if (Kind == LampKind.Green && IsEffectivelyVisible)
            InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        var centre = new Point(Radius + Pad, Radius + Pad);
        Draw(context, centre, Radius, Kind);
    }

    private static readonly IBrush WispCore = SkinPalette.Brush(Color.Parse("#C1ECC4"));
    private static readonly IBrush WispHalo = new RadialGradientBrush
    {
        GradientStops =
        {
            new GradientStop(Color.Parse("#EE81D293"), 0),
            new GradientStop(Color.Parse("#A355B773"), .37),
            new GradientStop(Color.Parse("#0055B773"), 1),
        },
    };

    public static void Draw(DrawingContext dc, Point centre, double r, LampKind kind)
    {
        if (kind == LampKind.Green)
        {
            // green: a soft glowing wisp instead of the gem
            var pulse = .85 + .15 * Math.Sin(ElfClock.Seconds * 1.45);
            using (dc.PushOpacity(pulse))
                dc.DrawEllipse(WispHalo, null, centre, r + 3, r + 3);
            dc.DrawEllipse(WispCore, null, centre, r * .45, r * .45);
            return;
        }
        var color = ColorOf(kind);
        if (kind != LampKind.Off)
            dc.DrawEllipse(null, new Pen(new ImmutableSolidColorBrush(Color.FromArgb(70, color.R, color.G, color.B)), 4), centre, r + 1, r + 1);
        var light = SkinPalette.Mix(color, Colors.White, 0.8);
        var dark = SkinPalette.Mix(color, Colors.Black, 0.45);
        var gradient = new RadialGradientBrush
        {
            Center = new RelativePoint(0.5, 0.5, RelativeUnit.Relative),
            GradientOrigin = new RelativePoint(0.5 - 0.3 / 2, 0.5 - 0.35 / 2, RelativeUnit.Relative),
            RadiusX = RelativeScalar.Parse("50%"),
            RadiusY = RelativeScalar.Parse("50%"),
            GradientStops = [new GradientStop(light, 0), new GradientStop(dark, 1)],
        };
        dc.DrawEllipse(gradient, new Pen(Brushes.Black, 1), centre, r, r);
    }
}
