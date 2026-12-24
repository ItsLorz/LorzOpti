using OptiLorz.Core;
using OptiLorz.Models;

namespace OptiLorz.Services;

/// <summary>Élément proposé par « OPTIMISER MON PC ». Rien n'est appliqué sans figurer dans cette liste.</summary>
public sealed record OneClickItem(string Id, string Title, string Description, string Impact, bool SelectedByDefault);

public sealed record OneClickPlan(CpuProfile Cpu, int? ScoreBefore, IReadOnlyList<OneClickItem> Items, IReadOnlyList<string> AdvancedLeftOut);

public sealed record OneClickResult(bool Success, string Message, int Applied, IReadOnlyList<string> Failures, int? ScoreBefore, AnalysisResult? After);

/// <summary>
/// Optimisation en un clic : analyse, liste à cocher, point de restauration, application vérifiée, nouvelle analyse.
/// Les réglages avancés n'y figurent jamais.
/// </summary>
public sealed class OneClickService(
    Func<IProgress<(double Percent, string Step)>, Task<AnalysisResult>> analyze, OptimizationService optimizations,
    ChangeCoordinator coordinator, IPowerProfile power, Func<CpuProfile> cpu, IAppLog log)
{
    public const string PowerItem = "power-plan";

    public async Task<OneClickPlan> PrepareAsync(AnalysisResult analysis)
    {
        var items = analysis.Optimizations
            .Where(o => o.State == OptimizationState.NotApplied && o.Definition.Risk == RiskLevel.Safe)
            .OrderByDescending(o => o.IsRecommended)
            .Select(o => new OneClickItem(o.Definition.Id, o.Definition.Name, o.Definition.Description, o.Definition.Impact, o.IsRecommended)).ToList();
        var profile = cpu();
        if (!await power.IsActiveAsync())
        {
            // Sur un portable, le choix reste à l'utilisateur : le profil augmente la consommation sur secteur.
            items.Insert(0, new(PowerItem, "Profil " + PowerPlanBlueprint.Name, $"{profile.Label} : {profile.Strategy}",
                "Consommation et chaleur un peu plus élevées sur secteur. Vos autres profils ne sont pas modifiés.", !analysis.System.HasBattery));
        }
        var advanced = analysis.Optimizations.Where(o => o is { State: OptimizationState.NotApplied, IsRecommended: true } && o.Definition.Risk == RiskLevel.Advanced).Select(o => o.Definition.Name).ToList();
        return new(profile, analysis.Score.Score, items, advanced);
    }

    public async Task<OneClickResult> ApplyAsync(OneClickPlan plan, IReadOnlyCollection<string> selected, bool createRestorePoint, IProgress<(double Percent, string Step)> progress)
    {
        // Seuls les éléments réellement affichés peuvent être appliqués.
        var chosen = plan.Items.Where(i => selected.Contains(i.Id)).ToList();
        if (chosen.Count == 0) return new(false, "Aucun réglage sélectionné.", 0, [], plan.ScoreBefore, null);

        if (createRestorePoint)
        {
            progress.Report((5, "Création du point de restauration"));
            var point = await coordinator.EnsureRestorePointAsync();
            if (!point.Success) return new(false, point.Message, 0, [], plan.ScoreBefore, null);
        }

        var failures = new List<string>();
        var applied = 0;
        for (var i = 0; i < chosen.Count; i++)
        {
            var item = chosen[i];
            progress.Report((20 + 50.0 * i / chosen.Count, item.Title));
            // Un échec n'empêche pas les réglages suivants : chacun a sa propre sauvegarde.
            var result = await ApplyOneAsync(item);
            if (result.Success) applied++;
            else failures.Add($"{item.Title} : {result.Message}");
        }

        AnalysisResult? after = null;
        try { after = await analyze(new Progress<(double Percent, string Step)>(p => progress.Report((70 + p.Percent * 0.3, p.Step)))); }
        catch (Exception e) { log.Error("Nouvelle analyse impossible après l'optimisation", e); }
        log.Info($"Optimisation en un clic : {applied} réglages appliqués, {failures.Count} échecs.");
        var message = failures.Count == 0 ? $"{applied} réglage(s) appliqué(s)." : $"{applied} réglage(s) appliqué(s), {failures.Count} refusé(s).";
        return new(failures.Count == 0, message, applied, failures, plan.ScoreBefore, after);
    }

    private async Task<OperationResult> ApplyOneAsync(OneClickItem item)
    {
        if (item.Id == PowerItem) return await power.ActivateAsync();
        try
        {
            if (OptimizationCatalog.Find(item.Id) is not { Risk: RiskLevel.Safe } definition) return OperationResult.Fail("Réglage non autorisé en un clic.");
            return optimizations.Plan(definition, definition.IsGaming ? "Gaming" : "Windows") is { } change
                ? await coordinator.ApplyAsync([change], createRestorePoint: false) : OperationResult.Ok();
        }
        catch (Exception e) when (e is NotSupportedException or IOException or UnauthorizedAccessException or System.Security.SecurityException) { return OperationResult.Fail(e.Message); }
    }
}

/// <summary>Ce que l'optimisation en un clic a besoin de savoir du profil d'alimentation.</summary>
public interface IPowerProfile
{
    Task<bool> IsActiveAsync();
    Task<OperationResult> ActivateAsync();
}
