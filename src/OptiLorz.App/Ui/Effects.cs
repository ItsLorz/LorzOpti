using System.IO;
using System.Media;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace OptiLorz.App.Ui;

/// <summary>
/// Lumière qui suit la souris sur les cartes. Un seul calque existe à la fois et seule la position du dégradé change :
/// la carte n'est jamais redessinée.
/// </summary>
public sealed class Spotlight : Adorner
{
    public static readonly DependencyProperty OnProperty = DependencyProperty.RegisterAttached("On", typeof(bool), typeof(Spotlight), new PropertyMetadata(false));
    public static void SetOn(DependencyObject o, bool value) => o.SetValue(OnProperty, value);
    public static bool GetOn(DependencyObject o) => (bool)o.GetValue(OnProperty);

    private static Spotlight? _current;
    private readonly AdornerLayer _layer;
    private readonly RadialGradientBrush _fill, _edge;

    private Spotlight(Border card, AdornerLayer layer, Color color) : base(card)
    {
        _layer = layer;
        IsHitTestVisible = false;
        Opacity = 0;
        _fill = Light(color, 0x26, 300);
        _edge = Light(color, 0xD0, 240);
    }

    private static RadialGradientBrush Light(Color c, byte alpha, double radius) =>
        new(Color.FromArgb(alpha, c.R, c.G, c.B), Color.FromArgb(0, c.R, c.G, c.B)) { MappingMode = BrushMappingMode.Absolute, RadiusX = radius, RadiusY = radius };

    public static void Attach(Window window)
    {
        window.PreviewMouseMove += (_, e) => Follow(e);
        window.MouseLeave += (_, _) => Clear();
    }

    private static void Follow(MouseEventArgs e)
    {
        var card = Motion.IsActive ? FindCard(e.OriginalSource as DependencyObject) : null;
        if (!ReferenceEquals(card, _current?.AdornedElement))
        {
            Clear();
            if (card is null || AdornerLayer.GetAdornerLayer(card) is not { } layer) return;
            _current = new(card, layer, (Color)Application.Current.Resources["AccentGlow"]);
            layer.Add(_current);
            Motion.FadeTo(_current, 1, 180);
        }
        if (_current is null) return;
        var position = e.GetPosition(card);
        _current._fill.Center = _current._fill.GradientOrigin = _current._edge.Center = _current._edge.GradientOrigin = position;
    }

    public static void Clear()
    {
        if (_current is not { } old) return;
        _current = null;
        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(Motion.IsActive ? 260 : 0));
        fade.Completed += (_, _) => old._layer.Remove(old);
        old.BeginAnimation(OpacityProperty, fade);
    }

    private static Border? FindCard(DependencyObject? o)
    {
        while (o is not null)
        {
            if (o is Border border && GetOn(border)) return border;
            o = o is Visual ? VisualTreeHelper.GetParent(o) : LogicalTreeHelper.GetParent(o);
        }
        return null;
    }

    protected override void OnRender(DrawingContext dc)
    {
        var radius = ((Border)AdornedElement).CornerRadius.TopLeft;
        var area = new Rect(AdornedElement.RenderSize);
        if (area.Width < 4 || area.Height < 4) return;
        dc.DrawRoundedRectangle(_fill, null, area, radius, radius);
        area.Inflate(-0.75, -0.75);
        dc.DrawRoundedRectangle(null, new Pen(_edge, 1.5), area, radius, radius);
    }
}

/// <summary>Nombre qui défile jusqu'à sa nouvelle valeur. NaN affiche un tiret.</summary>
public sealed class CounterText : TextBlock
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(nameof(Value), typeof(double), typeof(CounterText),
        new PropertyMetadata(double.NaN, (o, _) => ((CounterText)o).Go()));
    private static readonly DependencyProperty ShownProperty = DependencyProperty.Register("Shown", typeof(double), typeof(CounterText),
        new PropertyMetadata(0d, (o, _) => ((CounterText)o).Write()));

    public CounterText() => Text = "–";
    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public int Milliseconds { get; set; } = 700;

    private void Go()
    {
        if (!double.IsNaN(Value)) Motion.Animate(this, ShownProperty, Value, Milliseconds);
        Write();
    }

    private void Write() => Text = double.IsNaN(Value) ? "–" : Math.Round((double)GetValue(ShownProperty)).ToString(L.Culture);
}

/// <summary>Fin d'optimisation : deux ondes lumineuses et quelques confettis, pendant deux secondes.</summary>
public sealed class Celebration : FrameworkElement
{
    private sealed record Piece(double Vx, double Vy, double Size, double Spin, int Color);

    private const double Seconds = 2.1;
    public static readonly DependencyProperty IsPlayingProperty = DependencyProperty.Register(nameof(IsPlaying), typeof(bool), typeof(Celebration),
        new PropertyMetadata(false, (o, e) => { if ((bool)e.NewValue) ((Celebration)o).Play(); else ((Celebration)o).Stop(); }));

    private readonly List<Piece> _pieces = [];
    private Brush[] _colors = [];
    private Color _glow;
    private TimeSpan? _start;
    private double _time;
    private bool _active;

    public Celebration()
    {
        IsHitTestVisible = false;
        Unloaded += (_, _) => Stop();
    }

    public bool IsPlaying { get => (bool)GetValue(IsPlayingProperty); set => SetValue(IsPlayingProperty, value); }

