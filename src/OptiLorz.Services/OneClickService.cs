using OptiLorz.Core;
using OptiLorz.Models;

namespace OptiLorz.Services;

/// <summary>Élément proposé par « OPTIMISER MON PC ». Rien n'est appliqué sans figurer dans cette liste.</summary>
public sealed record OneClickItem(string Id, string Title, string Description, string Impact, bool SelectedByDefault, OneClickArea Area = OneClickArea.Windows);

/// <summary>Étapes de l'optimisation, dans l'ordre où elles sont appliquées.</summary>
public enum OneClickArea { Power, Startup, Privacy, Windows }

public sealed record OneClickPlan(CpuProfile Cpu, int? ScoreBefore, IReadOnlyList<OneClickItem> Items, IReadOnlyList<string> AdvancedLeftOut)
{
    /// <summary>Programmes qui ne se lanceraient plus avec Windows.</summary>
    public IReadOnlyList<StartupEntry> Startup { get; init; } = [];
}

public sealed record OneClickResult(bool Success, string Message, int Applied, IReadOnlyList<string> Failures, int? ScoreBefore, AnalysisResult? After)
{
    /// <summary>Ce qui a empêché toute l'optimisation, pour l'expliquer.</summary>
    public OperationResult? Cause { get; init; }
}

