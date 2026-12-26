using System.Globalization;
using System.Text.RegularExpressions;
using Xunit;

namespace OptiLorz.Tests;

/// <summary>Lit les couleurs et les lumières dans le code de l'interface, puis calcule la lisibilité au pire moment du mouvement.</summary>
public class BackgroundLookTests
{
    private static string Source(string file)
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !Directory.Exists(Path.Combine(folder.FullName, "src", "OptiLorz.App"))) folder = folder.Parent;
        return File.ReadAllText(Path.Combine(folder!.FullName, "src", "OptiLorz.App", file));
    }

    private static double Number(string text) => double.Parse(text, CultureInfo.InvariantCulture);
    private static double[] Rgb(string hex) => [.. Enumerable.Range(0, 3).Select(i => (double)Convert.ToInt32(hex.Substring(i * 2, 2), 16))];

    private static double Luminance(double[] c)
    {
        static double Linear(double v) => (v /= 255) <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
        return 0.2126 * Linear(c[0]) + 0.7152 * Linear(c[1]) + 0.0722 * Linear(c[2]);
    }

    [Fact]
    public void Smallest_text_stays_readable_on_every_theme()
    {
        const string n = @"(-?[\d.]+)";
        var themes = Regex.Matches(Source("Ui/Appearance.cs"), @"Atmosphere\.Create\(Rgb\(0x(\w{6})\), Rgb\(0x(\w{6})\), Rgb\(0x(\w{6})\), Rgb\(0x(\w{6})\)(?:, ([\d.]+))?\)");
        var halos = Regex.Matches(Source("Ui/PremiumBackground.cs"), $@"new\((main|second|top), {n} \* strength, new\({n}, {n}\), {n}, {n}, new\({n}, {n}\), \d+\)");
        var text = Luminance(Rgb(Regex.Match(Source("Themes/Theme.xaml"), "x:Key=\"TextMute\" Color=\"#(\\w{6})\"").Groups[1].Value));
        Assert.Equal(4, themes.Count);
        Assert.Equal(4, halos.Count);

        foreach (Match theme in themes)
        {
            var strength = theme.Groups[5].Success ? Number(theme.Groups[5].Value) : 1;
            var brightest = 0d;
            for (var move = 0d; move <= 1; move += 0.25)
                for (var y = 0d; y <= 1; y += 0.02)
                    for (var x = 0.2; x <= 1; x += 0.02)
                    {
                        // Les petits textes de l'Accueil sont sous la jauge ; ailleurs, le fond est voilé à 78 %.
                        var home = y > 0.47;
                        var color = Rgb(theme.Groups[1].Value);
                        var deep = color.Select(v => v * 0.62).ToArray();
                        foreach (Match halo in halos)
                        {
                            var v = Enumerable.Range(2, 7).Select(i => Number(halo.Groups[i].Value)).ToArray();
                            var light = Rgb(theme.Groups[halo.Groups[1].Value switch { "main" => 2, "second" => 3, _ => 4 }].Value);
                            var size = 1 + 0.10 * move;
                            var dx = ((x - v[1]) / v[3] - v[5] * move) / size;
                            var dy = ((y - v[2]) / v[4] - v[6] * move) / size;
                            var t = Math.Sqrt(dx * dx + dy * dy);
                            var alpha = t >= 1 ? 0 : v[0] * strength * (1 - 0.26 * move) * (Math.Exp(-4.2 * t * t) - Math.Exp(-4.2)) / (1 - Math.Exp(-4.2));
                            for (var i = 0; i < 3; i++) color[i] += (light[i] - color[i]) * alpha;
                        }
                        // Le grain ajoute 3 niveaux en moyenne.
                        for (var i = 0; i < 3; i++) color[i] = (home ? color[i] : color[i] * 0.78 + deep[i] * 0.22) + 3;
                        brightest = Math.Max(brightest, Luminance(color));
                    }
            var contrast = (text + 0.05) / (brightest + 0.05);
            Assert.True(contrast >= 4.5, $"#{theme.Groups[1].Value} : {contrast:0.00}");
        }
    }

    [Fact]
    public void Background_uses_no_image_file()
    {
        Assert.DoesNotContain("fond OPTILORZ", Source("OptiLorz.App.csproj"));
        Assert.DoesNotContain("pack://", Source("Ui/PremiumBackground.cs"));
        Assert.Contains("PremiumBackground", Source("MainWindow.xaml"));
    }
}
