using System.Globalization;

namespace OptiLorz;

/// <summary>
/// Langue de l'application. Le texte français écrit dans le code sert de clé : sans traduction, c'est lui qui s'affiche.
/// La langue est choisie une seule fois, au lancement.
/// </summary>
public static class L
{
    public const string French = "fr", English = "en";
    private static Dictionary<string, string>? _words;

    public static string Language { get; private set; } = French;
    public static CultureInfo Culture { get; private set; } = CultureInfo.GetCultureInfo("fr-FR");

    /// <summary>Le français pour un Windows en français, l'anglais pour tous les autres.</summary>
    public static string ForWindows(CultureInfo windows) => windows.TwoLetterISOLanguageName == French ? French : English;

    /// <summary>Une valeur inconnue est ignorée : la langue de Windows décide alors.</summary>
    public static void Start(string? language)
    {
        Language = language is French or English ? language : ForWindows(CultureInfo.CurrentUICulture);
        Culture = CultureInfo.GetCultureInfo(Language == French ? "fr-FR" : "en-GB");
        _words = Language == French ? null : Load();
    }

    /// <summary>Texte simple.</summary>
    public static string T(string french) => _words is { } w && w.TryGetValue(french, out var text) ? text : french;

    /// <summary>Texte avec des valeurs. La clé garde l'emplacement des valeurs : « {0} libérés ».</summary>
    public static string Tf(FormattableString french) =>
        // Un texte sur plusieurs lignes suit les fins de ligne du fichier compilé : la clé, elle, n'en a qu'une sorte.
        string.Format(Culture, T(french.Format.Replace("\r\n", "\n")), french.GetArguments());

    /// <summary>Le dictionnaire est lu dans l'application elle-même. Trois lignes par texte : français, traduction, ligne vide.</summary>
    public static Dictionary<string, string> Load()
    {
        var words = new Dictionary<string, string>(1600);
        using var reader = new StreamReader(typeof(L).Assembly.GetManifestResourceStream("anglais.txt")!);
        while (reader.ReadLine() is { } french)
        {
            if (french.Length == 0 || french[0] == '#') continue;
            words[french.Replace("\\n", "\n")] = reader.ReadLine()!.Replace("\\n", "\n");
        }
        return words;
    }
}
