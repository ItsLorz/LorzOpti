using OptiLorz.Core;
using OptiLorz.Infrastructure;
using OptiLorz.Models;

namespace OptiLorz.Services;

/// <summary>
/// Passage unique de toutes les modifications système : sauvegarde vérifiée, point de restauration,
/// écriture, contrôle par relecture, puis retour en arrière possible.
/// </summary>
public sealed class ChangeCoordinator(IRegistryStore registry, IElevationBroker broker, JournalService journal, SettingsService settings, IAppLog log,
    ITaskStore? tasks = null, INvidiaProfiles? nvidia = null)
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    public bool HasRecentRestorePoint => settings.HasRecentRestorePoint;

    public static bool RequiresRestorePoint(IEnumerable<PlannedChange> plans) => plans.Any(p => p.Risk == RiskLevel.Advanced);

    public async Task<OperationResult> ApplyAsync(IReadOnlyList<PlannedChange> plans, bool createRestorePoint)
    {
        if (plans.Count == 0) return OperationResult.Fail(L.T("Aucune modification à appliquer."));
        if (plans.Any(p => p.Risk == RiskLevel.NotRecommended)) return OperationResult.Fail(L.T("OptiLorz n'applique pas les réglages non recommandés."));
        await _gate.WaitAsync();
        try
        {
            return await Task.Run(() => ApplyCoreAsync(plans, createRestorePoint || RequiresRestorePoint(plans)));
        }
        catch (Exception e)
        {
            log.Error("Application interrompue", e);
            return ProblemGuide.Fail(L.T("La sauvegarde ou l'écriture a échoué"), e);
        }
        finally { _gate.Release(); }
    }

    /// <summary>Crée un point de restauration seul, pour les opérations qui ne passent pas par le registre.</summary>
    public async Task<OperationResult> EnsureRestorePointAsync()
    {
        if (settings.HasRecentRestorePoint) return OperationResult.Ok();
        await _gate.WaitAsync();
        try
        {
            var response = await broker.ExecuteAsync(new(true, "OptiLorz - avant modification", []));
            if (!response.Success) return response.ToFailure();
            settings.Current.LastRestorePoint = DateTimeOffset.Now;
            settings.Save();
            log.Info("Point de restauration Windows disponible.");
            return OperationResult.Ok();
        }
        finally { _gate.Release(); }
    }

    private async Task<OperationResult> ApplyCoreAsync(IReadOnlyList<PlannedChange> plans, bool restorePoint)
    {
        // 1. Les valeurs confirmées à l'écran doivent être encore celles du PC.
        foreach (var write in plans.SelectMany(p => p.Writes))
        {
            if (registry.Read(write.Target) != write.Current)
                return OperationResult.Fail(L.Tf($"« {write.Label} » a changé depuis l'analyse. Relancez l'analyse avant d'appliquer."), ProblemKind.Changed);
            if (write.Target.Root != RegistryRoot.LocalMachine) continue;
            // Le retour en arrière doit lui aussi être accepté par le processus administrateur.
            foreach (var value in new[] { write.Desired, write.Current })
                if (!BrokerPolicy.IsAllowed(new(write.Target, value), _ => true, out var reason))
                    return OperationResult.Fail(L.Tf($"Retour en arrière non garanti, modification bloquée. {reason}"));
        }

        // 2. Sauvegarde des valeurs initiales, relue avant d'aller plus loin.
        var records = plans.Select(p => new ChangeRecord
        {
            SourceId = p.SourceId, Title = p.Title, Group = p.Group, Kind = ChangeKind.Registry,
            Registry = p.Writes.Select(w => new RegistryChangeItem { Target = w.Target, Label = w.Label, Before = w.Current, After = w.Desired }).ToList()
        }).ToList();
        journal.Add(records);

        // 3. Point de restauration et écritures HKLM, en une seule autorisation.
        var machine = plans.SelectMany(p => p.Writes).Where(w => w.Target.Root == RegistryRoot.LocalMachine)
            .Select(w => new BrokerWrite(w.Target, w.Desired)).ToList();
        var needsPoint = restorePoint && !settings.HasRecentRestorePoint;
        if (needsPoint || machine.Count > 0)
        {
            var response = await broker.ExecuteAsync(new(needsPoint, "OptiLorz - avant modification", machine));
            if (response.RestorePointReady)
            {
                settings.Current.LastRestorePoint = DateTimeOffset.Now;
                settings.Save();
                log.Info("Point de restauration Windows disponible.");
            }
            if (!response.Success)
            {
                // Si la réponse s'est perdue après une écriture, la modification doit rester visible et restaurable.
                foreach (var r in records)
                {
                    r.Status = r.Registry.All(i => Matches(i.Target, i.Before)) ? RecordStatus.Failed : RecordStatus.Pending;
                    r.Note = response.Message;
                }
                journal.Update();
                log.Warn("Modification annulée : " + response.Message);
                return response.ToFailure();
            }
        }

        // 4. Écritures de l'utilisateur, puis contrôle de chaque valeur.
        var failures = new List<string>();
        foreach (var record in records)
        {
            try
            {
                foreach (var item in record.Registry.Where(i => i.Target.Root == RegistryRoot.CurrentUser)) registry.Write(item.Target, item.After);
                var wrong = record.Registry.FirstOrDefault(i => registry.Read(i.Target) != i.After);
                if (wrong is not null) throw new IOException(L.Tf($"« {wrong.Label} » n'a pas conservé la valeur demandée."));
                record.Status = RecordStatus.Applied;
                log.Info($"Appliqué : {record.Title} ({string.Join(", ", record.Registry.Select(i => $"{i.Target.Display} : {i.Before?.ToString() ?? "absent"} -> {i.After}"))})");
            }
            catch (Exception e)
            {
                foreach (var item in record.Registry.Where(i => i.Target.Root == RegistryRoot.CurrentUser)) TryPut(item.Target, item.Before);
                var restored = record.Registry.All(i => Matches(i.Target, i.Before));
                // Un échec non annulé reste « en attente » pour rester visible et restaurable.
                record.Status = restored ? RecordStatus.Failed : RecordStatus.Pending;
                record.Note = e.Message;
                failures.Add(record.Title);
                log.Error($"Échec : {record.Title}", e);
            }
        }
        journal.Update();
        ShellNotifier.SettingsChanged();
        return failures.Count == 0
            ? OperationResult.Ok(records.Count == 1 ? L.Tf($"{records[0].Title} : modification appliquée.") : L.Tf($"{records.Count} modifications appliquées."))
            : OperationResult.Fail(L.T("Non appliqué : ") + string.Join(", ", failures) + (records.Any(r => r.Status == RecordStatus.Pending)
                ? L.T(". Une valeur n'a pas pu être remise : ouvrez la page Restauration.")
                : L.T(". Les valeurs initiales ont été remises.")), ProblemKind.NotKept);
    }

    /// <summary>Active ou désactive la tâche planifiée d'un logiciel tiers. Réglage avancé : le point de restauration est obligatoire.</summary>
    public Task<OperationResult> SetTaskAsync(string path, bool enabled) => GuardAsync(async () =>
    {
        if (tasks?.Read(path) is not { } state) return OperationResult.Fail(L.T("Cette tâche planifiée n'existe plus."));
        if (AppPolicy.GetTaskProtectionReason(state.Path, state.Author, state.Action) is { } reason) return OperationResult.Fail(L.T("Tâche protégée. ") + reason);
        if (state.Enabled == enabled) return OperationResult.Ok(L.T("Cette tâche est déjà dans cet état."));
        var name = path[(path.LastIndexOf('\\') + 1)..];
        var record = new ChangeRecord { SourceId = "task:" + path, Title = L.Tf($"{(enabled ? L.T("Activer") : L.T("Désactiver"))} la tâche {name}"), Group = "Tâches planifiées", Kind = ChangeKind.ScheduledTask, Task = new(state.Path, state.Enabled, enabled) };
        journal.Add([record]);
        var needsPoint = !settings.HasRecentRestorePoint;
        var response = await broker.ExecuteAsync(new(needsPoint, RestorePointName, []) { Tasks = [new(state.Path, enabled)] });
        if (response.RestorePointReady) RememberRestorePoint();
        return Conclude(record, tasks.Read(path)?.Enabled == enabled, tasks.Read(path)?.Enabled == state.Enabled, response.ToFailure());
    });

    /// <summary>Mode « Performances maximales » du pilote NVIDIA, pour un seul jeu. Réglage avancé.</summary>
    public Task<OperationResult> SetNvidiaPowerAsync(string executable, string game) => GuardAsync(async () =>
    {
        const uint maximum = 1;
        if (nvidia is not { IsAvailable: true }) return OperationResult.Fail(L.T("Aucun pilote NVIDIA compatible n'a été trouvé."));
        if (nvidia.Find(executable) is not { } state) return OperationResult.Fail(L.T("Le pilote NVIDIA n'a pas de profil pour ce jeu. Ajoutez-le dans le Panneau de configuration NVIDIA."));
        if (state.PowerMode == maximum) return OperationResult.Ok(L.T("Ce réglage est déjà actif pour ce jeu."));
        if (!settings.HasRecentRestorePoint)
        {
            var point = await broker.ExecuteAsync(new(true, RestorePointName, []));
            if (!point.Success) return point.ToFailure();
            RememberRestorePoint();
        }
        var record = new ChangeRecord { SourceId = "nvidia:" + Path.GetFileName(executable).ToLowerInvariant(), Title = L.Tf($"Alimentation GPU maximale pour {game}"), Group = "Gaming", Kind = ChangeKind.NvidiaProfile, Nvidia = new(Path.GetFileName(executable), state.Name, state.PowerMode, maximum) };
        journal.Add([record]);
        var failure = OperationResult.Fail("");
        try { nvidia.Write(executable, maximum); }
        catch (IOException e) { failure = ProblemGuide.Fail(L.T("Réglage NVIDIA refusé"), e); }
        var now = nvidia.Find(executable)?.PowerMode;
        return Conclude(record, now == maximum, now == state.PowerMode, failure);
    });

    private const string RestorePointName = "OptiLorz - avant modification";

    /// <summary>Le résultat vient toujours d'une relecture. Un état intermédiaire reste visible et restaurable.</summary>
    private OperationResult Conclude(ChangeRecord record, bool applied, bool unchanged, OperationResult failure)
    {
        var message = failure.Message;
        record.Status = applied ? RecordStatus.Applied : unchanged ? RecordStatus.Failed : RecordStatus.Pending;
        if (!applied) record.Note = message;
        journal.Update();
        log.Info($"{record.Title} : {record.Status} {message}");
        return applied ? OperationResult.Ok(L.Tf($"{record.Title} : modification appliquée.")) : message.Length > 0 ? failure : OperationResult.Fail(L.T("Windows n'a pas conservé ce réglage."), ProblemKind.NotKept);
    }

    private void RememberRestorePoint()
    {
        settings.Current.LastRestorePoint = DateTimeOffset.Now;
        settings.Save();
        log.Info("Point de restauration Windows disponible.");
    }

    private async Task<OperationResult> GuardAsync(Func<Task<OperationResult>> action)
    {
        await _gate.WaitAsync();
        try { return await Task.Run(action); }
        catch (Exception e)
        {
            log.Error("Modification interrompue", e);
            return ProblemGuide.Fail(L.T("La sauvegarde ou la modification a échoué"), e);
        }
        finally { _gate.Release(); }
    }

    public async Task<OperationResult> RestoreAsync(IReadOnlyList<ChangeRecord> records)
    {
        var targets = records.Where(r => r.IsReversible && r.Status is RecordStatus.Applied or RecordStatus.Pending)
            .OrderByDescending(r => r.Date).ToList();
        if (targets.Count == 0) return OperationResult.Ok(L.T("Rien à restaurer."));
        await _gate.WaitAsync();
        try
        {
            return await Task.Run(() => RestoreCoreAsync(targets));
        }
        catch (Exception e)
        {
            log.Error("Restauration interrompue", e);
            return ProblemGuide.Fail(L.T("Restauration interrompue"), e);
        }
        finally { _gate.Release(); }
    }

    private async Task<OperationResult> RestoreCoreAsync(List<ChangeRecord> targets)
    {
        // Pour une même valeur modifiée plusieurs fois, la plus ancienne sauvegarde passe en dernier et l'emporte.
        var machine = targets.SelectMany(r => r.Registry).Where(i => i.Target.Root == RegistryRoot.LocalMachine)
            .GroupBy(i => i.Target).Select(g => g.Last()).Where(i => !Matches(i.Target, i.Before))
            .Select(i => new BrokerWrite(i.Target, i.Before)).ToList();
        var taskWrites = targets.Where(r => r.Task is not null).GroupBy(r => r.Task!.Path).Select(g => g.Last().Task!)
            .Where(t => tasks?.Read(t.Path) is { } now && now.Enabled != t.WasEnabled).Select(t => new BrokerTaskWrite(t.Path, t.WasEnabled)).ToList();
        var finalTasks = targets.Where(r => r.Task is not null).GroupBy(r => r.Task!.Path).ToDictionary(g => g.Key, g => g.Last().Task!.WasEnabled);
        string? machineError = null;
        var cause = OperationResult.Ok();
        if (machine.Count > 0 || taskWrites.Count > 0)
        {
            var response = await broker.ExecuteAsync(new(false, "", machine) { Tasks = taskWrites });
            if (!response.Success) (machineError, cause) = (response.Message, response.ToFailure());
        }

        var failures = new List<string>();
        foreach (var record in targets)
        {
            try
            {
                if (record.Kind == ChangeKind.Registry)
                {
                    if (machineError is not null && record.Registry.Any(i => i.Target.Root == RegistryRoot.LocalMachine)) throw new IOException(machineError);
                    foreach (var item in record.Registry.Where(i => i.Target.Root == RegistryRoot.CurrentUser))
                    {
                        Put(item.Target, item.Before);
                        if (!Matches(item.Target, item.Before)) throw new IOException(L.Tf($"« {item.Label} » n'a pas repris sa valeur initiale."));
                    }
                }
                else if (record.Task is { } task) RestoreTask(task.Path, finalTasks[task.Path], machineError);
                else if (record.Nvidia is { } profile) RestoreNvidia(profile);
                else RestorePower(record);
                record.Status = RecordStatus.Restored;
                record.RestoredAt = DateTimeOffset.Now;
                record.Note = null;
                log.Info($"Restauré : {record.Title}");
            }
            catch (Exception e)
            {
                record.Note = e.Message;
                failures.Add($"{record.Title} ({e.Message})");
                log.Error($"Restauration impossible : {record.Title}", e);
            }
        }
        journal.Update();
        ShellNotifier.SettingsChanged();
        return failures.Count == 0
            ? OperationResult.Ok(targets.Count == 1 ? L.Tf($"{targets[0].Title} : valeur initiale rétablie.") : L.Tf($"{targets.Count} modifications annulées."))
            : OperationResult.Fail(L.T("Non restauré : ") + string.Join(", ", failures), cause.Problem, cause.Code);
    }

    private void RestoreTask(string path, bool wasEnabled, string? error)
    {
        // Logiciel désinstallé depuis : il n'y a plus rien à remettre.
        if (tasks?.Read(path) is not { } now || now.Enabled == wasEnabled) return;
        throw new IOException(error ?? L.T("La tâche n'a pas repris son état initial."));
    }

    private void RestoreNvidia(NvidiaChangeItem item)
    {
        if (nvidia is not { IsAvailable: true }) throw new IOException(L.T("Le pilote NVIDIA n'est pas disponible."));
        if (nvidia.Find(item.Executable) is not { } now || now.PowerMode == item.Previous) return;
        nvidia.Write(item.Executable, item.Previous);
        if (nvidia.Find(item.Executable)?.PowerMode != item.Previous) throw new IOException(L.T("Le pilote n'a pas repris la valeur initiale."));
    }

    private void RestorePower(ChangeRecord record)
    {
        var power = record.Power ?? throw new IOException(L.T("Sauvegarde du profil absente."));
        var schemes = PowerSchemes.List();
        var isActive = schemes.Any(s => s.Id == power.SchemeId && s.IsActive);
        if (isActive)
        {
            // Si l'ancien profil a disparu, le profil équilibré de Windows sert de repli.
            var fallback = schemes.Any(s => s.Id == power.PreviousSchemeId) ? power.PreviousSchemeId : PowerPlanBlueprint.Balanced;
            PowerSchemes.SetActive(fallback);
        }
        if (record.Kind != ChangeKind.PowerSchemeCreation || schemes.All(s => s.Id != power.SchemeId)) return;
        // Seul le profil portant à la fois notre identifiant et notre nom peut être supprimé.
        if (settings.Current.OptiLorzSchemeId != power.SchemeId || PowerSchemes.ReadName(power.SchemeId) != PowerPlanBlueprint.Name)
            throw new IOException(L.T("Ce profil n'est plus reconnu comme celui d'OptiLorz, il est conservé."));
        PowerSchemes.Delete(power.SchemeId);
        settings.Current.OptiLorzSchemeId = null;
        settings.Save();
    }

    public string DescribeCurrent(RegistryChangeItem item)
    {
        try { return registry.Read(item.Target)?.ToString() ?? L.T("absente"); }
        catch (Exception) { return L.T("illisible"); }
    }

    private bool Matches(RegistryTarget target, RegistryValue? expected)
    {
        try { return registry.Read(target) == expected; }
        catch (Exception) { return false; }
    }

    private void Put(RegistryTarget target, RegistryValue? value)
    {
        if (value is null) registry.Delete(target);
        else registry.Write(target, value);
    }

    private void TryPut(RegistryTarget target, RegistryValue? value)
    {
        try { Put(target, value); }
        catch (Exception e) { log.Error($"Retour en arrière impossible pour {target.Display}", e); }
    }
}
