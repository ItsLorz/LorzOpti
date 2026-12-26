namespace OptiLorz.Core;

/// <summary>Un réglage à faire soi-même dans le menu du jeu.</summary>
public sealed record GameTip(string Setting, string Value, string Why);

/// <summary>Protection du démarrage exigée par l'anti-triche d'un jeu.</summary>
/// <param name="Scope">Quand elle est exigée, en français simple.</param>
public sealed record GameRequirement(bool SecureBoot, bool Tpm, string Scope, bool OnlyWindows11 = false);

/// <param name="IsSpecific">Faux : conseils valables partout, et l'interface le dit.</param>
public sealed record GameTipSheet(string Game, bool IsSpecific, IReadOnlyList<GameTip> Tips, GameRequirement? Requirement);

/// <summary>Ce que l'on sait du PC. Une valeur inconnue ne produit aucun conseil inventé.</summary>
public sealed record TipContext(string GpuVendor = "", bool IntegratedGpu = false, ulong? VramBytes = null, int? MaxHz = null, bool HasBattery = false);

/// <summary>
/// Conseils à appliquer dans les menus du jeu. OptiLorz ne lit ni ne modifie aucun fichier de jeu,
/// et n'annonce aucun gain chiffré : l'effet dépend du PC.
/// </summary>
public static class GameTips
{
    private const ulong Gb = 1UL << 30;

    /// <summary>Jeux compatibles avec NVIDIA Reflex, parmi ceux qui ont une fiche.</summary>
    public static bool HasReflex(string game) => Reflex.Contains(game);

    private static readonly HashSet<string> Reflex = ["Valorant", "Fortnite", "Counter-Strike 2", "Apex Legends", "Overwatch 2", "Rainbow Six Siege", "Call of Duty", "Battlefield 6", "PUBG: Battlegrounds", "Marvel Rivals", "The Finals", "Escape from Tarkov", "Rust", "Cyberpunk 2077"];