    private void Play()
    {
        if (!Motion.IsActive || _active) return;
        _glow = (Color)Application.Current.Resources["AccentGlow"];
        _colors = [new SolidColorBrush(_glow), (Brush)FindResource("Accent"), (Brush)FindResource(L.T("Cyan")), Brushes.White];
        _pieces.Clear();
        for (var i = 0; i < 64; i++)
        {
            var angle = Random.Shared.NextDouble() * Math.Tau;
            var speed = 160 + Random.Shared.NextDouble() * 330;
            _pieces.Add(new(Math.Cos(angle) * speed, Math.Sin(angle) * speed - 170, 4 + Random.Shared.NextDouble() * 4, Random.Shared.NextDouble() * 720 - 360, i % _colors.Length));
        }
        (_start, _time, _active) = (null, 0, true);
        CompositionTarget.Rendering += OnFrame;
    }

    private void Stop()
    {
        if (!_active) return;
        _active = false;
        CompositionTarget.Rendering -= OnFrame;
        InvalidateVisual();
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        _start ??= now;
        _time = (now - _start.Value).TotalSeconds;
        if (_time >= Seconds) Stop();
        else InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (!_active) return;
        var center = new Point(ActualWidth / 2, ActualHeight / 2);
        for (var i = 0; i < 2; i++)
        {
            var t = Math.Clamp((_time - i * 0.16) / 0.95, 0, 1);
            if (t is <= 0 or >= 1) continue;
            var eased = 1 - Math.Pow(1 - t, 3);
            var radius = 105 + 360 * eased;
            dc.DrawEllipse(null, new Pen(new SolidColorBrush(Color.FromArgb((byte)(190 * (1 - t)), _glow.R, _glow.G, _glow.B)), 10 * (1 - t) + 1), center, radius, radius);
        }
        dc.PushOpacity(Math.Clamp((Seconds - _time) / 0.8, 0, 1));
        // Freinage dans l'air, puis chute douce.
        var travel = (1 - Math.Exp(-1.9 * _time)) / 1.9;
        foreach (var p in _pieces)
        {
            var x = center.X + p.Vx * travel;
            var y = center.Y + p.Vy * travel + 105 * _time * _time;
            dc.PushTransform(new RotateTransform(p.Spin * _time, x, y));
            dc.DrawRoundedRectangle(_colors[p.Color], null, new Rect(x - p.Size / 2, y - p.Size / 4, p.Size, p.Size / 2), 1, 1);
            dc.Pop();
        }
        dc.Pop();
    }
}

/// <summary>Sons courts et discrets, calculés au lancement : aucun fichier audio n'est embarqué.</summary>
public static class Sounds
{
    private const int Rate = 44100;
    public static bool Enabled { get; set; } = true;

    private static readonly Lazy<SoundPlayer> ClickSound = new(() => Build((0, 1150, 0.035, 0.05)));
    private static readonly Lazy<SoundPlayer> OnSound = new(() => Build((0, 620, 0.06, 0.07), (0.055, 930, 0.09, 0.07)));
    private static readonly Lazy<SoundPlayer> OffSound = new(() => Build((0, 780, 0.06, 0.06), (0.055, 520, 0.09, 0.06)));
    private static readonly Lazy<SoundPlayer> SuccessSound = new(() => Build((0, 523.25, 0.5, 0.06), (0.09, 659.25, 0.5, 0.06), (0.18, 783.99, 0.55, 0.06), (0.27, 1046.5, 0.8, 0.06)));

    public static void Attach() => EventManager.RegisterClassHandler(typeof(ButtonBase), ButtonBase.ClickEvent, new RoutedEventHandler((sender, _) =>
    {
        // Les flèches de défilement et les réglettes répètent leur clic : elles restent muettes.
        if (sender is RepeatButton) return;
        if (sender is ToggleButton { IsChecked: { } on } and not ConfirmSwitch) Play(on ? OnSound : OffSound);
        else Click();
    }));

    public static void Click() => Play(ClickSound);
    public static void Success() => Play(SuccessSound);

    /// <summary>Hors du fil de l'interface : l'ouverture du périphérique audio peut prendre un instant.</summary>
    private static void Play(Lazy<SoundPlayer> sound)
    {
        if (Enabled) _ = Task.Run(() => sound.Value.Play());
    }

    private static SoundPlayer Build(params (double Start, double Hz, double Length, double Volume)[] notes)
    {
        var samples = new double[(int)((notes.Max(n => n.Start + n.Length) + 0.02) * Rate)];
        foreach (var n in notes)
        {
            var first = (int)(n.Start * Rate);
            var count = (int)(n.Length * Rate);
            for (var i = 0; i < count; i++)
            {
                var t = i / (double)Rate;
                // Attaque de 3 ms et extinction progressive : pas de claquement.
                var envelope = Math.Min(1, t / 0.003) * Math.Exp(-5 * t / n.Length) * (1 - i / (double)count);
                samples[first + i] += Math.Sin(Math.Tau * n.Hz * t) * envelope * n.Volume;
            }
        }
        var stream = new MemoryStream();
        using (var w = new BinaryWriter(stream, System.Text.Encoding.ASCII, leaveOpen: true))
        {
            w.Write("RIFF"u8); w.Write(36 + samples.Length * 2); w.Write("WAVEfmt "u8);
            w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(Rate); w.Write(Rate * 2); w.Write((short)2); w.Write((short)16);
            w.Write("data"u8); w.Write(samples.Length * 2);
            foreach (var s in samples) w.Write((short)(Math.Clamp(s, -1, 1) * short.MaxValue));
        }
        stream.Position = 0;
        var player = new SoundPlayer(stream);
        player.Load();
        return player;
    }
}
