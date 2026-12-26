using System.Text.RegularExpressions;

namespace OptiLorz.Core;

/// <summary>Règles qui décident quelles applications sont intouchables et lesquelles méritent une suggestion.</summary>
public static partial class AppPolicy
{
    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    private static readonly (string Pattern, string Reason)[] ProtectedPatterns =
    [
        (@"^microsoft edge\b|^microsoftedge|edge webview|win32webview|microsoft\.(microsoft)?edge", L.T("Microsoft Edge et WebView2 sont utilisés par Windows et de nombreux logiciels.")),
        (@"defender|windows security|sechealth|sécurité windows", L.T("Fait partie des protections de Windows.")),
        (@"visual c\+\+|vclibs|redistribu", L.T("Bibliothèque requise par des jeux et des logiciels.")),
        (@"\.net (core |desktop )?(runtime|framework|host|native|sdk)|\.net sdk|windows desktop runtime|asp\.net|net\.native", L.T("Environnement d'exécution requis par d'autres logiciels.")),
        (@"directx|ui\.xaml|windowsappruntime|windows app runtime|winappruntime|xna framework|openal|vulkan run ?time|physx", L.T("Composant partagé requis par des jeux et des applications.")),
        (@"\b(drivers?|pilotes?|chipset|firmware)\b(?! (booster|easy|updater|genius|support))", L.T("Pilote ou composant matériel.")),
        (@"^nvidia\b(?! (app|broadcast|geforce experience))|^amd (software|chipset|ryzen)|^intel(\(r\)|®)|realtek|synaptics|^elan ", L.T("Pilote ou composant matériel.")),
        (@"windowsstore|storepurchase|desktopappinstaller|^microsoft store$", L.T("Nécessaire à l'installation et aux mises à jour des applications.")),
        (@"shellexperience|startmenu|windows\.client|immersivecontrol|cloudexperience|accountscontrol|lockapp|windows\.search|webexperience|languageexperience|gameinput|windowsterminal|heifimage|vp9video|webpimage|av1video|hevcvideo|avcencoder|webmedia|rawimage|mpeg2video", L.T("Composant de Windows ou codec partagé.")),
        (@"xboxidentityprovider|gamingservices|xbox\.tcui|gaming services", L.T("Requis par les jeux du Microsoft Store et du Game Pass.")),
        (@"windows (sdk|software development kit|driver)|update health", L.T("Composant système Microsoft.")),
        (@"application compatibility|applicationcompatibility|ink handwriting|ink\.handwriting|winget\.source|system clr types|microsoft visual studio installer", L.T("Composant partagé de Microsoft.")),
        (@"vanguard|easy ?anti-?cheat|battleye", L.T("Anti-triche exigé par certains de vos jeux. Désinstallable depuis Paramètres Windows si vous n'y jouez plus.")),
        (@"^optilorz", L.T("C'est l'application que vous utilisez."))
    ];

    private static readonly (string Pattern, string Reason)[] UselessPatterns =
    [
        (@"candy ?crush|bubblewitch|marchofempires|hiddencity|farmville|royal ?revolt", L.T("Jeu promotionnel souvent préinstallé avec Windows.")),
        (@"microsoftsolitaire|solitaire & casual", L.T("Jeu préinstallé avec publicités. Utile seulement si vous y jouez.")),
        (@"bingnews|bingfinance|bingsports", L.T("Fil d'actualités préinstallé, également disponible dans un navigateur.")),
        (@"feedbackhub", L.T("Sert uniquement à envoyer des commentaires à Microsoft.")),
        (@"mixedreality|3dviewer|microsoft3d|print3d", L.T("Destiné à la 3D ou aux casques Windows Mixed Reality, rarement utilisés.")),
        (@"microsoft\.gethelp|getstarted|microsoft\.tips", L.T("Guide d'aide préinstallé, remplaçable par le site de Microsoft.")),
        (@"officehub", L.T("Raccourci vers Microsoft 365, sans les logiciels Office eux-mêmes.")),
        (@"clipchamp", L.T("Éditeur vidéo préinstallé. Utile seulement si vous montez des vidéos avec.")),
        (@"skypeapp|^skype\b", L.T("Skype a été arrêté par Microsoft en 2025.")),
        (@"webadvisor|\btoolbar\b|barre d.outils|browser assistant", L.T("Extension souvent ajoutée par l'installation d'un autre logiciel.")),
        (@"driver (booster|easy|updater|genius|support)|drivermax", L.T("Les pilotes proviennent plus sûrement de Windows Update ou du fabricant de votre matériel.")),
        (@"ccleaner|advanced systemcare|pc cleaner|registry cleaner|glary|wise care|mypc ?backup|pc accelerate|reimage|restoro", L.T("Optimiseur tiers : Windows dispose déjà d'un nettoyage, et le nettoyage du registre comporte des risques.")),
        (@"java (8|7|6)( |$)|java\(tm\) (6|7)|adobe flash|^quicktime|silverlight|shockwave", L.T("Technologie ancienne, à conserver uniquement si un logiciel précis la demande."))
    ];

    public static string? GetProtectionReason(string name, string? packageName = null) =>
        Match(ProtectedPatterns, name) ?? (packageName is null ? null : Match(ProtectedPatterns, packageName));

    public static string? GetUselessReason(string name, string? packageName = null) =>
        Match(UselessPatterns, name) ?? (packageName is null ? null : Match(UselessPatterns, packageName));

