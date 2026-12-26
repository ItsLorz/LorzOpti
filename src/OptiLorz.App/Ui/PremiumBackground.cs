using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;

namespace OptiLorz.App.Ui;

/// <summary>Lumière du fond. Position et rayon sont des fractions de la fenêtre ; la dérive est une fraction du rayon.</summary>
public sealed record Halo(Color Color, double Strength, Point At, double RadiusX, double RadiusY, Vector Drift, double Seconds);

/// <summary>Couleurs du fond pour un thème : une base très sombre et quatre lumières, dont la dernière éclaire le haut de la fenêtre.</summary>
public sealed record Atmosphere(Color Base, Color Deep, IReadOnlyList<Halo> Halos)
{
    public static Atmosphere Create(Color ground, Color main, Color second, Color top, double strength = 1)
    {
        var deep = Color.FromRgb((byte)(ground.R * 0.62), (byte)(ground.G * 0.62), (byte)(ground.B * 0.66));
        return new(ground, deep,
        [
            // Derrière la jauge de l'Accueil, au centre du contenu
            new(main, 0.44 * strength, new(0.60, 0.24), 0.48, 0.66, new(0.10, 0.09), 18),
            // Coin bas droit : donne du relief au bord des cartes
            new(second, 0.42 * strength, new(1.00, 0.98), 0.50, 0.68, new(-0.12, -0.08), 20),
            // Bas de la barre latérale
            new(second, 0.32 * strength, new(0.00, 0.92), 0.36, 0.60, new(0.09, -0.11), 16),
            // Lueur venue du haut
            new(top, 0.15 * strength, new(0.56, -0.08), 0.42, 0.30, new(-0.08, 0.05), 19)
        ]);
    }
}

/// <summary>
/// Fond d'OptiLorz, entièrement calculé : aucune image, donc net sur tous les écrans.
/// De l'arrière vers l'avant : une base sombre, des lumières douces, une trame de points et un grain très fin qui casse les anneaux des dégradés.
/// Le mouvement ne change que des positions, des échelles et des opacités. Il s'arrête dès que la fenêtre n'est plus au premier plan.
/// </summary>
public sealed class PremiumBackground : FrameworkElement
{
    private const int NoiseSize = 256, DotGap = 28, FramesPerSecond = 12;
    private static readonly Duration ThemeChange = TimeSpan.FromSeconds(0.6);
    private static readonly IEasingFunction Ease = Freeze(new CubicEase { EasingMode = EasingMode.EaseInOut }), Breath = Freeze(new SineEase { EasingMode = EasingMode.EaseInOut });

    public static readonly DependencyProperty AtmosphereProperty = DependencyProperty.Register(nameof(Atmosphere), typeof(Atmosphere), typeof(PremiumBackground),
        new PropertyMetadata(null, (o, e) => ((PremiumBackground)o).Recolor((Atmosphere?)e.OldValue, (Atmosphere?)e.NewValue)));
    public static readonly DependencyProperty IntensityProperty = DependencyProperty.Register(nameof(Intensity), typeof(double), typeof(PremiumBackground),
        new PropertyMetadata(1d, (o, _) => ((PremiumBackground)o).Dim()));
    public static readonly DependencyProperty IsMovingProperty = DependencyProperty.Register(nameof(IsMoving), typeof(bool), typeof(PremiumBackground),
        new PropertyMetadata(false, (o, _) => ((PremiumBackground)o).Move()));

    /// <summary>Couleurs affichées. Un changement se fait en 0,6 s, ou aussitôt sans animations.</summary>
    public Atmosphere? Atmosphere { get => (Atmosphere?)GetValue(AtmosphereProperty); set => SetValue(AtmosphereProperty, value); }
    /// <summary>Force des lumières, de 0 à 1.</summary>
    public double Intensity { get => (double)GetValue(IntensityProperty); set => SetValue(IntensityProperty, value); }
    /// <summary>Respiration lente des lumières. Mise en pause sur place, sans à-coup.</summary>
    public bool IsMoving { get => (bool)GetValue(IsMovingProperty); set => SetValue(IsMovingProperty, value); }

    private sealed record Light(DrawingVisual Visual, RadialGradientBrush Brush, ScaleTransform Breathing, TranslateTransform Drift, ScaleTransform Size, TranslateTransform Place);

    private readonly VisualCollection _layers;
    private readonly DrawingVisual _ground = new(), _veil = new(), _dots = new(), _grain = new();
    private readonly LinearGradientBrush _groundBrush = new() { StartPoint = new(0.2, 0), EndPoint = new(0.6, 1), GradientStops = [new(default, 0), new(default, 1)] };
    private readonly SolidColorBrush _veilBrush = new() { Opacity = 0 };
    private readonly List<Light> _lights = [];
    private readonly List<AnimationClock> _clocks = [];

