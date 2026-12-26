using OptiLorz.Core;
using OptiLorz.Models;

namespace OptiLorz.Services;

/// <summary>
/// Inscription d'OptiLorz à l'ouverture de session, pour le seul compte de l'utilisateur. Elle passe par le journal :
/// elle est donc visible et annulable dans la page Restauration.
/// </summary>
public sealed class LogonEntry(IRegistryStore registry, JournalService journal, ChangeCoordinator coordinator, IAppLog log, string entryName, string argument, string sourceId, string title, string group)
{
    private readonly RegistryTarget _run = RunTarget(entryName), _approval = ApprovalTarget(entryName);

    private static RegistryTarget RunTarget(string name) => new(RegistryRoot.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Run", name);
    private static RegistryTarget ApprovalTarget(string name) => new(RegistryRoot.CurrentUser, StartupApproval.Run, name);

    internal static bool IsRegistered(IRegistryStore registry, string name) => registry.Read(RunTarget(name)) is not null && StartupApproval.IsEnabled(registry.Read(ApprovalTarget(name)));

    private RegistryValue CommandFor(string exe) => RegistryValue.Text($"\"{exe}\" {argument}");

    /// <summary>Tient compte d'une désactivation faite depuis le Gestionnaire des tâches.</summary>
    public bool IsEnabled => IsRegistered(registry, entryName);

    /// <summary>Faux si l'inscription lance un autre exemplaire d'OptiLorz, par exemple une version précédente restée sur le PC.</summary>
    public bool IsFor(string exe) => registry.Read(_run) == CommandFor(exe);

    public Task<OperationResult> EnableAsync(string exe)
    {
        var writes = new List<PlannedRegistryWrite>();
        var command = CommandFor(exe);
        var current = registry.Read(_run);
        var approval = registry.Read(_approval);
        if (current != command) writes.Add(new(_run, L.T("Lancement à l'ouverture de session"), current, command, current is null ? L.T("Désactivé") : L.T("Activé"), L.T("Activé")));
        if (!StartupApproval.IsEnabled(approval)) writes.Add(new(_approval, L.T("Autorisation au démarrage"), approval, StartupApproval.Build(true, DateTime.UtcNow), L.T("Désactivée"), L.T("Activée")));
        return writes.Count == 0
            ? Task.FromResult(OperationResult.Ok(L.Tf($"{title} : déjà activé.")))
            : coordinator.ApplyAsync([new(sourceId, title, group, RiskLevel.Safe, writes)], createRestorePoint: false);
    }

    public async Task<OperationResult> DisableAsync()
    {
        var result = await coordinator.RestoreAsync(journal.Active.Where(r => r.SourceId == sourceId).ToList());
        if (!result.Success) return result;
        try
        {
            // Inscription sans sauvegarde correspondante, par exemple si le journal a été supprimé.
            if (IsEnabled) registry.Delete(_run);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            log.Error("Désactivation au démarrage impossible", e);
            return ProblemGuide.Fail(L.T("Windows a refusé ce réglage"), e);
        }
        return OperationResult.Ok(L.Tf($"{title} : désactivé."));
    }

    /// <summary>Si OptiLorz.exe a été déplacé, l'inscription suit son nouvel emplacement.</summary>
    public void RepairPath(string exe) => Repair(registry, _run, CommandFor(exe), log);

    internal static void Repair(IRegistryStore registry, RegistryTarget run, RegistryValue command, IAppLog log)
    {
        try
        {
            if (registry.Read(run) is not { } value || value == command) return;
            if (AppPolicy.ParseUninstallCommand(value.Data) is { } old && File.Exists(old.File)) return;
            registry.Write(run, command);
            log.Info($"OptiLorz a été déplacé : l'entrée de démarrage « {run.Name} » a été mise à jour.");
        }
        catch (Exception e) { log.Error("Mise à jour du lancement au démarrage impossible", e); }
    }
}
