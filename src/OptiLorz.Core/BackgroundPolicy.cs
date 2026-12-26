using System.Text.RegularExpressions;

namespace OptiLorz.Core;

/// <summary>Ce que le Mode Jeu a le droit de freiner ou de fermer pendant une partie. En cas de doute, le programme est laissé tranquille.</summary>
public static partial class BackgroundPolicy
{
    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    // Voix, enregistrement, son, périphériques, ventilateurs, casques VR : les ralentir se verrait ou s'entendrait en jeu.
    [GeneratedRegex(@"discord|teamspeak|ts3client|mumble|\bobs(32|64)?\b|streamlabs|xsplit|medal|outplayed|nvcontainer|nvidia|shadowplay|radeon|amdrs|voicemeeter|voicemod|nahimic|sonar|steelseries|razer|elgato|wavelink|goxlr|equalizer|lghub|logi|icue|corsair|armoury|asus|msi ?center|afterburner|rtss|fancontrol|signalrgb|openrgb|rewasd|ds4windows|joytokey|autohotkey|vrserver|vrcompositor|steamvr|oculus|ovrserver|virtualdesktop|parsec|sunshine|moonlight|nvda|wallpaper(32|64)|\\optilorz\.exe$", Options)]
    private static partial Regex Sensitive();

    [GeneratedRegex(@"vgc|vgtray|vanguard|easy ?anti-?cheat|battleye|beservice|faceit|esea|ricochet|punkbuster|gameguard|xigncode", Options)]
    private static partial Regex AntiCheat();

    // Fermer le lanceur fermerait souvent le jeu lui-même.
    [GeneratedRegex(@"^(steam|steamwebhelper|epicgameslauncher|epicwebhelper|battle\.net|agent|riotclient\w*|eadesktop|ealauncher|origin|ubisoftconnect|upc|uplaywebcore|galaxyclient|xboxpcapp|gamingservices|minecraftlauncher|lunar client|rockstar\w*|launcher)(\.exe)?$", Options)]
    private static partial Regex Launcher();

    [GeneratedRegex(@"\\(app-|v)?\d+(\.\d+)+\\", Options)]
    private static partial Regex VersionFolder();

    private static readonly string Windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows) + "\\";

    private static bool IsUntouchable(string path) =>
        path.Length == 0 || path.StartsWith(Windows, StringComparison.OrdinalIgnoreCase) || AntiCheat().IsMatch(path) || Launcher().IsMatch(Path.GetFileName(path))
        || AppPolicy.GetStartupProtectionReason(Path.GetFileName(path), path) is not null;

    /// <summary>Programme ordinaire, dont la priorité peut être abaissée le temps de la partie.</summary>
    public static bool CanCalm(string path, IEnumerable<string> gamePaths) =>
        !IsUntouchable(path) && !Sensitive().IsMatch(path) && !gamePaths.Any(g => SharesFolder(path, g));

    /// <summary>null si l'utilisateur peut demander la fermeture de ce programme pendant ses parties.</summary>
    public static string? RefuseCloseReason(string path)
    {
        if (!path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return L.T("Choisissez un programme (.exe).");
        if (Path.GetFileName(path).Equals("OptiLorz.exe", StringComparison.OrdinalIgnoreCase)) return L.T("OptiLorz doit rester ouvert pour tout remettre en place.");
        if (Launcher().IsMatch(Path.GetFileName(path))) return L.T("Fermer un lanceur de jeux peut fermer le jeu.");
        if (GameCatalog.All.Any(g => g.Executable.Equals(Path.GetFileName(path), StringComparison.OrdinalIgnoreCase))) return L.T("C'est un jeu.");
        if (IsUntouchable(path)) return L.T("Ce programme est nécessaire à Windows, à votre sécurité ou à un anti-triche.");
        return path.Contains(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase) ? L.T("Une application du Microsoft Store ne peut pas être rouverte automatiquement.") : null;
    }

    /// <summary>Les logiciels qui se mettent à jour changent de dossier à chaque version : le numéro est ignoré.</summary>
    public static bool SameProgram(string a, string b) => Key(a).Equals(Key(b), StringComparison.OrdinalIgnoreCase);

    private static string Key(string path) => VersionFolder().Replace(path, @"\*\");

    /// <summary>Un jeu peut lancer ses propres programmes depuis son dossier ou un sous-dossier.</summary>
    private static bool SharesFolder(string path, string game) =>
        Path.GetDirectoryName(game) is { Length: > 3 } folder && path.StartsWith(folder + "\\", StringComparison.OrdinalIgnoreCase);
}
