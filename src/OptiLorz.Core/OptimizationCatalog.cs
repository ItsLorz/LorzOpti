using OptiLorz.Models;

namespace OptiLorz.Core;

/// <summary>Écriture de registre décrite par le catalogue.</summary>
/// <param name="Desired">Calcule la valeur cible à partir de la valeur actuelle (null = absente).</param>
/// <param name="IsSatisfied">Indique si la valeur actuelle correspond déjà à l'état optimisé.</param>
/// <param name="Describe">Traduit la valeur en texte lisible.</param>
/// <param name="AdminAllowed">Pour HKLM : seules valeurs DWORD que le processus élevé accepte d'écrire.</param>
public sealed record CatalogWrite(
    RegistryTarget Target,
    string Label,
    Func<RegistryValue?, RegistryValue> Desired,
    Func<RegistryValue?, bool> IsSatisfied,
    Func<RegistryValue?, string> Describe,
    int[]? AdminAllowed = null);

public sealed record OptimizationDefinition
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Description { get; init; }
    public required string Benefit { get; init; }
    public required string Impact { get; init; }
    public required RiskLevel Risk { get; init; }
    public bool IsGaming { get; init; }
    public bool IsPrivacy { get; init; }
    public RestartNeed Restart { get; init; }
    public required IReadOnlyList<CatalogWrite> Writes { get; init; }
    /// <summary>Renvoie la raison d'incompatibilité, ou null si l'optimisation est prise en charge.</summary>
    public Func<SystemContext, IRegistryStore, string?> Unsupported { get; init; } = (_, _) => null;
    public Func<SystemContext, bool> Recommended { get; init; } = _ => true;
    public bool RequiresAdmin => Writes.Any(w => w.Target.Root == RegistryRoot.LocalMachine);
}

/// <summary>Réglage souvent proposé ailleurs, qu'OptiLorz refuse d'appliquer.</summary>
public sealed record DiscouragedTweak(string Name, string Claim, string Reason);

public static class OptimizationCatalog
{
    private const string ContentDelivery = @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager";
    private const string GraphicsDrivers = @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers";
    private const string Multimedia = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile";
    private const string Mouse = @"Control Panel\Mouse";
    private const string SwapEffect = "SwapEffectUpgradeEnable";

