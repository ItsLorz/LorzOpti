namespace OptiLorz.Core;

/// <summary>Un réglage du pilote NVIDIA pour un jeu. Own = null : le jeu suit la valeur prévue par NVIDIA ou le réglage général.</summary>
public sealed record NvidiaValue(uint? Own, uint? Effective);

public sealed record NvidiaWish(uint Setting, uint Value);

/// <summary>Les quatre seuls réglages NVIDIA qu'OptiLorz connaît, avec les identifiants publiés par NVIDIA (NvApiDriverSettings.h). Aucun ne touche aux fréquences ni aux tensions.</summary>
public static class NvidiaSettings
{
    public const uint Power = 0x1057EB71, LowLatency = 0x007BA09E, FrameCap = 0x10835002, VerticalSync = 0x00A879CF;
    public const uint SyncByGame = 0x60925292, SyncOff = 0x08416747, SyncOn = 0x47814940;

    public static IReadOnlyList<uint> All { get; } = [LowLatency, FrameCap, VerticalSync, Power];

    /// <summary>Seules valeurs qu'OptiLorz peut demander. Une restauration, elle, remet toujours la valeur d'origine.</summary>
    public static bool IsAllowed(NvidiaWish wish) => wish.Setting switch
    {
        Power or LowLatency => wish.Value == 1,
        FrameCap => wish.Value is >= DriverAdvice.LowestCap and <= 1000,
        VerticalSync => wish.Value is SyncOff or SyncOn,
        _ => false
    };

    public static string Name(uint setting) => setting switch
    {
        LowLatency => L.T("Mode faible latence"),
        FrameCap => L.T("Limite de FPS"),
        VerticalSync => L.T("Synchronisation verticale"),
        _ => L.T("Alimentation GPU maximale")
    };

    public static string Describe(uint setting, uint? value) => (setting, value) switch
    {
        (LowLatency, null or 0) or (VerticalSync, null or SyncByGame) => L.T("Choix du jeu"),
        (LowLatency, 1) or (VerticalSync, SyncOn) => L.T("Activé"),
        (VerticalSync, SyncOff) => L.T("Désactivé"),
        (FrameCap, null or 0) => L.T("Aucune"),
        (FrameCap, { } fps) => L.Tf($"{fps} FPS"),
        (Power, 1) => L.T("Performances maximales"),
        (_, null) => L.T("Valeur NVIDIA"),
        (_, { } other) => L.Tf($"Valeur {other}")
    };
}

public enum RadeonSetting { AntiLag, FrameCap, VerticalSync }

/// <param name="Level">FPS pour la limite, mode du pilote pour la synchronisation verticale, 0 sinon.</param>
public sealed record RadeonValue(bool On, int Level = 0);

public sealed record RadeonWish(RadeonSetting Setting, RadeonValue Value);

/// <param name="Values">Seulement ce que la carte accepte et qu'OptiLorz peut régler sans rien couper d'autre.</param>
/// <param name="FreeSync">null : inconnu, ou différent d'un écran à l'autre.</param>
public sealed record RadeonState(int Id, string Name, IReadOnlyDictionary<RadeonSetting, RadeonValue> Values, bool? FreeSync, int MinCap = 0, int MaxCap = 0);

/// <summary>Réglages AMD, valables pour toute la carte : AMD n'ouvre pas les profils par jeu aux autres logiciels.</summary>
public static class RadeonSettings
{
    public const int SyncOff = 0, SyncByGame = 1, SyncOn = 3;

    public static bool IsAllowed(RadeonWish wish) => wish.Setting switch
    {
        RadeonSetting.AntiLag => wish.Value.On,
        RadeonSetting.FrameCap => wish.Value is { On: true, Level: >= DriverAdvice.LowestCap and <= 1000 },
        _ => wish.Value.Level is SyncOff or SyncOn
    };