/// <summary>
/// Optimisation en un clic : analyse, liste à cocher, point de restauration, application vérifiée, nouvelle analyse.
/// Les réglages avancés n'y figurent jamais.
/// </summary>
public sealed class OneClickService(
    Func<IProgress<(double Percent, string Step)>, Task<AnalysisResult>> analyze, OptimizationService optimizations,
    ChangeCoordinator coordinator, IPowerProfile power, Func<CpuProfile> cpu, IAppLog log, Func<StartupEntry, PlannedChange>? disableStartup = null)
{
    public const string PowerItem = "power-plan", StartupItem = "startup-apps";

    public async Task<OneClickPlan> PrepareAsync(AnalysisResult analysis)
    {
        var items = analysis.Optimizations
            .Where(o => o.State == OptimizationState.NotApplied && o.Definition.Risk == RiskLevel.Safe)
            .OrderByDescending(o => o.IsRecommended)
            .Select(o => new OneClickItem(o.Definition.Id, o.Definition.Name, o.Definition.Description, o.Definition.Impact, o.IsRecommended, o.Definition.IsPrivacy ? OneClickArea.Privacy : OneClickArea.Windows))
            .OrderBy(i => i.Area).ToList();
        IReadOnlyList<StartupEntry> startup = disableStartup is null ? []
            : analysis.Startup.Where(e => e is { IsEnabled: true, IsProtected: false } && AppPolicy.CanSkipAtStartup(e.Name, e.Command)).ToList();
        if (startup.Count > 0)
            items.Insert(0, new(StartupItem, L.T("Alléger le démarrage de Windows"), L.Tf($"Ces programmes ne se lancent plus tout seuls : {Names(startup)}. Ils s'ouvrent normalement quand vous en avez besoin."),
                L.T("Leurs notifications et leurs mises à jour attendent que vous les ouvriez."), true, OneClickArea.Startup));
        var profile = cpu();
        if (!await power.IsActiveAsync())
        {
            // Sur un portable, le choix reste à l'utilisateur : le profil augmente la consommation sur secteur.
            items.Insert(0, new(PowerItem, L.T("Profil ") + PowerPlanBlueprint.Name, L.Tf($"{profile.Label} : {profile.Strategy}"),
                L.T("Consommation et chaleur un peu plus élevées sur secteur. Vos autres profils ne sont pas modifiés."), !analysis.System.HasBattery, OneClickArea.Power));
        }
        var advanced = analysis.Optimizations.Where(o => o is { State: OptimizationState.NotApplied, IsRecommended: true } && o.Definition.Risk == RiskLevel.Advanced).Select(o => o.Definition.Name).ToList();
        return new(profile, analysis.Score.Score, items, advanced) { Startup = startup };
    }

    public static string Names(IEnumerable<StartupEntry> entries) => string.Join(", ", entries.Select(e => e.DisplayName).Distinct(StringComparer.CurrentCultureIgnoreCase));

    /// <summary>Ce qui peut ralentir ou fragiliser ce PC et qu'OptiLorz ne règle pas à la place de l'utilisateur.</summary>
    public static IReadOnlyList<string> LeftToUser(AnalysisResult r)
    {
        var tips = new List<string>();
        if (r.System.Security.Any(s => s.Id is "antivirus" or "firewall" && s.Enabled == false)) tips.Add(L.T("Une protection de Windows est désactivée : réactivez-la dans Sécurité Windows."));
        if (r.System.SystemVolume is { FreePercent: < 10 } v) tips.Add(L.Tf($"Il ne reste que {v.FreePercent:0} % d'espace sur le disque de Windows : libérez de la place."));
        if (r.System.Displays.FirstOrDefault(d => d.IsPrimary) is { } d && d.CurrentHz < d.MaxHz - 1) tips.Add(L.Tf($"Votre écran tourne à {d.CurrentHz} Hz au lieu de {d.MaxHz} Hz : changez-le dans Paramètres, Affichage."));
        if (r.System.Windows.RebootPending == true) tips.Add(L.T("Windows attend un redémarrage pour terminer ses mises à jour."));
        return tips;
    }

    /// <summary>Vrai seulement si Windows a confirmé que l'antivirus et le pare-feu sont actifs.</summary>
    public static bool IsProtected(AnalysisResult r) => new[] { "antivirus", "firewall" }.All(id => r.System.Security.Any(s => s.Id == id && s.Enabled == true));

    public async Task<OneClickResult> ApplyAsync(OneClickPlan plan, IReadOnlyCollection<string> selected, bool createRestorePoint, IProgress<(double Percent, string Step)> progress)
    {
        // Seuls les éléments réellement affichés peuvent être appliqués.
        var chosen = plan.Items.Where(i => selected.Contains(i.Id)).ToList();
        if (chosen.Count == 0) return new(false, L.T("Aucun réglage sélectionné."), 0, [], plan.ScoreBefore, null);

        // Les programmes installés pour tous les comptes demandent l'accord de Windows : il sert aussi au point de restauration.
        string? machineError = null;
        var startup = chosen.Any(i => i.Id == StartupItem) && disableStartup is not null ? plan.Startup : [];
        if (startup.Any(e => e.RequiresAdmin))
        {
            progress.Report((5, L.T("Création du point de restauration")));
            var machine = await coordinator.ApplyAsync(startup.Where(e => e.RequiresAdmin).Select(disableStartup!).ToList(), createRestorePoint);
            if (!machine.Success) machineError = machine.Message;
            if (createRestorePoint && !coordinator.HasRecentRestorePoint) return new(false, machine.Message, 0, [], plan.ScoreBefore, null) { Cause = machine };
        }
        else if (createRestorePoint)
        {
            progress.Report((5, L.T("Création du point de restauration")));
            var point = await coordinator.EnsureRestorePointAsync();
            if (!point.Success) return new(false, point.Message, 0, [], plan.ScoreBefore, null) { Cause = point };
        }

        var failures = new List<string>();
        var applied = 0;
        for (var i = 0; i < chosen.Count; i++)
        {
            var item = chosen[i];
            progress.Report((20 + 50.0 * i / chosen.Count, item.Title));
            // Un échec n'empêche pas les réglages suivants : chacun a sa propre sauvegarde.
            var result = item.Id == StartupItem ? await LightenStartupAsync(startup, machineError) : await ApplyOneAsync(item);
            if (result.Success) applied++;
            else failures.Add(L.Tf($"{item.Title} : {result.Message}"));
        }

        AnalysisResult? after = null;
        try { after = await analyze(new Progress<(double Percent, string Step)>(p => progress.Report((70 + p.Percent * 0.3, p.Step)))); }
        catch (Exception e) { log.Error("Nouvelle analyse impossible après l'optimisation", e); }
        log.Info($"Optimisation en un clic : {applied} réglages appliqués, {failures.Count} échecs.");
        var message = failures.Count == 0 ? L.Tf($"{applied} réglage(s) appliqué(s).") : L.Tf($"{applied} réglage(s) appliqué(s), {failures.Count} refusé(s).");
        return new(failures.Count == 0, message, applied, failures, plan.ScoreBefore, after);
    }

    private async Task<OperationResult> LightenStartupAsync(IReadOnlyList<StartupEntry> startup, string? machineError)
    {
        var own = startup.Where(e => !e.RequiresAdmin).Select(disableStartup!).ToList();
        var result = own.Count == 0 ? OperationResult.Ok() : await coordinator.ApplyAsync(own, createRestorePoint: false);
        return result.Success && machineError is not null ? OperationResult.Fail(machineError) : result;
    }

    private async Task<OperationResult> ApplyOneAsync(OneClickItem item)
    {
        if (item.Id == PowerItem) return await power.ActivateAsync();
        try
        {
            if (OptimizationCatalog.Find(item.Id) is not { Risk: RiskLevel.Safe } definition) return OperationResult.Fail(L.T("Réglage non autorisé en un clic."));
            return optimizations.Plan(definition, definition.IsGaming ? L.T("Gaming") : "Windows") is { } change
                ? await coordinator.ApplyAsync([change], createRestorePoint: false) : OperationResult.Ok();
        }
        catch (Exception e) when (e is NotSupportedException or IOException or UnauthorizedAccessException or System.Security.SecurityException) { return ProblemGuide.Fail(L.T("Réglage impossible"), e); }
    }
}

/// <summary>Ce que l'optimisation en un clic a besoin de savoir du profil d'alimentation.</summary>
public interface IPowerProfile
{
    Task<bool> IsActiveAsync();
    Task<OperationResult> ActivateAsync();
}
