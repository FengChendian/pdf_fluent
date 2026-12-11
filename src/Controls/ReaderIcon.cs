using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace pdf_fluent.Controls;

/// <summary>The toolbar's 24-unit, round-ended outline icons, adapted from the reference.</summary>
public sealed class ReaderIcon : Control
{
    public static readonly StyledProperty<string> KindProperty =
        AvaloniaProperty.Register<ReaderIcon, string>(nameof(Kind), "Search");
    public static readonly StyledProperty<IBrush?> ForegroundProperty =
        AvaloniaProperty.Register<ReaderIcon, IBrush?>(nameof(Foreground), Brushes.Black);
    public static readonly StyledProperty<bool> FilledProperty =
        AvaloniaProperty.Register<ReaderIcon, bool>(nameof(Filled));

    private static readonly Dictionary<string, Geometry> Icons = new()
    {
        ["Sidebar"] = Geometry.Parse("M5,3 H19 Q21,3 21,5 V19 Q21,21 19,21 H5 Q3,21 3,19 V5 Q3,3 5,3 Z M9,3 V21"),
        ["Search"] = Geometry.Parse("M18,11 A7,7 0 1 1 4,11 A7,7 0 1 1 18,11 M16.5,16.5 L21,21"),
        ["Highlight"] = Geometry.Parse("M9,11 L3,17 V20 H12 L15,17 M22,12 L17.4,16.6 Q16,18 14.6,16.6 L9.4,11.4 Q8,10 9.4,8.6 L14,4"),
        ["Bookmark"] = Geometry.Parse("M19,21 L12,17 L5,21 V5 Q5,3 7,3 H17 Q19,3 19,5 Z"),
        ["Minus"] = Geometry.Parse("M5,12 H19"),
        ["Plus"] = Geometry.Parse("M12,5 V19 M5,12 H19"),
        ["Left"] = Geometry.Parse("M15,18 L9,12 L15,6"),
        ["Right"] = Geometry.Parse("M9,18 L15,12 L9,6"),
        ["Up"] = Geometry.Parse("M6,15 L12,9 L18,15"),
        ["Down"] = Geometry.Parse("M6,9 L12,15 L18,9"),
        ["Close"] = Geometry.Parse("M18,6 L6,18 M6,6 L18,18"),
        ["List"] = Geometry.Parse("M9,6 H21 M9,12 H21 M9,18 H21 M3,6 H4 M3,12 H4 M3,18 H4"),
        ["More"] = Geometry.Parse("M6.6,12 A1.6,1.6 0 1 1 3.4,12 A1.6,1.6 0 1 1 6.6,12 Z M13.6,12 A1.6,1.6 0 1 1 10.4,12 A1.6,1.6 0 1 1 13.6,12 Z M20.6,12 A1.6,1.6 0 1 1 17.4,12 A1.6,1.6 0 1 1 20.6,12 Z"),
    };

    static ReaderIcon() => AffectsRender<ReaderIcon>(KindProperty, ForegroundProperty, FilledProperty);
    public ReaderIcon() { Width = 16; Height = 16; IsHitTestVisible = false; }
    public string Kind { get => GetValue(KindProperty); set => SetValue(KindProperty, value); }
    public IBrush? Foreground { get => GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }
    public bool Filled { get => GetValue(FilledProperty); set => SetValue(FilledProperty, value); }

    public override void Render(DrawingContext context)
    {
        if (!Icons.TryGetValue(Kind, out Geometry? geometry)) return;
        double scale = Math.Min(Bounds.Width, Bounds.Height) / 24;
        using (context.PushTransform(Matrix.CreateScale(scale, scale) *
               Matrix.CreateTranslation((Bounds.Width - 24 * scale) / 2, (Bounds.Height - 24 * scale) / 2)))
            context.DrawGeometry(Filled || Kind == "More" ? Foreground : null,
                Kind == "More" ? null : new Pen(Foreground, 1.8, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), geometry);
    }
}
