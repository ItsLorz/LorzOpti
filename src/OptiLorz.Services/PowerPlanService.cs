using OptiLorz.Core;
using OptiLorz.Infrastructure;
using OptiLorz.Models;

namespace OptiLorz.Services;

public sealed record PowerPlanState(
    PowerSchemeInfo Active, PowerSchemeInfo? OptiLorz, PowerSchemeInfo? Base,
    IReadOnlyList<PowerSchemeInfo> Schemes, IReadOnlyList<PowerSettingDifference> Differences);

/// <summary>Crée, active et supprime le seul profil OptiLorz. Les autres profils ne sont jamais modifiés.</summary>
public sealed class PowerPlanService(SettingsService settings, JournalService journal, ChangeCoordinator coordinator, IAppLog log) : IPowerProfile, IGameModePower
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    public Task<PowerPlanState> GetStateAsync() => Task.Run(() =>
    {
        var schemes = PowerSchemes.List();
        var own = FindOwn(schemes);
        var baseScheme = schemes.FirstOrDefault(s => s.Id == PowerPlanBlueprint.Balanced);
        var active = schemes.FirstOrDefault(s => s.IsActive) ?? new(PowerSchemes.GetActive(), PowerSchemes.ReadName(PowerSchemes.GetActive()), true);
        return new PowerPlanState(active, own, baseScheme, schemes, baseScheme is null ? [] : Compare(baseScheme.Id, own?.Id));
    });

    public Task<bool> ExistsAsync() => Task.Run(() => FindOwn(PowerSchemes.List()) is not null);

    public Task<bool> IsActiveAsync() => Task.Run(() => FindOwn(PowerSchemes.List()) is { IsActive: true });

    public static int? ReadMaxProcessorState()
    {
        try { return (int?)PowerSchemes.Read(PowerSchemes.GetActive(), PowerPlanBlueprint.Processor, PowerPlanBlueprint.MaxProcessorState, ac: true); }
        catch (System.ComponentModel.Win32Exception) { return null; }
    }

    private PowerSchemeInfo? FindOwn(IReadOnlyList<PowerSchemeInfo> schemes) =>
        settings.Current.OptiLorzSchemeId is { } id ? schemes.FirstOrDefault(s => s.Id == id && s.Name == PowerPlanBlueprint.Name) : null;

    private static List<PowerSettingDifference> Compare(Guid source, Guid? own)
    {
        var rows = new List<PowerSettingDifference>();
        foreach (var t in PowerPlanBlueprint.Build(SystemNative.HasBattery(), CpuDetector.Current))
        {
            var ac = PowerSchemes.Read(source, t.Subgroup, t.Setting, true);
            var dc = PowerSchemes.Read(source, t.Subgroup, t.Setting, false);
            if (ac is null || dc is null)
            {
                rows.Add(new(t.Name, t.Explanation, "–", "–", "–", "–", false));
                continue;
            }
            // Profil existant : valeurs réellement enregistrées. Sinon : valeurs prévues.
            var newAc = own is { } o1 ? PowerSchemes.Read(o1, t.Subgroup, t.Setting, true) ?? ac.Value : Target(t, t.Ac, ac.Value);
            var newDc = own is { } o2 ? PowerSchemes.Read(o2, t.Subgroup, t.Setting, false) ?? dc.Value : Target(t, t.Dc, dc.Value);
            rows.Add(new(t.Name, t.Explanation, t.Format(ac.Value), t.Format(newAc), t.Format(dc.Value), t.Format(newDc), true));
        }
        return rows;
    }

    private static uint Target(PowerTweak t, uint? wanted, uint current) =>
        wanted is { } w && PowerSchemes.Supports(t.Subgroup, t.Setting, w) ? w : current;

    /// <summary>Crée le profil sans l'activer : le Mode Jeu l'utilisera pendant les parties.</summary>
    public Task<OperationResult> CreateAsync(string group) => RunAsync(() =>
    {
        var schemes = PowerSchemes.List();
        if (FindOwn(schemes) is not null) return OperationResult.Ok();
        return Create(schemes, group, out _);
    });

    private OperationResult Create(IReadOnlyList<PowerSchemeInfo> schemes, string group, out PowerSchemeInfo own)
    {
        own = new(Guid.NewGuid(), PowerPlanBlueprint.Name, false);
        if (schemes.All(s => s.Id != PowerPlanBlueprint.Balanced)) return OperationResult.Fail(L.T("Le profil équilibré de Windows est absent : création impossible sur ce PC."));
        var creation = Record(ChangeKind.PowerSchemeCreation, L.T("Création du profil OPTILORZ ULTRA PERFORMANCE"), own, schemes.First(s => s.IsActive), group);
        settings.Current.OptiLorzSchemeId = own.Id;
        settings.Save();
        journal.Add([creation]);
        try
        {
            PowerSchemes.Duplicate(PowerPlanBlueprint.Balanced, own.Id);
            PowerSchemes.Rename(own.Id, PowerPlanBlueprint.Name, PowerPlanBlueprint.Description);
            var applied = Configure(own.Id);
            creation.Status = RecordStatus.Applied;
            creation.Note = L.Tf($"{applied} réglages pris en charge par ce PC.");
            journal.Update();
            log.Info($"Profil d'alimentation créé : {own.Id}, {applied} réglages.");
            return OperationResult.Ok();
        }
        catch (Exception e)
        {
            var id = own.Id;
            if (PowerSchemes.List().Any(s => s.Id == id)) PowerSchemes.Delete(id);
            settings.Current.OptiLorzSchemeId = null;
            settings.Save();
            creation.Status = RecordStatus.Failed;
            creation.Note = e.Message;
            journal.Update();
            throw;
        }
    }

    /// <summary>Crée le profil si nécessaire, puis l'active.</summary>
    public Task<OperationResult> ActivateAsync() => RunAsync(() =>
    {
        var schemes = PowerSchemes.List();
        var previous = schemes.First(s => s.IsActive);
        var own = FindOwn(schemes);
        if (own is not null) FollowWindows(own.Id);
        if (own is { IsActive: true }) return OperationResult.Ok(L.T("Le profil est déjà actif."));

        if (own is null && Create(schemes, L.T("Alimentation"), out own) is { Success: false } failure) return failure;

        var activation = Record(ChangeKind.PowerActivation, L.T("Activation du profil OPTILORZ ULTRA PERFORMANCE"), own, previous);
        journal.Add([activation]);
        try
        {
            PowerSchemes.SetActive(own.Id);
            if (PowerSchemes.GetActive() != own.Id) throw new IOException(L.T("Windows n'a pas conservé le profil demandé."));
            activation.Status = RecordStatus.Applied;
        }
        catch (Exception e)
        {
            activation.Status = RecordStatus.Failed;
            activation.Note = e.Message;
            journal.Update();
            throw;
        }
        journal.Update();
        log.Info($"Profil actif : {own.Name} (précédent : {previous.Name})");
        return OperationResult.Ok(L.T("OPTILORZ ULTRA PERFORMANCE est actif."));
    });

    /// <summary>Dernier profil utilisé avant celui d'OptiLorz, y compris si celui-ci a été réactivé au démarrage du PC.</summary>
    public PowerChangeItem? Previous => journal.All.FirstOrDefault(r => r.Kind == ChangeKind.PowerActivation && r.Status is RecordStatus.Applied or RecordStatus.Restored && r.Power is not null)?.Power;

    /// <summary>Revient au profil utilisé avant l'activation.</summary>
    public async Task<OperationResult> DeactivateAsync()
    {
        var active = journal.Active.Where(r => r.Kind == ChangeKind.PowerActivation).ToList();
        if (active.Count > 0) return await coordinator.RestoreAsync(active);
        return await RunAsync(() =>
        {
            var target = PowerSchemes.List().FirstOrDefault(s => s.Id == Previous?.PreviousSchemeId)?.Id ?? PowerPlanBlueprint.Balanced;
            PowerSchemes.SetActive(target);
            return OperationResult.Ok(L.Tf($"{PowerSchemes.ReadName(target)} est actif."));
        });
    }

    /// <summary>Supprime uniquement le profil créé par OptiLorz, après être revenu au profil précédent.</summary>
    public Task<OperationResult> DeleteAsync() =>
        coordinator.RestoreAsync(journal.Active.Where(r => r.Kind is ChangeKind.PowerActivation or ChangeKind.PowerSchemeCreation).ToList());

    /// <summary>Un profil créé par la version 1.x peut contenir une valeur que ce processeur doit laisser à Windows : elle est réalignée.</summary>
    private void FollowWindows(Guid own)
    {
        foreach (var t in PowerPlanBlueprint.Build(SystemNative.HasBattery(), CpuDetector.Current).Where(t => t.FollowsWindows))
        {
            foreach (var ac in new[] { true, false })
            {
                if (PowerSchemes.Read(PowerPlanBlueprint.Balanced, t.Subgroup, t.Setting, ac) is not { } value || PowerSchemes.Read(own, t.Subgroup, t.Setting, ac) == value) continue;
                PowerSchemes.Write(own, t.Subgroup, t.Setting, ac, value);
                log.Info($"Profil OptiLorz : « {t.Name} » suit de nouveau Windows.");
            }
        }
    }

    private static int Configure(Guid scheme)
    {
        var count = 0;
        foreach (var t in PowerPlanBlueprint.Build(SystemNative.HasBattery(), CpuDetector.Current))
        {
            if (PowerSchemes.Read(scheme, t.Subgroup, t.Setting, true) is null) continue;
            if (t.Ac is { } ac && PowerSchemes.Supports(t.Subgroup, t.Setting, ac)) { PowerSchemes.Write(scheme, t.Subgroup, t.Setting, true, ac); count++; }
            if (t.Dc is { } dc && PowerSchemes.Supports(t.Subgroup, t.Setting, dc)) PowerSchemes.Write(scheme, t.Subgroup, t.Setting, false, dc);
        }
        return count;
    }

    private static ChangeRecord Record(ChangeKind kind, string title, PowerSchemeInfo own, PowerSchemeInfo previous, string group = "Alimentation") => new()
    {
        SourceId = "power-plan", Title = title, Group = group, Kind = kind,
        Power = new() { SchemeId = own.Id, SchemeName = own.Name, PreviousSchemeId = previous.Id, PreviousSchemeName = previous.Name }
    };

    private async Task<OperationResult> RunAsync(Func<OperationResult> action)
    {
        await _gate.WaitAsync();
        try { return await Task.Run(action); }
        catch (Exception e)
        {
            log.Error("Opération d'alimentation impossible", e);
            return ProblemGuide.Fail(L.T("Windows a refusé l'opération"), e);
        }
        finally { _gate.Release(); }
    }
}