    /// <summary>Une limite coupée reste coupée, quel que soit le nombre gardé en mémoire par le pilote.</summary>
    public static bool Same(RadeonSetting setting, RadeonValue? a, RadeonValue? b) =>
        a == b || a is not null && b is not null && a.On == b.On && (setting == RadeonSetting.AntiLag || setting == RadeonSetting.FrameCap && !a.On);

    public static string Name(RadeonSetting setting) => setting switch
    {
        RadeonSetting.AntiLag => "Radeon Anti-Lag",
        RadeonSetting.FrameCap => L.T("Limite de FPS"),
        _ => L.T("Synchronisation verticale")
    };

    public static string Describe(RadeonSetting setting, RadeonValue value) => (setting, value) switch
    {
        (RadeonSetting.AntiLag, _) => value.On ? L.T("Activé") : L.T("Désactivé"),
        (RadeonSetting.FrameCap, _) => value.On ? L.Tf($"{value.Level} FPS") : L.T("Aucune"),
        (_, { Level: SyncOff }) => L.T("Désactivé"),
        (_, { Level: SyncOn }) => L.T("Activé"),
        _ => L.T("Choix du jeu")
    };
}

/// <summary>
/// Choisit les réglages du pilote selon l'écran et le jeu. Rien n'est proposé quand l'information manque.
/// </summary>
public static class DriverAdvice
{
    public const int LowestCap = 30;

    /// <summary>Juste sous la fréquence de l'écran : G-Sync et FreeSync restent actifs.</summary>
    private static int? CapFor(int? hz) => hz is >= 60 and <= 1000 ? hz - 3 : null;

    /// <param name="variableRefresh">G-Sync actif sur l'écran principal. null : inconnu, la synchronisation n'est alors pas touchée.</param>
    public static IReadOnlyList<NvidiaWish> ForNvidia(string game, int? hz, bool? variableRefresh)
    {
        var wishes = new List<NvidiaWish>();
        // Reflex, réglé dans le jeu, fait mieux que le pilote et le remplace.
        if (!GameTips.HasReflex(game)) wishes.Add(new(NvidiaSettings.LowLatency, 1));
        if (variableRefresh == false) wishes.Add(new(NvidiaSettings.VerticalSync, NvidiaSettings.SyncOff));
        if (variableRefresh == true && CapFor(hz) is { } cap)
        {
            wishes.Add(new(NvidiaSettings.FrameCap, (uint)cap));
            wishes.Add(new(NvidiaSettings.VerticalSync, NvidiaSettings.SyncOn));
        }
        return wishes;
    }

    public static IReadOnlyList<RadeonWish> ForRadeon(RadeonState state, int? hz)
    {
        var wishes = new List<RadeonWish> { new(RadeonSetting.AntiLag, new(true)) };
        if (state.FreeSync == false) wishes.Add(new(RadeonSetting.VerticalSync, new(false, RadeonSettings.SyncOff)));
        if (state.FreeSync == true && CapFor(hz) is { } cap && cap >= state.MinCap && cap <= state.MaxCap)
        {
            wishes.Add(new(RadeonSetting.FrameCap, new(true, cap)));
            wishes.Add(new(RadeonSetting.VerticalSync, new(true, RadeonSettings.SyncOn)));
        }
        return wishes.Where(w => state.Values.ContainsKey(w.Setting)).ToList();
    }

    public static string WhyLowLatency => L.T("Moins d'images en attente, donc un clic affiché plus tôt. Sans effet dans les jeux DirectX 12 et Vulkan.");
    public static string WhyAntiLag => L.T("Réduit le délai entre votre clic et l'image quand la carte graphique travaille à fond.");
    public static string WhyCap(string sync) => L.Tf($"Juste sous la fréquence de votre écran, pour que {sync} reste actif.");
    public static string WhySync(bool on, string sync) => on ? L.Tf($"Avec {sync} et la limite de FPS, l'image ne se déchire pas et le retard reste minime.") : L.T("Elle ajoute du retard. L'image peut se déchirer un peu dans les mouvements rapides.");
}
