using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace OptiLorz.App.Ui;

/// <summary>Animations de l'interface. Coupées si l'utilisateur ou Windows le demande.</summary>
public static class Motion
{
    public static bool Enabled { get; set; } = true;
    public static bool IsActive => Enabled && SystemParameters.ClientAreaAnimation;

    private static readonly IEasingFunction Ease = Freeze(new CubicEase { EasingMode = EasingMode.EaseOut });

    /// <summary>Rang d'apparition : l'élément monte et s'éclaire avec un léger décalage par rapport au précédent.</summary>
    public static readonly DependencyProperty RevealProperty = DependencyProperty.RegisterAttached("Reveal", typeof(int), typeof(Motion), new PropertyMetadata(-1, OnReveal));
    public static void SetReveal(DependencyObject o, int value) => o.SetValue(RevealProperty, value);
    public static int GetReveal(DependencyObject o) => (int)o.GetValue(RevealProperty);

    private static void OnReveal(DependencyObject o, DependencyPropertyChangedEventArgs e)
    {
        if (o is FrameworkElement element && (int)e.NewValue >= 0)
            element.Loaded += (_, _) => Appear(element, 14, TimeSpan.FromMilliseconds(Math.Min((int)e.NewValue, 12) * 38));
    }

    public static void Appear(FrameworkElement element, double offset, TimeSpan delay = default)
    {
        if (!IsActive) return;
        var move = new TranslateTransform(0, offset);
        element.RenderTransform = move;
        element.Opacity = 0;
        var fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(260)) { BeginTime = delay, EasingFunction = Ease };
        // L'animation terminée rend la main à la valeur normale, pour ne pas figer l'opacité.
        fade.Completed += (_, _) => { element.BeginAnimation(UIElement.OpacityProperty, null); element.Opacity = 1; };
        element.BeginAnimation(UIElement.OpacityProperty, fade);
        move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(offset, 0, TimeSpan.FromMilliseconds(340)) { BeginTime = delay, EasingFunction = Ease });
    }

    public static void FadeTo(UIElement element, double opacity, int milliseconds = 420)
    {
        if (IsActive) element.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(opacity, TimeSpan.FromMilliseconds(milliseconds)) { EasingFunction = Ease });
        else { element.BeginAnimation(UIElement.OpacityProperty, null); element.Opacity = opacity; }
    }

    public static void Animate(UIElement element, DependencyProperty property, double to, int milliseconds)
    {
        if (IsActive) element.BeginAnimation(property, new DoubleAnimation(to, TimeSpan.FromMilliseconds(milliseconds)) { EasingFunction = Ease });
        else { element.BeginAnimation(property, null); element.SetValue(property, to); }
    }

    public static void Slide(this TranslateTransform move, double y)
    {
        if (IsActive) move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(y, TimeSpan.FromMilliseconds(260)) { EasingFunction = Ease });
        else { move.BeginAnimation(TranslateTransform.YProperty, null); move.Y = y; }
    }

    private static T Freeze<T>(T value) where T : Freezable { value.Freeze(); return value; }
}

/// <summary>Conteneur de page avec transition d'entrée.</summary>
public sealed class PageHost : ContentControl
{
    protected override void OnContentChanged(object oldContent, object newContent)
    {
        base.OnContentChanged(oldContent, newContent);
        if (newContent is not null) Motion.Appear(this, 20);
    }
}