    private static readonly Dictionary<string, Func<TipContext, IEnumerable<GameTip>>> Sheets = new()
    {
        ["Valorant"] = _ =>
        [
            new(L.T("Qualité des matériaux, textures et détails"), L.T("Faible"), L.T("Le jeu dépend surtout du processeur : l'image reste lisible et le jeu plus régulier.")),
            new(L.T("Rendu multithread"), L.T("Activé"), L.T("Répartit le travail sur plusieurs cœurs. Coupez-le seulement si le jeu saccade.")),
            new(L.T("Vignette, ombres et distorsion"), L.T("Désactivé"), L.T("Des effets décoratifs, sans intérêt pour voir l'adversaire."))
        ],
        ["Fortnite"] = c =>
        [
            new(L.T("Mode de rendu"), L.T("Performances"), L.T("Conseillé par Epic pour la compétition : image plus simple, processeur et carte graphique soulagés. Le jeu doit redémarrer.")),
            new(L.T("Textures et modèles"), L.T("Faible"), L.T("Moins de mémoire utilisée, donc moins d'à-coups.")),
            new(L.T("Résolution 3D"), c.IntegratedGpu ? "80 %" : "100 %", L.T("Si la fluidité manque, baissez de 10 % en 10 %."))
        ],
        ["Counter-Strike 2"] = _ =>
        [
            new(L.T("Contraste des joueurs"), L.T("Activé"), L.T("Les adversaires se détachent mieux du décor.")),
            new(L.T("Anticrénelage"), "MSAA 2x ou 4x", L.T("Bon équilibre entre netteté et fluidité. Baissez-le en premier si la carte graphique est à 100 %.")),
            new(L.T("Ombres dynamiques"), L.T("Toutes"), L.T("Une ombre peut trahir un joueur. Baissez plutôt la qualité globale des ombres."))
        ],
        ["Apex Legends"] = _ =>
        [
            new(L.T("Détails des effets"), L.T("Faible"), L.T("Conseillé par EA pour la compétition : les combats restent lisibles.")),
            new(L.T("Marques d'impact"), L.T("Faible ou désactivé"), L.T("Moins d'éléments à dessiner pendant les échanges de tirs.")),
            new(L.T("Occultation ambiante"), L.T("Désactivé"), L.T("Des ombres douces coûteuses pour un effet discret."))
        ],
        ["Overwatch 2"] = _ =>
        [
            new(L.T("Occultation ambiante et réflexions locales"), L.T("Désactivé"), L.T("Deux des effets les plus lourds, sans utilité en match.")),
            new(L.T("Effets de dégâts"), L.T("Faible"), L.T("L'écran reste clair pendant les combats.")),
            new(L.T("Qualité de l'éclairage"), L.T("Faible ou moyenne"), L.T("Soulage nettement la carte graphique."))
        ],
        ["Rainbow Six Siege"] = _ =>
        [
            new(L.T("Qualité des ombres"), L.T("Moyenne"), L.T("Bon équilibre entre lisibilité et fluidité.")),
            new(L.T("Occultation ambiante"), L.T("Désactivé"), L.T("Un effet lourd et surtout décoratif.")),
            new(L.T("Flou et profondeur de champ"), L.T("Désactivé"), L.T("L'image reste nette quand vous visez."))
        ],
        ["Rocket League"] = _ =>
        [
            new(L.T("Effets météo"), L.T("Désactivé"), L.T("La pluie et la neige gênent la vue pendant le match.")),
            new(L.T("Ombres dynamiques"), L.T("Désactivé"), L.T("Soulage la carte graphique. Le repère sous le ballon reste affiché.")),
            new(L.T("Flou de mouvement"), L.T("Désactivé"), L.T("Le ballon reste lisible dans les actions rapides."))
        ],
        ["League of Legends"] = _ =>
        [
            new(L.T("Ombres"), L.T("Désactivé"), L.T("Conseillé par Riot quand la fluidité manque : c'est l'un des réglages les plus lourds.")),
            new(L.T("Qualité des effets"), L.T("Faible"), L.T("Les combats d'équipe restent fluides et lisibles.")),
            new(L.T("Qualité de l'environnement"), L.T("Faible ou moyenne"), L.T("Le décor ne change rien à la partie."))
        ],
        ["Call of Duty"] = _ =>
        [
            new(L.T("Génération d'images"), L.T("Désactivé en compétition"), L.T("Elle ajoute de la fluidité à l'écran, mais aussi un léger retard.")),
            new(L.T("Utilisation cible de la mémoire vidéo"), "80 %", L.T("Laisse de la place à Windows et à Discord, pour éviter les à-coups.")),
            new(L.T("Profondeur de champ et flou"), L.T("Désactivé"), L.T("L'image reste nette quand vous visez."))
        ],
        ["Battlefield 6"] = _ =>
        [
            new(L.T("Génération d'images"), L.T("Désactivé en compétition"), L.T("Elle ajoute de la fluidité à l'écran, mais aussi un léger retard.")),
            new(L.T("Qualité des effets et de la destruction"), L.T("Faible ou moyenne"), L.T("Les grandes batailles chargent beaucoup le PC.")),
            new(L.T("Flou, grain et aberration chromatique"), L.T("Désactivé"), L.T("Trois effets de caméra qui gênent la lecture de l'image."))
        ],
        ["Minecraft"] = c =>
        [
            new(L.T("Distance de rendu"), c.IntegratedGpu ? "8 chunks" : "12 chunks", L.T("Le premier réglage à baisser si le jeu saccade.")),
            new(L.T("Distance de simulation"), L.T("6 à 8 chunks"), L.T("Très lourde pour le processeur, sans changer ce que vous voyez.")),
            new(L.T("Graphismes et nuages"), L.T("Rapides"), L.T("Moins de transparence à calculer."))
        ],
        ["Roblox"] = _ =>
        [
            new(L.T("Qualité graphique"), L.T("Manuelle, entre 3 et 6"), L.T("En automatique, la qualité varie pendant le jeu et peut provoquer des à-coups.")),
            new(L.T("Fréquence d'images maximale"), L.T("Celle de votre écran"), L.T("Au-delà, le PC chauffe sans rien montrer de plus."))
        ],
        ["Grand Theft Auto V"] = _ =>
        [
            new("MSAA", L.T("Désactivé"), L.T("Très lourd dans ce jeu. Le FXAA suffit le plus souvent.")),
            new(L.T("Qualité de l'herbe"), L.T("Normale"), L.T("Le réglage qui pèse le plus hors de la ville.")),
            new(L.T("Distance étendue"), "0", L.T("Un réglage avancé qui surcharge le processeur."))
        ],
        ["PUBG: Battlegrounds"] = _ =>
        [
            new(L.T("Végétation et ombres"), L.T("Très faible"), L.T("Moins de charge, et des adversaires plus faciles à voir.")),
            new(L.T("Post-traitement"), L.T("Très faible"), L.T("L'image est plus nette et la carte graphique respire.")),
            new(L.T("Flou de mouvement"), L.T("Désactivé"), L.T("L'image reste nette quand vous tournez."))
        ],
        ["Marvel Rivals"] = _ =>
        [
            new(L.T("Éclairage global"), L.T("SSGI faible"), L.T("L'éclairage avancé est l'effet le plus lourd du jeu.")),
            new(L.T("Qualité des effets et des ombres"), L.T("Faible"), L.T("Les combats à douze joueurs restent lisibles.")),
            new(L.T("Génération d'images"), L.T("Désactivé en compétition"), L.T("Elle ajoute de la fluidité à l'écran, mais aussi un léger retard."))
        ]
    };