    public PremiumBackground()
    {
        // Vide d'abord : WPF interroge la collection pendant qu'elle se remplit.
        _layers = new(this);
        IsHitTestVisible = false;
        ClipToBounds = true;
        for (var i = 0; i < 4; i++) _lights.Add(CreateLight());
        _layers.Add(_ground);
        foreach (var light in _lights) _layers.Add(light.Visual);
        _layers.Add(_veil);
        _layers.Add(_dots);
        _layers.Add(_grain);
        // Un point de l'image vaut toujours un point de l'écran.
        RenderOptions.SetBitmapScalingMode(_dots, BitmapScalingMode.NearestNeighbor);
        RenderOptions.SetBitmapScalingMode(_grain, BitmapScalingMode.NearestNeighbor);
    }

    protected override int VisualChildrenCount => _layers.Count;
    protected override Visual GetVisualChild(int index) => _layers[index];

    private static Light CreateLight()
    {
        var brush = new RadialGradientBrush();
        for (var i = 0; i <= Curve.Count - 1; i++) brush.GradientStops.Add(new(default, i / (Curve.Count - 1d)));
        var light = new Light(new(), brush, new(1, 1), new(), new(1, 1), new());
        using (var dc = light.Visual.RenderOpen()) dc.DrawEllipse(brush, null, default, 1, 1);
        light.Visual.Transform = new TransformGroup { Children = [light.Breathing, light.Drift, light.Size, light.Place] };
        return light;
    }

    /// <summary>Courbe en cloche : la lumière s'éteint sans bord visible.</summary>
    internal static IReadOnlyList<double> Curve { get; } = [.. Enumerable.Range(0, 13).Select(i => i / 12d).Select(t => (Math.Exp(-4.2 * t * t) - Math.Exp(-4.2)) / (1 - Math.Exp(-4.2)))];

    // --- Taille

    protected override void OnRenderSizeChanged(SizeChangedInfo info)
    {
        base.OnRenderSizeChanged(info);
        Draw();
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        Draw();
    }

    private void Draw()
    {
        var area = new Rect(RenderSize);
        if (area.Width < 1 || area.Height < 1) return;
        var dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        Fill(_ground, _groundBrush, area);
        Fill(_veil, _veilBrush, area);
        Fill(_dots, Tile(Dots(dpi), dpi), area);
        _dots.OpacityMask = Freeze(new RadialGradientBrush(Color.FromArgb(255, 0, 0, 0), Color.FromArgb(0, 0, 0, 0)) { Center = new(0.6, 0.3), GradientOrigin = new(0.6, 0.3), RadiusX = 0.52, RadiusY = 0.72 });
        Fill(_grain, Tile(Noise, dpi), area);
        Place(Atmosphere);
    }

    private static void Fill(DrawingVisual visual, Brush brush, Rect area)
    {
        using var dc = visual.RenderOpen();
        dc.DrawRectangle(brush, null, area);
    }

    private void Place(Atmosphere? look)
    {
        if (look is null) return;
        foreach (var (light, halo) in _lights.Zip(look.Halos))
        {
            (light.Size.ScaleX, light.Size.ScaleY) = (halo.RadiusX * ActualWidth, halo.RadiusY * ActualHeight);
            (light.Place.X, light.Place.Y) = (halo.At.X * ActualWidth, halo.At.Y * ActualHeight);
        }
    }

    // --- Couleurs

    private void Recolor(Atmosphere? old, Atmosphere? look)
    {
        if (look is null) return;
        // Pas de fondu à l'ouverture : le bon thème est là dès la première image.
        var smooth = old is not null && Motion.IsActive;
        Paint(_groundBrush.GradientStops[0], GradientStop.ColorProperty, look.Base, smooth);
        Paint(_groundBrush.GradientStops[1], GradientStop.ColorProperty, look.Deep, smooth);
        Paint(_veilBrush, SolidColorBrush.ColorProperty, look.Deep, smooth);
        foreach (var (light, halo) in _lights.Zip(look.Halos))
            for (var i = 0; i < Curve.Count; i++)
                Paint(light.Brush.GradientStops[i], GradientStop.ColorProperty, Color.FromArgb((byte)Math.Round(255 * halo.Strength * Curve[i]), halo.Color.R, halo.Color.G, halo.Color.B), smooth);
        Place(look);
    }

    private static void Paint(Animatable target, DependencyProperty property, Color color, bool smooth)
    {
        target.BeginAnimation(property, null);
        var from = (Color)target.GetValue(property);
        target.SetValue(property, color);
        if (smooth && from != color) target.BeginAnimation(property, new ColorAnimation(from, color, ThemeChange, FillBehavior.Stop) { EasingFunction = Ease });
    }