/// <summary>Jauge en arc de 270 degrés, ou anneau complet si IsRing est vrai.</summary>
public sealed class ArcGauge : FrameworkElement
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(nameof(Value), typeof(double), typeof(ArcGauge),
        new PropertyMetadata(0d, (o, e) => Motion.Animate((ArcGauge)o, ShownProperty!, double.IsFinite((double)e.NewValue) ? (double)e.NewValue : 0, 900)));
    private static readonly DependencyProperty ShownProperty = DependencyProperty.Register("Shown", typeof(double), typeof(ArcGauge),
        new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(nameof(Stroke), typeof(Brush), typeof(ArcGauge),
        new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty ThicknessProperty = DependencyProperty.Register(nameof(Thickness), typeof(double), typeof(ArcGauge),
        new FrameworkPropertyMetadata(14d, FrameworkPropertyMetadataOptions.AffectsRender));

    public bool IsRing { get; set; }
    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public Brush Stroke { get => (Brush)GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }
    public double Thickness { get => (double)GetValue(ThicknessProperty); set => SetValue(ThicknessProperty, value); }

    protected override void OnRender(DrawingContext dc)
    {
        var size = Math.Min(ActualWidth, ActualHeight);
        if (size <= Thickness * 2) return;
        var center = new Point(ActualWidth / 2, ActualHeight / 2);
        var radius = size / 2 - Thickness;

        var shown = Math.Clamp((double)GetValue(ShownProperty), 0, 100) / 100;
        var track = Round(new SolidColorBrush(Color.FromArgb(34, 255, 255, 255)));
        if (IsRing)
        {
            dc.DrawEllipse(null, track, center, radius, radius);
            // Un arc de 360 degrés aurait le même départ et la même arrivée : il ne serait pas dessiné.
            if (shown > 0.002) dc.DrawGeometry(null, Round(Stroke), Arc(center, radius, -90, Math.Min(359.9, 360 * shown)));
            return;
        }

        // Graduations fines autour de l'arc.
        var tick = new Pen(new SolidColorBrush(Color.FromArgb(70, 255, 255, 255)), 1);
        for (var i = 0; i <= 54; i++)
        {
            var angle = 135 + i * 5;
            var major = i % 9 == 0;
            dc.DrawLine(tick, At(center, radius + Thickness * 0.62, angle), At(center, radius + Thickness * (major ? 0.98 : 0.78), angle));
        }
        dc.DrawGeometry(null, track, Arc(center, radius, 135, 270));
        if (shown > 0.002) dc.DrawGeometry(null, Round(Stroke), Arc(center, radius, 135, 270 * shown));
    }

    private Pen Round(Brush brush) => new(brush, Thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };

    private static Point At(Point c, double r, double angle) => new(c.X + r * Math.Cos(angle * Math.PI / 180), c.Y + r * Math.Sin(angle * Math.PI / 180));

    private static StreamGeometry Arc(Point c, double r, double start, double sweep)
    {
        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            g.BeginFigure(At(c, r, start), false, false);
            g.ArcTo(At(c, r, start + sweep), new Size(r, r), 0, sweep > 180, SweepDirection.Clockwise, true, false);
        }
        geometry.Freeze();
        return geometry;
    }
}

/// <summary>Historique des dernières mesures, de 0 à 100.</summary>
public sealed class Sparkline : FrameworkElement
{
    public static readonly DependencyProperty ValuesProperty = DependencyProperty.Register(nameof(Values), typeof(IReadOnlyList<double>), typeof(Sparkline),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(nameof(Stroke), typeof(Brush), typeof(Sparkline),
        new FrameworkPropertyMetadata(Brushes.Cyan, FrameworkPropertyMetadataOptions.AffectsRender));

    public const int Capacity = 60;
    public IReadOnlyList<double>? Values { get => (IReadOnlyList<double>?)GetValue(ValuesProperty); set => SetValue(ValuesProperty, value); }
    public Brush Stroke { get => (Brush)GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w < 4 || h < 4) return;
        var grid = new Pen(new SolidColorBrush(Color.FromArgb(22, 255, 255, 255)), 1);
        for (var i = 0; i <= 2; i++) dc.DrawLine(grid, new(0, Math.Round(h * i / 2) + 0.5), new(w, Math.Round(h * i / 2) + 0.5));
        if (Values is not { Count: > 1 } values) return;

        var step = w / (Capacity - 1);
        var points = values.Select((v, i) => new Point(w - (values.Count - 1 - i) * step, 1.5 + (h - 3) * (1 - Math.Clamp(v, 0, 100) / 100))).ToList();
        StreamGeometry Build(bool area)
        {
            var geometry = new StreamGeometry();
            using (var g = geometry.Open())
            {
                g.BeginFigure(area ? new(points[0].X, h) : points[0], area, area);
                g.PolyLineTo(points, !area, true);
                if (area) g.LineTo(new(points[^1].X, h), false, false);
            }
            geometry.Freeze();
            return geometry;
        }
        var fill = Stroke.CloneCurrentValue();
        fill.Opacity = 0.14;
        dc.DrawGeometry(fill, null, Build(true));
        dc.DrawGeometry(null, new Pen(Stroke, 2) { LineJoin = PenLineJoin.Round }, Build(false));
    }
}

