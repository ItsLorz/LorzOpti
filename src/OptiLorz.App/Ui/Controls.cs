using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace OptiLorz.App.Ui;

/// <summary>Animations de l'interface. Coupées si l'utilisateur ou Windows le demande.</summary>
public static class Motion
{
    public static bool Enabled { get; set { if (field == value) return; field = value; Changed?.Invoke(); } } = true;
    /// <summary>L'option « Animations » vient de changer.</summary>
    public static event Action? Changed;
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

    /// <summary>Panneau et dialogue : s'ouvre en grandissant légèrement.</summary>
    public static readonly DependencyProperty PopProperty = DependencyProperty.RegisterAttached("Pop", typeof(bool), typeof(Motion), new PropertyMetadata(false, OnPop));
    public static void SetPop(DependencyObject o, bool value) => o.SetValue(PopProperty, value);
    public static bool GetPop(DependencyObject o) => (bool)o.GetValue(PopProperty);

    private static void OnPop(DependencyObject o, DependencyPropertyChangedEventArgs e)
    {
        if (o is not FrameworkElement element || e.NewValue is not true) return;
        element.RenderTransformOrigin = new(0.5, 0.5);
        element.Loaded += (_, _) => Grow(element, 0.95, 240);
    }

    /// <summary>Ouverture de la fenêtre.</summary>
    public static void Open(FrameworkElement root)
    {
        if (!IsActive) return;
        root.RenderTransformOrigin = new(0.5, 0.5);
        root.Opacity = 0;
        root.Loaded += (_, _) => { root.Opacity = 1; Fade(root, 320); Grow(root, 0.985, 420); };
    }

    private static void Grow(FrameworkElement element, double from, int milliseconds)
    {
        if (!IsActive) return;
        var scale = new ScaleTransform(from, from);
        element.RenderTransform = scale;
        var grow = new DoubleAnimation(from, 1, TimeSpan.FromMilliseconds(milliseconds)) { EasingFunction = Ease };
        // Sans transformation une fois en place : le texte retrouve toute sa netteté.
        grow.Completed += (_, _) => { if (element.RenderTransform == scale) element.RenderTransform = Transform.Identity; };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(from, 1, TimeSpan.FromMilliseconds(milliseconds)) { EasingFunction = Ease });
    }

    private static void Fade(UIElement element, int milliseconds) =>
        element.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(milliseconds)) { EasingFunction = Ease, FillBehavior = FillBehavior.Stop });

    /// <summary>Notification : arrive depuis le bord droit.</summary>
    public static readonly DependencyProperty SlideInProperty = DependencyProperty.RegisterAttached("SlideIn", typeof(bool), typeof(Motion),
        new PropertyMetadata(false, (o, e) => { if (o is FrameworkElement element && e.NewValue is true) element.Loaded += (_, _) => Appear(element, 0, offsetX: 56); }));
    public static void SetSlideIn(DependencyObject o, bool value) => o.SetValue(SlideInProperty, value);
    public static bool GetSlideIn(DependencyObject o) => (bool)o.GetValue(SlideInProperty);

    public static void Appear(FrameworkElement element, double offset, TimeSpan delay = default, double offsetX = 0)
    {
        if (!IsActive) return;
        var move = new TranslateTransform(offsetX, offset);
        if (offsetX != 0) move.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(offsetX, 0, TimeSpan.FromMilliseconds(380)) { BeginTime = delay, EasingFunction = Ease });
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

/// <summary>Page qui connaît sa place dans la navigation.</summary>
public interface IRanked { int Rank { get; } }

/// <summary>Conteneur de page : elle arrive du côté où se trouve son onglet.</summary>
public sealed class PageHost : ContentControl
{
    protected override void OnContentChanged(object oldContent, object newContent)
    {
        base.OnContentChanged(oldContent, newContent);
        if (newContent is not null) Motion.Appear(this, oldContent is IRanked old && newContent is IRanked page && page.Rank < old.Rank ? -26 : 26);
    }
}

/// <summary>Calque posé sur la fenêtre. Il s'éclaire à l'ouverture et garde son contenu le temps de s'effacer.</summary>
public sealed class Layer : ContentControl
{
    public static readonly DependencyProperty ItemProperty = DependencyProperty.Register(nameof(Item), typeof(object), typeof(Layer), new PropertyMetadata(null, (o, e) => ((Layer)o).Show(e.NewValue)));
    public object? Item { get => GetValue(ItemProperty); set => SetValue(ItemProperty, value); }

