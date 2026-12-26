namespace OptiLorz.Core;

/// <summary>Réglage voulu pour le profil OptiLorz. Ac ou Dc à null conserve la valeur du profil de départ.</summary>
public sealed record PowerTweak(Guid Subgroup, Guid Setting, string Name, string Explanation, uint? Ac, uint? Dc, Func<uint, string> Format)
{
    /// <summary>Le profil garde exactement la valeur du profil équilibré, y compris s'il avait été créé avec une autre.</summary>
    public bool FollowsWindows { get; init; }
}

/// <summary>
/// Composition du profil « OPTILORZ ULTRA PERFORMANCE ». Le processeur garde le droit de ralentir au repos :
/// il chauffe moins et conserve plus de marge pour ses fréquences turbo en charge.
/// </summary>
public static class PowerPlanBlueprint
{
    public const string Name = "OPTILORZ ULTRA PERFORMANCE";
    public static string Description => L.T("Profil créé par OptiLorz : réactivité maximale sur secteur, autonomie préservée sur batterie.");

    public static readonly Guid Balanced = new("381b4222-f694-41f0-9685-ff5bb260df2e");
    public static readonly Guid Processor = new("54533251-82be-4824-96c1-47b60b740d00");
    public static readonly Guid MaxProcessorState = new("bc5038f7-23e0-4960-96da-33abaf5935ec");

    private static readonly Guid Pcie = new("501a4d13-42af-4429-9fd1-a8218c268e20");
    private static readonly Guid Usb = new("2a737441-1930-4402-8d77-b2bebba308a3");
    private static readonly Guid Disk = new("0012ee47-9041-4b5d-9b77-535fba8b1442");
    private static readonly Guid Sleep = new("238c9fa8-0aad-41ed-83f4-97be242c8f20");

    private static readonly Guid Parking = new("0cc5b647-c1df-4637-891a-dec35c318583");

    /// <summary>
    /// Processeur hybride : Windows règle séparément les deux types de cœurs. Ryzen X3D à deux blocs : la mise en sommeil des cœurs
    /// sert à diriger les jeux vers le bon bloc, elle reste donc à Windows et au pilote AMD.
    /// </summary>
    public static IReadOnlyList<PowerTweak> Build(bool isLaptop, CpuProfile cpu)
    {
        var tweaks = new List<PowerTweak>([.. Common(isLaptop).Take(4), .. cpu.IsHybrid ? PerformanceCores(isLaptop) : [], .. Common(isLaptop).Skip(4)]);
        if (!cpu.LeavesParkingToWindows) return tweaks;
        var index = tweaks.FindIndex(t => t.Setting == Parking);
        tweaks[index] = tweaks[index] with { Ac = null, Dc = null, FollowsWindows = true, Explanation = L.T("Laissé à Windows et au pilote AMD, qui dirigent les jeux vers le bloc de cœurs doté du grand cache.") };
        return tweaks;
    }

    private static PowerTweak[] PerformanceCores(bool isLaptop) =>
    [
        new(Processor, new("36687f9e-e3a5-4dbf-b1dc-15eb381c6864"), L.T("Préférence énergétique, cœurs performants"),
            L.T("Même réglage pour les cœurs les plus rapides de votre processeur hybride."), isLaptop ? 15u : 0u, null, Percent),
        new(Processor, new("0cc5b647-c1df-4637-891a-dec35c318584"), L.T("Cœurs performants toujours disponibles"),
            L.T("Garde éveillés les cœurs qui exécutent vos jeux."), isLaptop ? 50u : 100u, null, Percent)
    ];

    private static PowerTweak[] Common(bool isLaptop) =>
    [
        new(Processor, new("893dee8e-2bef-41e0-89c6-b55d0929964c"), L.T("État minimal du processeur"),
            L.T("Le processeur peut ralentir au repos : moins de chaleur, plus de marge pour le turbo."), 5, 5, Percent),
        new(Processor, MaxProcessorState, L.T("État maximal du processeur"),
            L.T("Aucune limite de fréquence sur secteur."), 100, null, Percent),
        new(Processor, new("36687f9e-e3a5-4dbf-b1dc-15eb381c6863"), L.T("Préférence énergétique"),
            L.T("À 0 %, le processeur monte en fréquence sans attendre. À 100 %, il privilégie l'économie."), isLaptop ? 15u : 0u, null, Percent),
        new(Processor, Parking, L.T("Cœurs toujours disponibles"),
            L.T("Évite la mise en sommeil des cœurs, qui ajoute un délai de réveil."), isLaptop ? 50u : 100u, null, Percent),
        new(Processor, new("94d3a615-a899-4ac5-ae2b-e4d8f634367f"), L.T("Refroidissement"),
            L.T("En mode actif, le ventilateur accélère avant que le processeur ne ralentisse."), 1, null, v => v == 1 ? L.T("Actif") : L.T("Passif")),
        new(Pcie, new("ee12f906-d277-404b-b6da-e5fa1a576df5"), L.T("Économie PCI Express"),
            L.T("Garde les liaisons de la carte graphique et du SSD NVMe éveillées."), 0, null, v => v switch { 0 => L.T("Désactivée"), 1 => L.T("Modérée"), _ => L.T("Maximale") }),
        new(Usb, new("48e6b7a6-50f5-4782-a5d4-53bb8f07e226"), L.T("Suspension sélective USB"),
            L.T("Évite la mise en veille des souris, claviers et casques USB."), isLaptop ? null : 0u, null, v => v == 0 ? L.T("Désactivée") : L.T("Activée")),
        new(Disk, new("6738e2c4-e8a5-4a42-b16a-e040e769756e"), L.T("Arrêt des disques"),
            L.T("Évite l'attente du redémarrage d'un disque dur secondaire."), 0, null, Duration),
        new(Sleep, new("29f6c1db-86da-48c5-9fdb-f2b67b1f44da"), L.T("Mise en veille"),
            L.T("La veille reste active après une heure d'inactivité sur secteur."), 3600, null, Duration)
    ];

    private static string Percent(uint v) => L.Tf($"{v} %");
    private static string Duration(uint v) => v == 0 ? L.T("Jamais") : v < 3600 ? $"{v / 60} min" : v % 3600 == 0 ? $"{v / 3600} h" : $"{v / 3600} h {v % 3600 / 60:00}";
}