    /// <summary>
    /// Lanceurs, navigateurs préchargés et assistants qui fonctionnent aussi bien ouverts à la demande. Tout le reste est laissé au choix de l'utilisateur :
    /// messageries, enregistrement, souris et clavier, anti-triche, synchronisation de fichiers.
    /// </summary>
    public static bool CanSkipAtStartup(string name, string command)
    {
        if (GetStartupProtectionReason(name, command) is not null) return false;
        return Regex.IsMatch(command, @"\\(steam|epicgameslauncher|eadesktop|ealauncher|origin|battle\.net|battle\.net launcher|galaxyclient|riotclientservices|ubisoftconnect|upc|lunar client|overwolf|overwolflauncher|curseforge|playnite\.\w+|spotify|deezer|ituneshelper|utorrent|bittorrent|qbittorrent|ccleaner(64)?|skype|canva|creative cloud|ccxprocess|acrotray)\.exe", Options)
            || Regex.IsMatch(name, @"^(googlechromeautolaunch|microsoftedgeautolaunch|braveautolaunch|operaautolaunch)|^opera (gx )?(stable|browser assistant)|^spotifyab\.|^microsoft\.skypeapp", Options);
    }

    /// <summary>Entrées de démarrage qu'OptiLorz refuse de désactiver.</summary>
    public static string? GetStartupProtectionReason(string name, string command)
    {
        var text = name + " " + command;
        if (Regex.IsMatch(text, @"securityhealth|defender|windows security", Options)) return L.T("Protection de Windows.");
        if (Regex.IsMatch(text, @"avast|avgui|bitdefender|kaspersky|\beset\b|norton|mcafee|malwarebytes|sophos|f-secure|avira", Options)) return L.T("Logiciel de sécurité.");
        if (Regex.IsMatch(text, @"rtkaud|realtek|nahimic|waves(svc|maxx)|synaptics|syntp|etdctrl|igfx|igcc", Options)) return L.T("Composant lié à un pilote.");
        if (Regex.IsMatch(text, @"vanguard|vgtray|easy ?anti-?cheat|battleye", Options)) return L.T("Anti-triche : certains jeux refusent de se lancer sans lui.");
        return null;
    }

    /// <summary>Tâches planifiées qu'OptiLorz refuse de modifier. Seules les tâches de logiciels tiers sont concernées.</summary>
    public static string? GetTaskProtectionReason(string path, string author, string action)
    {
        if (!path.StartsWith('\\') || path.Contains("..", StringComparison.Ordinal)) return L.T("Emplacement inattendu.");
        if (path.StartsWith(@"\Microsoft\", StringComparison.OrdinalIgnoreCase) || path.StartsWith(@"\SoftLanding\", StringComparison.OrdinalIgnoreCase)) return L.T("Tâche de Windows.");
        var text = $"{path} {author} {action}";
        if (Regex.IsMatch(text, @"edgeupdate|googleupdat|updater|softwareupdate|mozilla|firefox|brave", Options) && Regex.IsMatch(text, @"edge|google|chrome|mozilla|firefox|brave|opera", Options)) return L.T("Met à jour votre navigateur, donc sa sécurité.");
        if (Regex.IsMatch(text, @"afterburner|fancontrol|armoury|icue", Options)) return L.T("Peut gérer les ventilateurs de votre PC.");
        if (Regex.IsMatch(text, @"onedrive", Options)) return L.T("Synchronise et met à jour vos fichiers OneDrive.");
        if (Regex.IsMatch(text, @"nvidia|nvprofile|nvdriver|\bamd\b|radeon|startcn|startdvr|intel", Options)) return L.T("Composant lié à un pilote.");
        if (Regex.IsMatch(text, @"^\\optilorz", Options)) return L.T("Tâche d'OptiLorz.");
        return GetStartupProtectionReason(path + " " + author, action);
    }

    private static string? Match((string Pattern, string Reason)[] rules, string text)
    {
        foreach (var (pattern, reason) in rules)
            if (Regex.IsMatch(text, pattern, Options)) return reason;
        return null;
    }

    /// <summary>Découpe une commande UninstallString en exécutable et arguments, sans passer par un interpréteur de commandes.</summary>
    public static (string File, string Arguments)? ParseUninstallCommand(string? command)
    {
        if (string.IsNullOrWhiteSpace(command)) return null;
        command = Environment.ExpandEnvironmentVariables(command.Trim());

        // MsiExec /I ouvre souvent la réparation : /X demande explicitement la désinstallation.
        var msi = MsiRegex().Match(command);
        if (msi.Success) return (Path.Combine(Environment.SystemDirectory, "msiexec.exe"), "/X" + msi.Groups[1].Value);

        string file, args;
        if (command.StartsWith('"'))
        {
            var end = command.IndexOf('"', 1);
            if (end < 0) return null;
            file = command[1..end];
            args = command[(end + 1)..].Trim();
        }
        else
        {
            var exe = command.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            if (exe < 0) return null;
            file = command[..(exe + 4)];
            args = command[(exe + 4)..].Trim();
        }

        // Un désinstalleur officiel n'a pas à passer par un interpréteur de scripts.
        var leaf = Path.GetFileName(file).ToLowerInvariant();
        if (leaf is "cmd.exe" or "powershell.exe" or "pwsh.exe" or "wscript.exe" or "cscript.exe" or "mshta.exe") return null;
        if (leaf == "rundll32.exe") file = Path.Combine(Environment.SystemDirectory, "rundll32.exe");
        return Path.IsPathFullyQualified(file) ? (file, args) : null;
    }

    [GeneratedRegex(@"^""?(?:[^""]*\\)?msiexec(?:\.exe)?""?\s.*?/[IX]\s*""?(\{[0-9A-F\-]{36}\})", RegexOptions.IgnoreCase)]
    private static partial Regex MsiRegex();
}