    public Layer()
    {
        (Focusable, Visibility) = (false, Visibility.Collapsed);
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Cycle);
    }

    private void Show(object? item)
    {
        if (item is not null)
        {
            var wasHidden = Visibility != Visibility.Visible;
            Content = item;
            (Visibility, IsHitTestVisible) = (Visibility.Visible, true);
            if (wasHidden) Opacity = 0;
            Motion.FadeTo(this, 1, 200);
            return;
        }
        IsHitTestVisible = false;
        if (!Motion.IsActive) { Hide(); return; }
        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(150));
        // Un autre contenu a pu s'ouvrir entre-temps : il reste affiché.
        fade.Completed += (_, _) => { if (Item is null) Hide(); };
        BeginAnimation(OpacityProperty, fade);
    }

    private void Hide()
    {
        BeginAnimation(OpacityProperty, null);
        (Visibility, Content) = (Visibility.Collapsed, null);
    }
}

/// <summary>Voyant d'état : trois battements quand il s'allume, puis plus aucune animation.</summary>
public sealed class LiveDot : FrameworkElement
{
    public static readonly DependencyProperty IsOnProperty = DependencyProperty.Register(nameof(IsOn), typeof(bool), typeof(LiveDot),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender, (o, e) => { if (e.NewValue is true) ((LiveDot)o).Beat(); }));
    private static readonly DependencyProperty WaveProperty = DependencyProperty.Register("Wave", typeof(double), typeof(LiveDot), new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));
    public bool IsOn { get => (bool)GetValue(IsOnProperty); set => SetValue(IsOnProperty, value); }

    public LiveDot() => Width = Height = 12;

    private void Beat()
    {
        if (Motion.IsActive) BeginAnimation(WaveProperty, new DoubleAnimation(0, 1, TimeSpan.FromSeconds(1.1)) { RepeatBehavior = new(3), FillBehavior = FillBehavior.Stop });
    }

    protected override void OnRender(DrawingContext dc)
    {
        var center = new Point(ActualWidth / 2, ActualHeight / 2);
        var fill = (Brush)FindResource(IsOn ? "Good" : "TextMute");
        var wave = (double)GetValue(WaveProperty);
        if (wave > 0)
        {
            dc.PushOpacity(0.5 * (1 - wave));
            dc.DrawEllipse(fill, null, center, 4 + 10 * wave, 4 + 10 * wave);
            dc.Pop();
        }
        dc.DrawEllipse(fill, null, center, 4, 4);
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
            if (shown <= 0.002) return;
            dc.DrawGeometry(null, Round(Stroke), Arc(center, radius, -90, Math.Min(359.9, 360 * shown)));
            Head(dc, At(center, radius, -90 + 360 * shown));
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

    /// <summary>Point lumineux au bout de l'arc.</summary>
    private void Head(DrawingContext dc, Point at)
    {
        dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(60, 255, 255, 255)), null, at, Thickness * 0.78, Thickness * 0.78);
        dc.DrawEllipse(Brushes.White, null, at, Thickness * 0.3, Thickness * 0.3);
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

/// <summary>Texte fixe d'un écran, dans la langue choisie : <c>{ui:Tr 'Réglages'}</c>.</summary>
[MarkupExtensionReturnType(typeof(string))]
public sealed class TrExtension(string text) : MarkupExtension
{
    [ConstructorArgument("text")] public string Text { get; } = text;
    public override object ProvideValue(IServiceProvider services) => L.T(Text);
}

/// <summary>Traduit une valeur fixe au moment de l'afficher : onglet, filtre, titre gardé dans l'historique.</summary>
public sealed class TranslateConverter : IValueConverter
{
    public object Convert(object? value, Type t, object? p, CultureInfo c) => L.T(value?.ToString() ?? "");
    public object ConvertBack(object value, Type t, object? p, CultureInfo c) => throw new NotSupportedException();
}

public static class Format
{
    public static string Bytes(double bytes) => bytes switch
    {
        >= 1024d * 1024 * 1024 * 1024 => L.Tf($"{bytes / (1024d * 1024 * 1024 * 1024):0.##} To"),
        >= 1024d * 1024 * 1024 => L.Tf($"{bytes / (1024d * 1024 * 1024):0.#} Go"),
        >= 1024d * 1024 => L.Tf($"{bytes / (1024d * 1024):0} Mo"),
        >= 1024 => L.Tf($"{bytes / 1024:0} Ko"),
        _ => L.Tf($"{bytes:0} octets")
    };

    /// <summary>En anglais, zéro prend le pluriel.</summary>
    public static string Count(int n, string one, string many) =>
        string.Create(L.Culture, $"{n:N0} {(Math.Abs(n) > 1 || (n == 0 && L.Language != L.French) ? many : one)}");
}
