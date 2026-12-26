using OptiLorz.Core;
using OptiLorz.Infrastructure;
using OptiLorz.Models;

namespace OptiLorz.Services;

public sealed record AnalysisResult(
    DateTime Date, SystemSnapshot System, ScoreReport Score,
    IReadOnlyList<OptimizationStatus> Optimizations, IReadOnlyList<StartupEntry> Startup, long TempBytes)
{
    public int RecommendedCount => Optimizations.Count(o => o.IsRecommended);
    private int AppliedCount => Optimizations.Count(o => o.State == OptimizationState.Applied);
    /// <summary>Part des réglages utiles à ce PC déjà en place : appliqués / (appliqués + recommandés).</summary>
    public int OptimizationLevel => AppliedCount + RecommendedCount == 0 ? 100 : (int)Math.Round(AppliedCount * 100.0 / (AppliedCount + RecommendedCount));
}

public sealed class AnalysisService(DiagnosticsService diagnostics, OptimizationService optimizations, StartupService startup, CleanupService cleanup, IAppLog log)
{
    public async Task<AnalysisResult> RunAsync(IProgress<(double Percent, string Step)> progress)
    {
        progress.Report((8, L.T("Lecture du matériel")));
        var system = await diagnostics.GetSnapshotAsync(refresh: true);
        progress.Report((40, L.T("Examen des réglages Windows")));
        var states = await optimizations.EvaluateAsync();
        progress.Report((58, L.T("Programmes au démarrage")));
        var entries = await startup.ListAsync();
        progress.Report((76, L.T("Fichiers temporaires")));
        var temp = await cleanup.EstimateTempAsync();
        progress.Report((92, L.T("Calcul du score")));

        var (total, available) = SystemNative.Memory();
        var screen = system.Displays.FirstOrDefault(d => d.IsPrimary);
        bool? Security(string id) => system.Security.FirstOrDefault(s => s.Id == id)?.Enabled;
        bool? Applied(string id) => states.First(s => s.Definition.Id == id).State switch { OptimizationState.Applied => true, OptimizationState.NotApplied => false, _ => null };

        var score = ScoreCalculator.Compute(new()
        {
            SystemFreePercent = system.SystemVolume?.FreePercent,
            SystemDisk = system.SystemVolume?.Kind ?? DiskKind.Unknown,
            RamAvailablePercent = total > 0 ? available * 100.0 / total : null,
            StartupEnabled = entries.Count(e => e.IsEnabled),
            GameMode = Applied("game-mode"),
            BackgroundRecording = Applied("background-recording") is { } off ? !off : null,
            MaxProcessorStateAc = PowerPlanService.ReadMaxProcessorState(),
            TempBytes = temp,
            Antivirus = Security("antivirus"),
            Firewall = Security("firewall"),
            CurrentHz = screen?.CurrentHz,
            MaxHz = screen?.MaxHz
        });
        log.Info($"Analyse terminée : score {score.Score?.ToString() ?? "indisponible"}.");
        progress.Report((100, L.T("Analyse terminée")));
        return new(DateTime.Now, system, score, states, entries, temp);
    }
}

/// <summary>Lancement d'OptiLorz avec Windows, désactivé par défaut et limité au compte de l'utilisateur.</summary>
public sealed class AutoStartService(IRegistryStore registry, IAppLog log)
{
    private static readonly RegistryTarget Target = new(RegistryRoot.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Run", "OptiLorz");

    public bool IsEnabled => registry.Read(Target) is not null;

    public void RepairPath(string exe) => LogonEntry.Repair(registry, Target, RegistryValue.Text($"\"{exe}\""), log);

    public void Set(bool enabled)
    {
        if (enabled) registry.Write(Target, RegistryValue.Text($"\"{Environment.ProcessPath}\""));
        else registry.Delete(Target);
        log.Info(enabled ? "Démarrage avec Windows activé." : "Démarrage avec Windows désactivé.");
    }
}