    /// <summary>Exigences publiées par Riot, Epic, Activision et EA, relues en décembre 2026.</summary>
    private static readonly Dictionary<string, GameRequirement> Requirements = new()
    {
        ["Valorant"] = new(true, true, L.T("Exigés par Valorant sur Windows 11."), OnlyWindows11: true),
        ["Fortnite"] = new(true, true, L.T("Exigés pour les tournois de Fortnite, avec l'option IOMMU du BIOS. Le jeu normal fonctionne sans.")),
        ["Call of Duty"] = new(true, true, L.T("Exigés par Black Ops 7 et Warzone, au moins pour le jeu classé.")),
        ["Battlefield 6"] = new(true, false, L.T("Exigé pour lancer Battlefield 6."))
    };

    public static bool HasSheet(string game) => Sheets.ContainsKey(game);
    public static IEnumerable<string> Games => Sheets.Keys;

    public static GameTipSheet For(string game, TipContext pc)
    {
        var specific = Sheets.TryGetValue(game, out var sheet);
        var tips = new List<GameTip>();
        if (specific) tips.AddRange(sheet!(pc));
        tips.AddRange(General(game, pc, specific));
        return new(game, specific, tips, Requirements.GetValueOrDefault(game));
    }

    private static IEnumerable<GameTip> General(string game, TipContext pc, bool specific)
    {
        if (!specific)
        {
            yield return new(L.T("Ombres et effets volumétriques"), L.T("Faible ou moyen"), L.T("Dans la plupart des jeux, ce sont les réglages les plus lourds pour un effet discret."));
            yield return new(L.T("Flou de mouvement"), L.T("Désactivé"), L.T("L'image reste nette quand vous tournez."));
        }
        if (pc is { VramBytes: { } vram, IntegratedGpu: false } && game is not ("Valorant" or "Fortnite" or "League of Legends" or "Roblox" or "Minecraft" or "Rocket League"))
            yield return vram < 7 * Gb ? new(L.T("Qualité des textures"), L.T("Faible ou moyenne"), L.T("Votre carte a moins de 8 Go de mémoire : trop de textures provoquent des saccades."))
                : vram < 11 * Gb ? new(L.T("Qualité des textures"), L.T("Moyenne ou élevée"), L.T("Votre carte convient, mais évitez le niveau maximal dans les jeux récents."))
                : new(L.T("Qualité des textures"), L.T("Élevée"), L.T("Votre carte a assez de mémoire : baisser ce réglage ne changerait presque rien."));
        if (pc is { GpuVendor: "NVIDIA", IntegratedGpu: false } && Reflex.Contains(game))
            yield return new("NVIDIA Reflex", L.T("Activé"), L.T("Réduit le délai entre votre clic et l'image. Sans risque : c'est une option du jeu."));
        yield return new(L.T("Mode d'affichage"), L.T("Plein écran"), L.T("Le jeu passe avant les autres fenêtres. Le mode fenêtré sans bordure convient aussi sur Windows 11."));
        yield return pc.MaxHz is { } hz
            ? new(L.T("Synchronisation verticale"), L.T("Désactivé"), L.Tf($"Elle ajoute du retard. Pour une image sans déchirure, limitez plutôt les FPS à {Math.Max(hz - 3, 30)} avec G-Sync ou FreeSync."))
            : new(L.T("Synchronisation verticale"), L.T("Désactivé"), L.T("Elle ajoute du retard. Pour une image sans déchirure, préférez G-Sync ou FreeSync."));
        if (pc.HasBattery) yield return new(L.T("Alimentation"), L.T("Sur secteur"), L.T("Sur batterie, le processeur et la carte graphique sont bridés."));
    }
}