    public static IReadOnlyList<OptimizationDefinition> All { get; } =
    [
        new()
        {
            Id = "game-mode", Name = "Mode Jeu de Windows", Risk = RiskLevel.Safe, IsGaming = true,
            Description = "Windows donne la priorité au jeu au premier plan et reporte l'installation des pilotes et les notifications de redémarrage pendant une partie.",
            Benefit = "Moins d'à-coups lorsque d'autres programmes travaillent en même temps. Le gain dépend de la charge en arrière-plan.",
            Impact = "Les tâches en arrière-plan peuvent être ralenties pendant le jeu.",
            Writes = [DWord(User(@"Software\Microsoft\GameBar", "AutoGameModeEnabled"), "Mode Jeu", 1, 1, "Activé", "Désactivé")]
        },
        new()
        {
            Id = "background-recording", Name = "Arrêter l'enregistrement permanent des parties", Risk = RiskLevel.Safe, IsGaming = true,
            Description = "La Xbox Game Bar peut filmer en continu pour garder les dernières secondes de jeu. Cette option coupe seulement cet enregistrement permanent.",
            Benefit = "Libère l'encodeur vidéo, un peu de GPU et des écritures disque pendant le jeu.",
            Impact = "La fonction « Enregistrer ce qui vient de se passer » n'est plus disponible. La capture manuelle continue de fonctionner.",
            Writes = [DWord(User(@"Software\Microsoft\Windows\CurrentVersion\GameDVR", "HistoricalCaptureEnabled"), "Enregistrement permanent", 0, 0, "Désactivé", "Activé")]
        },
        new()
        {
            Id = "windowed-optimizations", Name = "Optimisations des jeux en mode fenêtré", Risk = RiskLevel.Safe, IsGaming = true,
            Description = "Option officielle de Windows 11 qui fait passer les jeux DirectX 10 et 11 fenêtrés au modèle de présentation moderne.",
            Benefit = "Réduit la latence d'affichage des jeux en fenêtré ou plein écran fenêtré.",
            Impact = "Sans effet sur les jeux DirectX 12 ou en plein écran exclusif. Un jeu ancien peut mal la supporter.",
            Unsupported = (c, _) => c.Build >= 22621 ? null : "Cette option demande Windows 11 version 22H2 ou plus récente.",
            Writes =
            [
                new(User(@"Software\Microsoft\DirectX\UserGpuPreferences", "DirectXUserGlobalSettings"), "Optimisations fenêtrées",
                    v => RegistryValue.Text(TokenString.Set(v?.Data, SwapEffect, "1")),
                    v => TokenString.Get(v?.Data, SwapEffect) == "1",
                    v => TokenString.Get(v?.Data, SwapEffect) == "1" ? "Activées" : "Désactivées")
            ]
        },
        new()
        {
            Id = "mouse-precision", Name = "Souris sans accélération", Risk = RiskLevel.Safe, IsGaming = true, Restart = RestartNeed.SignOut,
            Description = "Désactive « Améliorer la précision du pointeur », qui change la distance parcourue selon la vitesse du geste.",
            Benefit = "Visée régulière : le même geste donne toujours le même déplacement. Aucun effet sur les FPS.",
            Impact = "Le pointeur paraît différent les premiers jours, surtout sur un pavé tactile. Prend effet à la prochaine ouverture de session.",
            Recommended = c => !c.HasBattery,
            Writes =
            [
                Text(User(Mouse, "MouseSpeed"), "Accélération", "0", "1", "Désactivée", "Activée"),
                Text(User(Mouse, "MouseThreshold1"), "Premier seuil", "0", "6"),
                Text(User(Mouse, "MouseThreshold2"), "Second seuil", "0", "10")
            ]
        },
        new()
        {
            Id = "hags", Name = "Planification GPU à accélération matérielle", Risk = RiskLevel.Advanced, IsGaming = true, Restart = RestartNeed.Reboot,
            Description = "Confie au processeur graphique la gestion de sa propre file d'attente. C'est le réglage présent dans Paramètres, Affichage, Graphiques.",
            Benefit = "Peut réduire la latence, et reste nécessaire à la génération d'images DLSS. Le résultat varie selon la carte et le pilote.",
            Impact = "Certaines configurations y perdent en stabilité. Un redémarrage est nécessaire.",
            Unsupported = (_, r) => r.Read(Machine(GraphicsDrivers, "HwSchMode")) is null
                ? "Windows n'expose pas ce réglage ici : le pilote ne le propose pas, ou Windows utilise déjà sa valeur par défaut." : null,
            Recommended = _ => false,
            Writes = [DWord(Machine(GraphicsDrivers, "HwSchMode"), "Planification GPU matérielle", 2, 1, "Activée", "Désactivée", [1, 2])]
        },
        new()
        {
            Id = "suggested-apps", Name = "Bloquer les applications suggérées", Risk = RiskLevel.Safe, IsPrivacy = true,
            Description = "Empêche Windows d'installer des applications promotionnelles et d'afficher des suggestions dans le menu Démarrer.",
            Benefit = "Moins d'applications ajoutées sans demande, donc moins de mises à jour et de stockage consommés.",
            Impact = "Les suggestions et astuces du menu Démarrer disparaissent.",
            Writes =
            [
                DWord(User(ContentDelivery, "SilentInstalledAppsEnabled"), "Installation silencieuse", 0, 1, "Bloquée", "Autorisée"),
                DWord(User(ContentDelivery, "SubscribedContent-338388Enabled"), "Suggestions du menu Démarrer", 0, 1, "Masquées", "Affichées"),
                DWord(User(ContentDelivery, "SoftLandingEnabled"), "Astuces Windows", 0, 1, "Masquées", "Affichées")
            ]
        },
        new()
        {
            Id = "personalized-ads", Name = "Limiter les publicités de Windows", Risk = RiskLevel.Safe, IsPrivacy = true,
            Description = "Coupe l'identifiant publicitaire, les expériences personnalisées, les suggestions des Paramètres et les astuces de l'écran de verrouillage.",
            Benefit = "Moins de contenus promotionnels et moins de données utilisées pour les choisir. Aucun effet sur les FPS.",
            Impact = "Les publicités dans les applications restent présentes, mais ne sont plus personnalisées.",
            Writes =
            [
                DWord(User(@"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled"), "Identifiant publicitaire", 0, 1, "Désactivé", "Activé"),
                DWord(User(@"Software\Microsoft\Windows\CurrentVersion\Privacy", "TailoredExperiencesWithDiagnosticDataEnabled"), "Expériences personnalisées", 0, 1, "Désactivées", "Activées"),
                DWord(User(ContentDelivery, "SubscribedContent-338393Enabled"), "Suggestions des Paramètres", 0, 1, "Masquées", "Affichées"),
                DWord(User(ContentDelivery, "SubscribedContent-338387Enabled"), "Astuces de l'écran de verrouillage", 0, 1, "Masquées", "Affichées")
            ]
        },
        new()
        {
            Id = "windows-tips", Name = "Arrêter les conseils et rappels de Windows", Risk = RiskLevel.Safe, IsPrivacy = true,
            Description = "Coupe l'écran de bienvenue après les mises à jour, les rappels « Terminer la configuration de votre PC » et les suggestions affichées dans Windows.",
            Benefit = "Moins d'interruptions et moins de contenus préparés en arrière-plan. Aucun effet sur les FPS.",
            Impact = "Windows ne présente plus ses nouveautés après une mise à jour.",
            Writes =
            [
                DWord(User(ContentDelivery, "SubscribedContent-310093Enabled"), "Écran de bienvenue", 0, 1, "Masqué", "Affiché"),
                DWord(User(ContentDelivery, "SubscribedContent-353694Enabled"), "Contenus suggérés", 0, 1, "Masqués", "Affichés"),
                DWord(User(ContentDelivery, "SubscribedContent-353696Enabled"), "Autres contenus suggérés", 0, 1, "Masqués", "Affichés"),
                DWord(User(@"Software\Microsoft\Windows\CurrentVersion\UserProfileEngagement", "ScoobeSystemSettingEnabled"), "Rappels de configuration", 0, 1, "Masqués", "Affichés")
            ]
        },
        new()
        {
            Id = "app-tracking", Name = "Limiter le suivi de vos habitudes", Risk = RiskLevel.Safe, IsPrivacy = true,
            Description = "Windows n'enregistre plus les applications que vous lancez, et les sites ne lisent plus votre liste de langues. Ce sont deux options de Paramètres, Confidentialité et sécurité, Général.",
            Benefit = "Moins de données gardées sur vos habitudes. Aucun effet sur les FPS.",
            Impact = "Le menu Démarrer n'affiche plus vos applications les plus utilisées, et la fenêtre Exécuter ne garde plus son historique.",
            Writes =
            [
                DWord(User(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "Start_TrackProgs"), "Suivi des applications lancées", 0, 1, "Désactivé", "Activé"),
                DWord(User(@"Control Panel\International\User Profile", "HttpAcceptLanguageOptOut"), "Liste de langues", 1, 0, "Masquée aux sites", "Visible par les sites")
            ]
        },
        new()
        {
            Id = "typing-data", Name = "Ne plus analyser votre saisie", Risk = RiskLevel.Safe, IsPrivacy = true,
            Description = "Windows peut apprendre de ce que vous tapez ou écrivez au stylet, et en envoyer des extraits à Microsoft. Cette option coupe les deux.",
            Benefit = "Votre saisie n'est plus analysée. Aucun effet sur les FPS.",
            Impact = "Les suggestions du clavier tactile et l'écriture au stylet sont moins personnalisées.",
            Writes =
            [
                DWord(User(@"Software\Microsoft\InputPersonalization", "RestrictImplicitTextCollection"), "Analyse de la frappe", 1, 0, "Désactivée", "Activée"),
                DWord(User(@"Software\Microsoft\InputPersonalization", "RestrictImplicitInkCollection"), "Analyse de l'écriture", 1, 0, "Désactivée", "Activée"),
                DWord(User(@"Software\Microsoft\InputPersonalization\TrainedDataStore", "HarvestContacts"), "Lecture des contacts", 0, 1, "Désactivée", "Activée"),
                DWord(User(@"Software\Microsoft\Personalization\Settings", "AcceptedPrivacyPolicy"), "Dictionnaire personnel", 0, 1, "Désactivé", "Activé"),
                DWord(User(@"Software\Microsoft\Input\TIPC", "Enabled"), "Envoi d'extraits de saisie", 0, 1, "Désactivé", "Activé")
            ]
        },
        new()
        {
            Id = "feedback-requests", Name = "Ne plus recevoir de demandes d'avis", Risk = RiskLevel.Safe, IsPrivacy = true,
            Description = "Windows demande parfois votre avis pendant que vous utilisez le PC. La fréquence passe à « Jamais ».",
            Benefit = "Moins d'interruptions. Aucun effet sur les FPS.",
            Impact = "Vous pouvez toujours donner votre avis depuis le Hub de commentaires.",
            Writes = [DWord(User(@"Software\Microsoft\Siuf\Rules", "NumberOfSIUFInPeriod"), "Demandes d'avis", 0, 1, "Jamais", "Automatiques")]
        },
        new()
        {
            Id = "search-highlights", Name = "Alléger la recherche Windows", Risk = RiskLevel.Safe, IsPrivacy = true,
            Description = "Coupe les « points forts de la recherche » : images et actualités téléchargées dans la zone de recherche.",
            Benefit = "La recherche s'ouvre sans contenu venu d'Internet. Aucun effet sur les FPS.",
            Impact = "Les illustrations du jour disparaissent de la recherche. Vos fichiers et applications restent trouvables.",
            Unsupported = (c, _) => c.IsWindows11 ? null : "Cette option est propre à Windows 11.",
            Writes = [DWord(User(@"Software\Microsoft\Windows\CurrentVersion\SearchSettings", "IsDynamicSearchBoxEnabled"), "Points forts de la recherche", 0, 1, "Masqués", "Affichés")]
        },
        new()
        {
            Id = "transparency", Name = "Désactiver la transparence de Windows", Risk = RiskLevel.Safe,
            Description = "Remplace les surfaces translucides de Windows (barre des tâches, menus) par des surfaces opaques.",
            Benefit = "Allège le travail du GPU sur le bureau. Utile avec un circuit graphique intégré ou peu de mémoire, négligeable sinon.",
            Impact = "Apparence plus sobre. Aucun effet en plein écran.",
            Recommended = c => c.OnlyIntegratedGpu || IsLowMemory(c),
            Writes = [DWord(User(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "EnableTransparency"), "Transparence", 0, 1, "Désactivée", "Activée")]
        },
        new()
        {
            Id = "animations", Name = "Réduire les animations des fenêtres", Risk = RiskLevel.Safe, Restart = RestartNeed.SignOut,
            Description = "Supprime l'animation d'agrandissement des fenêtres et celles de la barre des tâches.",
            Benefit = "Le bureau paraît plus direct, surtout sur un PC modeste. Aucun effet sur les FPS en jeu.",
            Impact = "Les fenêtres apparaissent sans transition. Prend effet à la prochaine ouverture de session.",
            Recommended = IsLowMemory,
            Writes =
            [
                Text(User(@"Control Panel\Desktop\WindowMetrics", "MinAnimate"), "Animation des fenêtres", "0", "1", "Désactivée", "Activée"),
                DWord(User(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarAnimations"), "Animations de la barre des tâches", 0, 1, "Désactivées", "Activées")
            ]
        },
        new()
        {
            Id = "menu-delay", Name = "Menus plus rapides", Risk = RiskLevel.Safe, Restart = RestartNeed.SignOut,
            Description = "Réduit le délai avant l'ouverture des sous-menus classiques, de 400 à 150 millisecondes.",
            Benefit = "Navigation plus vive dans les menus. C'est un confort, pas un gain de puissance.",
            Impact = "Les sous-menus s'ouvrent plus facilement au passage de la souris. Prend effet à la prochaine ouverture de session.",
            Writes =
            [
                new(User(@"Control Panel\Desktop", "MenuShowDelay"), "Délai des menus",
                    _ => RegistryValue.Text("150"),
                    v => int.TryParse(v?.Data, out var ms) && ms <= 150,
                    v => $"{v?.Data ?? "400"} ms")
            ]
        },
        new()
        {
            Id = "background-apps", Name = "Limiter les applications en arrière-plan", Risk = RiskLevel.Advanced,
            Description = "Réglage de confidentialité de Windows 10 qui empêche les applications du Store de travailler lorsqu'elles sont fermées.",
            Benefit = "Moins d'activité processeur et réseau au repos, meilleure autonomie.",
            Impact = "Les applications du Store (Courrier, Calendrier, Alarmes) ne notifient plus tant qu'elles sont fermées.",
            Unsupported = (c, _) => c.IsWindows11 ? "Windows 11 gère ce réglage application par application, dans Paramètres, Applications." : null,
            Recommended = c => c.HasBattery,
            Writes = [DWord(User(@"Software\Microsoft\Windows\CurrentVersion\BackgroundAccessApplications", "GlobalUserDisabled"), "Applications en arrière-plan", 1, 0, "Bloquées", "Autorisées")]
        },
        new()
        {
            Id = "delivery-optimization", Name = "Ne plus partager les mises à jour avec d'autres PC", Risk = RiskLevel.Advanced,
            Description = "Windows peut envoyer des morceaux de mises à jour à d'autres ordinateurs. Cette stratégie documentée par Microsoft limite les téléchargements aux serveurs officiels.",
            Benefit = "Aucun envoi de mises à jour en arrière-plan, donc une connexion plus régulière en jeu.",
            Impact = "Windows Update continue de fonctionner normalement. Paramètres indiquera que l'option est gérée par une stratégie.",
            Recommended = _ => false,
            Writes =
            [
                new(Machine(@"SOFTWARE\Policies\Microsoft\Windows\DeliveryOptimization", "DODownloadMode"), "Partage entre PC",
                    _ => RegistryValue.DWord(0),
                    v => v?.AsInt() == 0,
                    v => v is null ? "Réglage Windows par défaut" : v.AsInt() == 0 ? "Serveurs officiels uniquement" : $"Partage autorisé (mode {v.Data})",
                    [0, 1, 2, 3, 99, 100])
            ]
        },
        new()
        {
            Id = "diagnostic-data", Name = "Données de diagnostic au minimum officiel", Risk = RiskLevel.Advanced, IsPrivacy = true,
            Description = "Stratégie documentée par Microsoft : Windows n'envoie que les données de diagnostic obligatoires. Aucun service n'est coupé.",
            Benefit = "Moins de données envoyées à Microsoft. Le gain de performances est négligeable.",
            Impact = "Paramètres indiquera que l'option est gérée par une stratégie. Le programme Windows Insider demande les données facultatives : ne l'appliquez pas si vous en faites partie.",
            Recommended = _ => false,
            Writes =
            [
                new(Machine(@"SOFTWARE\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry"), "Données de diagnostic",
                    _ => RegistryValue.DWord(1),
                    v => v?.AsInt() is 0 or 1,
                    v => v?.AsInt() switch { null => "Choix de l'utilisateur", 0 or 1 => "Obligatoires uniquement", _ => "Facultatives autorisées" },
                    [0, 1, 2, 3])
            ]
        },
        new()
        {
            Id = "scheduler-defaults", Name = "Rétablir la répartition du processeur prévue par Windows", Risk = RiskLevel.Advanced, IsGaming = true, Restart = RestartNeed.Reboot,
            Description = "Vérifie trois valeurs souvent modifiées par d'autres optimiseurs (Win32PrioritySeparation, SystemResponsiveness, NetworkThrottlingIndex) et remet celles de Windows.",
            Benefit = "Retire des réglages sans gain démontré, qui peuvent gêner le son et la vidéo pendant le jeu.",
            Impact = "Annule un choix fait par un autre logiciel, qui peut le réappliquer. Un redémarrage est nécessaire.",
            Writes =
            [
                // 2 et 38 décrivent le même comportement : priorité au programme au premier plan.
                new(Machine(@"SYSTEM\CurrentControlSet\Control\PriorityControl", "Win32PrioritySeparation"), "Priorité au premier plan",
                    _ => RegistryValue.DWord(2), v => v is null || v.AsInt() is 2 or 38, v => v is null || v.AsInt() is 2 or 38 ? "Valeur Windows" : $"Modifiée ({v.Data})", Range(0, 63)),
                new(Machine(Multimedia, "SystemResponsiveness"), "Part réservée aux tâches de fond",
                    _ => RegistryValue.DWord(20), v => v is null || v.AsInt() == 20, v => v is null || v.AsInt() == 20 ? "Valeur Windows (20 %)" : $"Modifiée ({v.Data} %)", Range(0, 100)),
                new(Machine(Multimedia, "NetworkThrottlingIndex"), "Régulation réseau multimédia",
                    _ => RegistryValue.DWord(10), v => v is null || v.AsInt() == 10, v => v is null || v.AsInt() == 10 ? "Valeur Windows (10)" : v.AsInt() == -1 ? "Désactivée" : $"Modifiée ({v.Data})", [-1, .. Range(0, 100)])
            ]
        }
    ];

    public static IReadOnlyList<DiscouragedTweak> Discouraged { get; } =
    [
        new("Désactiver Microsoft Defender ou le pare-feu", "Promesse : libérer le processeur en jeu", "Le PC devient vulnérable aux logiciels malveillants pour un gain généralement imperceptible. OptiLorz ne touche jamais aux protections."),
        new("Couper Windows Update", "Promesse : éviter les ralentissements", "Les failles corrigées chaque mois resteraient ouvertes. Les heures d'activité de Windows suffisent à éviter les redémarrages gênants."),
        new("Désactiver l'intégrité de la mémoire", "Promesse : augmenter les FPS", "Un gain est possible sur certains PC, mais il se paie par une protection du noyau en moins. Ce choix vous revient, dans Sécurité Windows."),
        new("Nettoyer le registre", "Promesse : accélérer Windows", "Quelques clés orphelines n'ont aucun effet mesurable, alors qu'une mauvaise suppression peut casser un logiciel ou Windows."),
        new("Désactiver des services en masse", "Promesse : alléger le système", "Un service au repos ne consomme presque rien. Ces listes cassent souvent l'impression, le Wi-Fi, le Store ou les anti-triches."),
        new("Désactiver SysMain ou vider Prefetch", "Promesse : réduire l'usage du disque", "SysMain accélère le lancement des programmes. Vider Prefetch ralentit les démarrages suivants, le temps que Windows le reconstruise."),
        new("Supprimer le fichier d'échange", "Promesse : forcer l'usage de la RAM", "Des jeux se ferment brutalement lorsque la mémoire virtuelle manque, même avec beaucoup de RAM."),
        new("Forcer HPET ou modifier bcdedit", "Promesse : réduire la latence", "Windows choisit déjà l'horloge adaptée. Forcer ces réglages dégrade souvent la régularité des images."),
        new("Modifier NetworkThrottlingIndex et TCP", "Promesse : baisser le ping", "Le ping dépend du trajet jusqu'au serveur. Ces valeurs visent d'anciennes versions de Windows et n'ont pas d'effet démontré en jeu.")
    ];

    public static OptimizationDefinition? Find(string id) => All.FirstOrDefault(o => o.Id == id);

    private static int[] Range(int from, int to) => Enumerable.Range(from, to - from + 1).ToArray();
    private static bool IsLowMemory(SystemContext c) => c.RamBytes < 7UL << 30;
    private static RegistryTarget User(string path, string name) => new(RegistryRoot.CurrentUser, path, name);
    private static RegistryTarget Machine(string path, string name) => new(RegistryRoot.LocalMachine, path, name);

    /// <param name="whenMissing">Valeur que Windows applique lorsque l'entrée n'existe pas.</param>
    private static CatalogWrite DWord(RegistryTarget t, string label, int target, int whenMissing, string targetText, string otherText, int[]? allowed = null) =>
        new(t, label,
            _ => RegistryValue.DWord(target),
            v => (v?.AsInt() ?? whenMissing) == target,
            v => (v?.AsInt() ?? whenMissing) == target ? targetText : otherText,
            allowed);

    private static CatalogWrite Text(RegistryTarget t, string label, string target, string whenMissing, string? targetText = null, string? otherText = null) =>
        new(t, label,
            _ => RegistryValue.Text(target),
            v => (v?.Data ?? whenMissing) == target,
            v => targetText is null ? v?.Data ?? whenMissing : (v?.Data ?? whenMissing) == target ? targetText : otherText!);
}

/// <summary>Chaînes « Cle=Valeur;Cle=Valeur; » : modifie une clé sans toucher aux autres.</summary>
public static class TokenString
{
    public static string? Get(string? source, string key) =>
        Split(source).Where(p => p.Key.Equals(key, StringComparison.OrdinalIgnoreCase)).Select(p => p.Value).FirstOrDefault();

    public static string Set(string? source, string key, string value)
    {
        var parts = Split(source).ToList();
        var i = parts.FindIndex(p => p.Key.Equals(key, StringComparison.OrdinalIgnoreCase));
        if (i >= 0) parts[i] = new(parts[i].Key, value);
        else parts.Add(new(key, value));
        return string.Concat(parts.Select(p => $"{p.Key}={p.Value};"));
    }

    private static IEnumerable<KeyValuePair<string, string>> Split(string? s) =>
        (s ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(p => p.Split('=', 2)).Where(p => p.Length == 2)
            .Select(p => new KeyValuePair<string, string>(p[0], p[1]));
}
