using System.Globalization;
using OptiLorz.Models;

namespace OptiLorz.Core;

/// <summary>Mesures brutes. Une valeur null n'a pas pu être relevée : le critère est alors exclu du calcul.</summary>
public sealed record ScoreInputs
{
    public double? SystemFreePercent { get; init; }
    public DiskKind SystemDisk { get; init; }
    public double? RamAvailablePercent { get; init; }
    public int? StartupEnabled { get; init; }
    public bool? GameMode { get; init; }
    public bool? BackgroundRecording { get; init; }
    public int? MaxProcessorStateAc { get; init; }
    public long? TempBytes { get; init; }
    public bool? Antivirus { get; init; }
    public bool? Firewall { get; init; }
    public int? CurrentHz { get; init; }
    public int? MaxHz { get; init; }
}

/// <summary>
/// Score de configuration sur 100 : points obtenus rapportés aux points mesurables.
/// Il ne mesure ni les FPS ni la puissance du matériel.
/// </summary>
public static class ScoreCalculator
{
    private const double Gio = 1024d * 1024 * 1024;

    public static ScoreReport Compute(ScoreInputs i)
    {
        var fr = CultureInfo.GetCultureInfo("fr-FR");
        int? protections = i.Antivirus is { } av && i.Firewall is { } fw ? (av ? 1 : 0) + (fw ? 1 : 0) : null;
        DiskKind? disk = i.SystemDisk == DiskKind.Unknown ? null : i.SystemDisk;
        int? hz = i is { CurrentHz: > 0, MaxHz: > 0 } ? i.CurrentHz : null;

        ScoreCriterion[] criteria =
        [
            Rate(L.T("Espace disque système"), 15, i.SystemFreePercent, v => Linear(v, 5, 20), v => L.Tf($"{v:0} % libres"),
                L.T("Maximum à partir de 20 % d'espace libre, zéro sous 5 %.")),
            Rate(L.T("Programmes au démarrage"), 15, i.StartupEnabled, v => 1 - Linear(v, 5, 20), v => v > 1 ? L.Tf($"{v} activés") : L.Tf($"{v} activé"),
                L.T("Maximum jusqu'à 5 programmes activés, zéro à partir de 20.")),
            Rate(L.T("Mémoire disponible"), 10, i.RamAvailablePercent, v => Linear(v, 10, 40), v => L.Tf($"{v:0} % disponibles"),
                L.T("Maximum à partir de 40 % de RAM disponible au moment de l'analyse.")),
            Rate(L.T("Type de disque système"), 10, disk, v => v == DiskKind.Hdd ? 0 : 1,
                v => v switch { DiskKind.Nvme => L.T("SSD NVMe"), DiskKind.Ssd => "SSD", _ => L.T("Disque dur") },
                L.T("Un SSD obtient tous les points, un disque dur aucun.")),
            Rate(L.T("Mode Jeu"), 10, i.GameMode, v => v ? 1 : 0, v => v ? L.T("Activé") : L.T("Désactivé"),
                L.T("Tous les points si le Mode Jeu est activé.")),
            Rate(L.T("Enregistrement permanent"), 10, i.BackgroundRecording, v => v ? 0 : 1, v => v ? L.T("Activé") : L.T("Désactivé"),
                L.T("Tous les points si la Game Bar ne filme pas en continu.")),
            Rate(L.T("Processeur sur secteur"), 10, i.MaxProcessorStateAc, v => Linear(v, 50, 100), v => v >= 100 ? L.T("Non limité") : L.Tf($"Limité à {v} %"),
                L.T("Maximum si le mode d'alimentation autorise 100 % du processeur.")),
            Rate(L.T("Protections Windows"), 10, protections, v => v / 2.0,
                v => v switch { 2 => L.T("Antivirus et pare-feu actifs"), 1 => L.T("Une protection inactive"), _ => L.T("Protections inactives") },
                L.T("La moitié des points pour l'antivirus, l'autre pour le pare-feu.")),
            Rate(L.T("Fichiers temporaires"), 5, i.TempBytes, v => 1 - Linear(v / Gio, 1, 10), v => L.Tf($"{v / Gio:0.0} Go"),
                L.T("Maximum sous 1 Go de fichiers temporaires supprimables, zéro à 10 Go.")),
            Rate(L.T("Fréquence de l'écran"), 5, hz, v => v >= i.MaxHz - 1 ? 1 : 0, v => L.Tf($"{v} Hz sur {i.MaxHz} Hz"),
                L.T("Tous les points si l'écran principal utilise sa fréquence maximale."))
        ];

        var measurable = criteria.Where(c => c.IsMeasured).Sum(c => c.MaxPoints);
        // Sous la moitié des points mesurables, un score serait trompeur.
        int? score = measurable < 50 ? null : (int)Math.Round(criteria.Sum(c => c.Points) * 100 / measurable);
        return new(score, criteria);
    }

    public static double Linear(double value, double zeroAt, double oneAt) => Math.Clamp((value - zeroAt) / (oneAt - zeroAt), 0, 1);

    private static ScoreCriterion Rate<T>(string name, double max, T? value, Func<T, double> ratio, Func<T, string> text, string rule) where T : struct =>
        value is { } v
            ? new(name, text(v), Math.Round(Math.Clamp(ratio(v), 0, 1) * max, 1), max, rule, true)
            : new(name, L.T("Non mesurable"), 0, max, rule + L.T(" Critère exclu du calcul."), false);
}
