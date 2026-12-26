using OptiLorz.Core;
using OptiLorz.Models;

namespace OptiLorz.Services;

public sealed record OptimizationStatus(OptimizationDefinition Definition, OptimizationState State, bool IsRecommended, string StateText, string? UnsupportedReason);

public sealed class OptimizationService(DiagnosticsService diagnostics, IRegistryStore registry, IAppLog log)
{
    public async Task<IReadOnlyList<OptimizationStatus>> EvaluateAsync()
    {
        var context = await diagnostics.GetContextAsync();
        return await Task.Run(() => OptimizationCatalog.All.Select(d => Evaluate(d, context)).ToList());
    }

    private OptimizationStatus Evaluate(OptimizationDefinition d, SystemContext context)
    {
        try
        {
            if (d.Unsupported(context, registry) is { } reason) return new(d, OptimizationState.Unsupported, false, L.T("Non pris en charge"), reason);
            var values = d.Writes.Select(w => (Write: w, Value: registry.Read(w.Target))).ToList();
            var applied = values.All(x => x.Write.IsSatisfied(x.Value));
            var text = string.Join(", ", values.Select(x => L.Tf($"{x.Write.Label} : {x.Write.Describe(x.Value)}")));
            return new(d, applied ? OptimizationState.Applied : OptimizationState.NotApplied, !applied && d.Recommended(context), text, null);
        }
        catch (Exception e)
        {
            log.Error($"État illisible : {d.Id}", e);
            return new(d, OptimizationState.Unknown, false, L.T("État illisible"), L.T("La valeur actuelle ne peut pas être sauvegardée : modification bloquée."));
        }
    }

    /// <summary>Prépare les écritures restantes, avec les valeurs avant et après affichées à l'utilisateur.</summary>
    public PlannedChange? Plan(OptimizationDefinition d, string group)
    {
        var writes = new List<PlannedRegistryWrite>();
        foreach (var w in d.Writes)
        {
            var current = registry.Read(w.Target);
            if (w.IsSatisfied(current)) continue;
            var desired = w.Desired(current);
            writes.Add(new(w.Target, w.Label, current, desired, w.Describe(current), w.Describe(desired)));
        }
        return writes.Count == 0 ? null : new(d.Id, d.Name, group, d.Risk, writes);
    }

    public bool IsSatisfied(string id) => OptimizationCatalog.Find(id)!.Writes.All(w => w.IsSatisfied(registry.Read(w.Target)));
}