    private void Dim()
    {
        var veil = 1 - Math.Clamp(Intensity, 0, 1);
        if (Motion.IsActive && IsLoaded) _veilBrush.BeginAnimation(Brush.OpacityProperty, new DoubleAnimation(veil, ThemeChange) { EasingFunction = Ease });
        else { _veilBrush.BeginAnimation(Brush.OpacityProperty, null); _veilBrush.Opacity = veil; }
    }

    // --- Mouvement

    private void Move()
    {
        if (!IsMoving) { foreach (var clock in _clocks) clock.Controller!.Pause(); return; }
        if (_clocks.Count > 0) { foreach (var clock in _clocks) clock.Controller!.Resume(); return; }
        if (Atmosphere is not { } look) return;
        foreach (var (light, halo) in _lights.Zip(look.Halos))
        {
            Sway(light.Drift, TranslateTransform.XProperty, 0, halo.Drift.X, halo.Seconds);
            Sway(light.Drift, TranslateTransform.YProperty, 0, halo.Drift.Y, halo.Seconds * 0.9);
            Sway(light.Breathing, ScaleTransform.ScaleXProperty, 1, 1.10, halo.Seconds);
            Sway(light.Breathing, ScaleTransform.ScaleYProperty, 1, 1.10, halo.Seconds);
            Sway(light.Brush, Brush.OpacityProperty, 1, 0.74, halo.Seconds * 0.95);
        }
    }

    /// <summary>Aller et retour complet en <paramref name="seconds"/> secondes, à partir de la position fixe.</summary>
    private void Sway(Animatable target, DependencyProperty property, double from, double to, double seconds)
    {
        var sway = new DoubleAnimation(from, to, TimeSpan.FromSeconds(seconds / 2)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = Breath };
        // Moins d'un point de déplacement par image : 12 images par seconde suffisent, pour un coût minime.
        Timeline.SetDesiredFrameRate(sway, FramesPerSecond);
        var clock = sway.CreateClock();
        target.ApplyAnimationClock(property, clock);
        _clocks.Add(clock);
    }

    // --- Textures calculées

    private static BitmapSource? _noise;
    /// <summary>
    /// Grain très fin, 2,4 % d'opacité au plus. Chaque couleur a son propre tirage : les anneaux de teinte des dégradés disparaissent aussi.
    /// Toujours le même : le fond ne change pas d'une ouverture à l'autre.
    /// </summary>
    internal static BitmapSource Noise => _noise ??= CreateNoise();

    private static BitmapSource CreateNoise()
    {
        var random = new Random(20261227);
        var pixels = new byte[NoiseSize * NoiseSize * 4];
        for (var i = 0; i < pixels.Length; i += 4)
        {
            // Deux tirages par couleur : les valeurs moyennes sont les plus fréquentes, comme un grain de film.
            for (var c = 0; c < 3; c++) pixels[i + c] = (byte)Math.Round((random.NextDouble() + random.NextDouble()) * 3);
            // Couleur prémultipliée : elle ne dépasse jamais son opacité.
            pixels[i + 3] = Math.Max(pixels[i], Math.Max(pixels[i + 1], pixels[i + 2]));
        }
        return Bitmap(pixels, NoiseSize);
    }

    /// <summary>Un point rond par case, dessiné à la taille exacte de l'écran.</summary>
    private static BitmapSource Dots(double dpi)
    {
        var size = (int)Math.Round(DotGap * dpi);
        var pixels = new byte[size * size * 4];
        double center = size / 2, radius = 0.85 * dpi;
        for (var y = 0; y < size; y++)
            for (var x = 0; x < size; x++)
            {
                var distance = Math.Sqrt((x - center) * (x - center) + (y - center) * (y - center));
                var alpha = (byte)Math.Round(255 * 0.13 * Math.Clamp(radius + 0.5 - distance, 0, 1));
                var i = (y * size + x) * 4;
                pixels[i] = pixels[i + 1] = pixels[i + 2] = pixels[i + 3] = alpha;
            }
        return Bitmap(pixels, size);
    }

    private static BitmapSource Bitmap(byte[] pixels, int size) => Freeze(BitmapSource.Create(size, size, 96, 96, PixelFormats.Pbgra32, null, pixels, size * 4));

    private static ImageBrush Tile(BitmapSource image, double dpi) => Freeze(new ImageBrush(image)
    {
        TileMode = TileMode.Tile, Stretch = Stretch.Fill, ViewportUnits = BrushMappingMode.Absolute, Viewport = new(0, 0, image.PixelWidth / dpi, image.PixelHeight / dpi)
    });

    private static T Freeze<T>(T value) where T : Freezable { value.Freeze(); return value; }
}
