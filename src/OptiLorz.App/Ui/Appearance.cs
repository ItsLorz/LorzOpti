using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using OptiLorz.Models;

namespace OptiLorz.App.Ui;

public sealed record AccentTheme(string Name, Color Start, Color End, Color Light, Atmosphere Atmosphere)
{
    public Brush Preview { get; } = Gradient(Start, End);

    public static Brush Gradient(Color a, Color b)
    {
        var brush = new LinearGradientBrush(a, b, new Point(0, 0), new Point(1, 1));
        brush.Freeze();
        return brush;
    }
}

public static class Accents
{
    public static IReadOnlyList<AccentTheme> All { get; } =
    [
        // Lueur du haut plus chaude : tirant sur le rose
        new(L.T("Violet"), Rgb(0x7C3AED), Rgb(0x6366F1), Rgb(0xB9A5FF), Atmosphere.Create(Rgb(0x08070F), Rgb(0x7C3AED), Rgb(0x4F46E5), Rgb(0xE9A0D8))),
        new(L.T("Bleu électrique"), Rgb(0x2F6BFF), Rgb(0x0A3FD9), Rgb(0x86AEFF), Atmosphere.Create(Rgb(0x060913), Rgb(0x2563EB), Rgb(0x1D4ED8), Rgb(0x6AA0FF))),
        new(L.T("Cyan"), Rgb(0x0E9FC4), Rgb(0x2F5BFF), Rgb(0x5FE0F7), Atmosphere.Create(Rgb(0x050C12), Rgb(0x06B6D4), Rgb(0x0284C7), Rgb(0x8BE9FA), 0.62)),
        new(L.T("Monochrome"), Rgb(0x6B7080), Rgb(0x3D404C), Rgb(0xE4E6EE), Atmosphere.Create(Rgb(0x09090B), Rgb(0xA1A1AA), Rgb(0x52525B), Rgb(0xD4D4D8), 0.5))
    ];

    /// <summary>Thème affiché. Le fond suit ses changements.</summary>
    public static AccentTheme Current { get; private set; } = All[0];
    public static event Action? Changed;

    public static void Apply(string name)
    {
        var theme = All.FirstOrDefault(a => a.Name == name) ?? All[0];
        var r = Application.Current.Resources;
        r["AccentColor"] = theme.Start;
        r["AccentGlow"] = theme.Light;
        r["Accent"] = Solid(theme.Light);
        r["AccentSoft"] = Solid(Color.FromArgb(0x2E, theme.Light.R, theme.Light.G, theme.Light.B));
        r["AccentGradient"] = theme.Preview;
        // Verre des cartes : la base du thème, à peine éclaircie. Le liseré du haut prend sa couleur.
        var ground = theme.Atmosphere.Base;
        r["Glass"] = Vertical((Alpha(Mix(ground, theme.Light, 0.085), 0xB4), 0), (Alpha(Mix(ground, theme.Light, 0.035), 0xA6), 1));
        r["GlassEdge"] = Vertical((Alpha(theme.Light, 0x70), 0), (Alpha(theme.Light, 0x2A), 0.12), (Color.FromArgb(0x14, 255, 255, 255), 0.45), (Color.FromArgb(0x0D, 255, 255, 255), 1));
        r["SideGlass"] = Vertical((Alpha(Mix(ground, theme.Light, 0.03), 0x8C), 0), (Alpha(ground, 0x70), 1));
        r["SideEdge"] = Vertical((Alpha(theme.Light, 0x3A), 0), (Color.FromArgb(0x14, 255, 255, 255), 0.4), (Color.FromArgb(0x0C, 255, 255, 255), 1));
        r["PanelGlass"] = Solid(Alpha(Mix(ground, theme.Light, 0.055), 0xFA));
        Current = theme;
        Changed?.Invoke();
    }

    private static LinearGradientBrush Vertical(params (Color Color, double At)[] stops)
    {
        var brush = new LinearGradientBrush(new GradientStopCollection(stops.Select(s => new GradientStop(s.Color, s.At))), new Point(0, 0), new Point(0, 1));
        brush.Freeze();
        return brush;
    }

    private static Color Alpha(Color c, byte alpha) => Color.FromArgb(alpha, c.R, c.G, c.B);
    private static Color Mix(Color a, Color b, double part) => Color.FromRgb((byte)(a.R + (b.R - a.R) * part), (byte)(a.G + (b.G - a.G) * part), (byte)(a.B + (b.B - a.B) * part));

