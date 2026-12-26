using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using OptiLorz.Core;
using OptiLorz.Models;
using OptiLorz.Services;
using Xunit;

namespace OptiLorz.Tests;

/// <summary>La langue vaut pour toute l'application : ces tests tournent seuls.</summary>
[CollectionDefinition("Langue", DisableParallelization = true)]
public sealed class LanguageCollection;

[Collection("Langue")]
public sealed class LanguageTests : IDisposable
{
    private static readonly Dictionary<string, string> English = L.Load();
    public void Dispose() => L.Start(L.French);

    private static string Source()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !Directory.Exists(Path.Combine(folder.FullName, "src", "OptiLorz.App"))) folder = folder.Parent;
        return Path.Combine(folder!.FullName, "src");
    }

    private static IEnumerable<string> Files(string pattern) => Directory.EnumerateFiles(Source(), pattern, SearchOption.AllDirectories)
        .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar) && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar));

    /// <summary>Lit un texte C# à partir de son premier guillemet et rend la clé : les valeurs deviennent {0}, {1}…</summary>
    private static string Key(string code, int start, bool interpolated)
    {
        var raw = code.AsSpan(start).StartsWith("\"\"\"");
        var (key, values) = (new StringBuilder(), 0);
        for (var i = start + (raw ? 3 : 1); ; i++)
        {
            var c = code[i];
            if (raw ? code.AsSpan(i).StartsWith("\"\"\"") : c == '"') break;
            if (c == '\\' && !raw)
            {
                c = code[++i];
                key.Append(c switch { 'n' => '\n', 't' => '\t', _ => c });
            }
            else if (c == '{' && interpolated)
            {
                var (depth, inText, format) = (1, false, -1);
                for (i++; depth > 0; i++)
                {
                    var d = code[i];
                    if (d == '"') inText = !inText;
                    if (inText) continue;
                    if (d is '(' or '{' or '[') depth++;
                    else if (d is ')' or '}' or ']') depth--;
                    else if (d == ':' && depth == 1 && format < 0) format = i;
                }
                i--;
                key.Append('{').Append(values++).Append(format < 0 ? "" : code[format..i]).Append('}');
            }
            else key.Append(c);
        }
        if (!raw) return key.ToString();
        // Texte sur plusieurs lignes : le retrait commun est retiré, comme le fait le compilateur.
        var lines = key.Replace("\r", "").ToString().Split('\n');
        var indent = lines[^1].Length;
        return string.Join('\n', lines[1..^1].Select(l => l[indent..]));
    }

    private static List<string> CodeKeys()
    {
        var keys = new List<string>();
        foreach (var file in Files("*.cs"))
        {
            var code = File.ReadAllText(file);
            foreach (Match m in Regex.Matches(code, @"\bL\.T(f)?\((\$?)(?="")")) keys.Add(Key(code, m.Index + m.Length, m.Groups[2].Length > 0));
        }
        return keys;
    }

    private static List<string> ScreenKeys() => Files("*.xaml").SelectMany(f => Regex.Matches(File.ReadAllText(f), @"\{ui:Tr '((?:\\.|[^'\\])*)'\}"))
        .Select(m => Regex.Replace(WebUtility.HtmlDecode(m.Groups[1].Value), @"\\(.)", "$1")).ToList();

    [Fact]
    public void EveryTextHasAnEnglishVersion()
    {
        var (code, screens) = (CodeKeys(), ScreenKeys());
        Assert.True(code.Count > 1000, $"{code.Count} textes trouvés dans le code");
        Assert.True(screens.Count > 200, $"{screens.Count} textes trouvés dans les écrans");
        var missing = code.Concat(screens).Where(k => !English.ContainsKey(k)).Distinct().ToList();
        Assert.True(missing.Count == 0, "Sans traduction : " + string.Join(" | ", missing));
    }

    [Theory]
    [InlineData("Sécurisé"), InlineData("Avancé"), InlineData("Ce qu'OptiLorz refuse"), InlineData("Démarrage"), InlineData("Processus"), InlineData("Tâches planifiées")]
    [InlineData("Toutes"), InlineData("Installées"), InlineData("Au démarrage"), InlineData("Peut-être inutiles"), InlineData("Nom"), InlineData("Taille"), InlineData("Date")]
    [InlineData("Violet"), InlineData("Bleu électrique"), InlineData("Cyan"), InlineData("Monochrome")]
    public void FixedNamesAreTranslatedWhenShown(string french) => Assert.True(English.ContainsKey(french));

    [Fact]
    public void ValuesStayInPlace()
    {
        static string Values(string text) => string.Join(' ', Regex.Matches(text, @"\{\d[^}]*\}").Select(m => m.Value).Order(StringComparer.Ordinal));
        Assert.All(English, pair => Assert.Equal(Values(pair.Key), Values(pair.Value)));
        // Un texte collé à un autre garde ses espaces de début et de fin. Seuls les guillemets français en demandent en plus.
        Assert.All(English.Where(p => !p.Key.StartsWith(" »") && !p.Key.EndsWith("« ")), pair => Assert.Equal((pair.Key[0] == ' ', pair.Key[^1] == ' '), (pair.Value[0] == ' ', pair.Value[^1] == ' ')));
    }

    [Fact]
    public void EnglishUsesItsOwnNumbersAndWords()
    {
        L.Start(L.English);
        Assert.Equal("1.5 GB", L.Tf($"{1.5:0.#} Go"));
        Assert.Equal("Texte sans traduction", L.T("Texte sans traduction"));
        var help = ProblemGuide.Explain(ProblemKind.NoNetwork, null)!;
        Assert.Equal("GitHub cannot be reached", help.Title);
        Assert.StartsWith("**OptiLorz report**\nVersion: 2.4.0\n", ProblemGuide.Report("2.4.0", "11", ProblemKind.Unexpected, "x", null, new(2026, 1, 2), null));
        L.Start(L.French);
        Assert.Equal("1,5 Go", L.Tf($"{1.5:0.#} Go"));
        Assert.Equal("GitHub est injoignable", ProblemGuide.Explain(ProblemKind.NoNetwork, null)!.Title);
    }

    [Theory]
    [InlineData("fr-FR", "fr"), InlineData("fr-CA", "fr"), InlineData("en-US", "en"), InlineData("de-DE", "en")]
    public void WindowsDecidesForANewInstallation(string windows, string expected) => Assert.Equal(expected, L.ForWindows(CultureInfo.GetCultureInfo(windows)));

    [Theory]
    [InlineData("{}", "fr")]
    [InlineData("{\"Language\":\"en\"}", "en")]
    [InlineData("{\"Language\":\"fr\"}", "fr")]
    public void AnExistingInstallationNeverChangesLanguageByItself(string settings, string expected)
    {
        var file = Path.GetTempFileName();
        try
        {
            File.WriteAllText(file, settings);
            SettingsService.UseLanguage(file);
            Assert.Equal(expected, L.Language);
        }
        finally { File.Delete(file); }
    }
}