/// <summary>
/// Interrupteur dont la position suit l'état réel, pas le clic : il demande l'opération et ne bouge qu'une fois celle-ci faite.
/// Souris, clavier et lecteurs d'écran passent tous par OnToggle.
/// </summary>
public sealed class ConfirmSwitch : CheckBox
{
    protected override void OnToggle()
    {
        if (Command?.CanExecute(CommandParameter) == true) Command.Execute(CommandParameter);
    }

    protected override void OnClick()
    {
        OnToggle();
        RaiseEvent(new RoutedEventArgs(ClickEvent, this));
    }
}

/// <summary>Indicateur de chargement. L'animation s'arrête dès qu'il n'est plus visible.</summary>
public sealed class Spinner : FrameworkElement
{
    public Spinner()
    {
        Width = Height = 22;
        RenderTransformOrigin = new(0.5, 0.5);
        var rotation = new RotateTransform();
        RenderTransform = rotation;
        IsVisibleChanged += (_, _) => rotation.BeginAnimation(RotateTransform.AngleProperty,
            IsVisible ? new DoubleAnimation(0, 360, TimeSpan.FromSeconds(0.9)) { RepeatBehavior = RepeatBehavior.Forever } : null);
    }

    protected override void OnRender(DrawingContext dc)
    {
        var r = Math.Min(ActualWidth, ActualHeight) / 2 - 2;
        if (r <= 0) return;
        var c = new Point(ActualWidth / 2, ActualHeight / 2);
        dc.DrawEllipse(null, new Pen(new SolidColorBrush(Color.FromArgb(50, 255, 255, 255)), 2.5), c, r, r);
        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            g.BeginFigure(new(c.X, c.Y - r), false, false);
            g.ArcTo(new(c.X + r, c.Y), new(r, r), 0, false, SweepDirection.Clockwise, true, false);
        }
        dc.DrawGeometry(null, new Pen((Brush)FindResource("Accent"), 2.5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, geometry);
    }
}

public sealed class HideConverter : IValueConverter
{
    public object Convert(object? value, Type t, object? p, CultureInfo c) => value is true ? Visibility.Collapsed : Visibility.Visible;
    public object ConvertBack(object? value, Type t, object? p, CultureInfo c) => throw new NotSupportedException();
}

/// <summary>Visible si la valeur est non nulle, non vide et différente de zéro. Le paramètre « not » inverse le résultat.</summary>
public sealed class PresenceConverter : IValueConverter
{
    public object Convert(object? value, Type t, object? p, CultureInfo c)
    {
        var present = value switch { null => false, string s => s.Length > 0, int i => i != 0, System.Collections.ICollection l => l.Count > 0, _ => true };
        return present ^ (p as string == "not") ? Visibility.Visible : Visibility.Collapsed;
    }
    public object ConvertBack(object? value, Type t, object? p, CultureInfo c) => throw new NotSupportedException();
}

public sealed class BytesConverter : IValueConverter
{
    public object Convert(object? value, Type t, object? p, CultureInfo c) => Format.Bytes(value switch { long l => l, ulong u => (long)u, int i => i, _ => 0 });
    public object ConvertBack(object? value, Type t, object? p, CultureInfo c) => throw new NotSupportedException();
}

/// <summary>Largeur proportionnelle : [pourcentage, largeur disponible].</summary>
public sealed class PercentWidthConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type t, object? p, CultureInfo c) =>
        values is [double percent, double width, ..] ? Math.Max(0, width * Math.Clamp(percent, 0, 100) / 100) : 0d;
    public object[] ConvertBack(object value, Type[] t, object? p, CultureInfo c) => throw new NotSupportedException();
}

public static class Format
{
    public static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");

    public static string Bytes(double bytes) => bytes switch
    {
        >= 1024d * 1024 * 1024 * 1024 => string.Create(Fr, $"{bytes / (1024d * 1024 * 1024 * 1024):0.##} To"),
        >= 1024d * 1024 * 1024 => string.Create(Fr, $"{bytes / (1024d * 1024 * 1024):0.#} Go"),
        >= 1024d * 1024 => string.Create(Fr, $"{bytes / (1024d * 1024):0} Mo"),
        >= 1024 => string.Create(Fr, $"{bytes / 1024:0} Ko"),
        _ => string.Create(Fr, $"{bytes:0} octets")
    };

    public static string Count(int n, string one, string many) => string.Create(Fr, $"{n:N0} {(Math.Abs(n) > 1 ? many : one)}");
}