    private static SolidColorBrush Solid(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    private static Color Rgb(int v) => Color.FromRgb((byte)(v >> 16), (byte)(v >> 8), (byte)v);
}

public static class BackgroundImage
{
    /// <summary>Image choisie par l'utilisateur, réduite à 4K au plus pour ne pas occuper de mémoire inutile.</summary>
    public static BitmapSource? LoadCustom(string file)
    {
        try
        {
            using var stream = File.OpenRead(file);
            var frame = BitmapFrame.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
            return Read(new Uri(file), Math.Min(3840, frame.PixelWidth));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or FileFormatException or COMException or ArgumentException or OverflowException) { return null; }
    }

    private static BitmapSource? Read(Uri source, int width)
    {
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.UriSource = source;
            image.CacheOption = BitmapCacheOption.OnLoad;
            // Le fichier a pu être remplacé sous le même nom : pas de reprise depuis le cache de WPF.
            (image.DecodePixelWidth, image.CreateOptions) = (width, BitmapCreateOptions.IgnoreImageCache);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or FileFormatException or COMException or ArgumentException or OverflowException) { return null; }
    }
}

/// <summary>Charge les icônes d'applications en arrière-plan, sans bloquer le défilement.</summary>
public static partial class AppIcon
{
    private static readonly Dictionary<string, ImageSource?> Cache = [];
    private static readonly SemaphoreSlim Gate = new(4);

    public static readonly DependencyProperty AppProperty = DependencyProperty.RegisterAttached("App", typeof(InstalledApp), typeof(AppIcon), new PropertyMetadata(null, OnApp));
    public static void SetApp(DependencyObject o, InstalledApp? value) => o.SetValue(AppProperty, value);
    public static InstalledApp? GetApp(DependencyObject o) => (InstalledApp?)o.GetValue(AppProperty);

    private static async void OnApp(DependencyObject o, DependencyPropertyChangedEventArgs e)
    {
        if (o is not Image image) return;
        image.Source = null;
        if (e.NewValue is not InstalledApp { IconSource: { Length: > 0 } source } app) return;
        if (!Cache.TryGetValue(source, out var icon))
        {
            await Gate.WaitAsync();
            try { icon = await Task.Run(() => Load(source, app.Kind)); }
            catch (Exception) { icon = null; }
            finally { Gate.Release(); }
            Cache[source] = icon;
        }
        // Le conteneur a pu être réutilisé pour une autre ligne entre-temps.
        if (ReferenceEquals(GetApp(image), app)) image.Source = icon;
    }

    private static ImageSource? Load(string source, AppKind kind)
    {
        var path = source.Trim().Trim('"');
        var index = 0;
        if (kind == AppKind.Classic && path.LastIndexOf(',') is > 2 and var comma && int.TryParse(path[(comma + 1)..], out index)) path = path[..comma].Trim('"');
        if (kind == AppKind.Store && !File.Exists(path)) path = FindScaledLogo(path) ?? path;
        if (!File.Exists(path) || path.StartsWith(@"\\", StringComparison.Ordinal)) return null;

        if (Path.GetExtension(path).ToLowerInvariant() is ".png" or ".jpg" or ".ico")
        {
            using var stream = File.OpenRead(path);
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.DecodePixelWidth = 64;
            bitmap.StreamSource = stream;
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }
        if (ExtractIconEx(path, index, out var large, 0, 1) == 0 || large == 0) return null;
        try
        {
            var result = Imaging.CreateBitmapSourceFromHIcon(large, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            result.Freeze();
            return result;
        }
        finally { DestroyIcon(large); }
    }

    private static string? FindScaledLogo(string path)
    {
        var directory = Path.GetDirectoryName(path);
        if (directory is null || !Directory.Exists(directory)) return null;
        return Directory.EnumerateFiles(directory, Path.GetFileNameWithoutExtension(path) + ".*" + Path.GetExtension(path))
            .OrderBy(f => f.Contains("contrast", StringComparison.OrdinalIgnoreCase)).ThenByDescending(f => f.Contains("scale-200", StringComparison.OrdinalIgnoreCase)).FirstOrDefault();
    }

    [LibraryImport("shell32.dll", EntryPoint = "ExtractIconExW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint ExtractIconEx(string file, int index, out nint large, nint small, uint count);
    [LibraryImport("user32.dll")][return: MarshalAs(UnmanagedType.Bool)] private static partial bool DestroyIcon(nint icon);
}

public static partial class WindowLook
{
    /// <summary>Coins arrondis et bordure sombre sur Windows 11. Sans effet sur Windows 10.</summary>
    public static void Apply(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        int dark = 1, round = 2;
        _ = DwmSetWindowAttribute(handle, 20, ref dark, sizeof(int));
        _ = DwmSetWindowAttribute(handle, 33, ref round, sizeof(int));
    }

    [LibraryImport("dwmapi.dll")] private static partial int DwmSetWindowAttribute(nint window, uint attribute, ref int value, int size);
}
