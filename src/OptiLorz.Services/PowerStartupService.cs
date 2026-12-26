using OptiLorz.Core;
using OptiLorz.Infrastructure;
using OptiLorz.Models;

namespace OptiLorz.Services;

/// <summary>Active le profil OptiLorz à chaque ouverture de session, sans fenêtre.</summary>
public sealed class PowerStartupService(IRegistryStore registry, JournalService journal, ChangeCoordinator coordinator, IAppLog log)
{
    public const string Argument = "--mode-performance";
    public const string SourceId = "power-startup";

    private readonly LogonEntry _entry = new(registry, journal, coordinator, log, "OptiLorz Performance", Argument, SourceId, L.T("Mode performance au démarrage"), L.T("Alimentation"));

    public bool IsEnabled => _entry.IsEnabled;
    public Task<OperationResult> EnableAsync(string exe) => _entry.EnableAsync(exe);
    public Task<OperationResult> DisableAsync() => _entry.DisableAsync();
    public void RepairPath(string exe) => _entry.RepairPath(exe);

    /// <summary>
    /// Exécuté à l'ouverture de session, puis terminé. D'autres logiciels imposent parfois leur profil en se lançant :
    /// le profil est donc revérifié deux fois. Il n'est jamais recréé ici.
    /// </summary>
    public static async Task<int> RunAtLogonAsync(Guid? profile, IAppLog log, IReadOnlyList<TimeSpan> checks, Func<bool> shouldStop)
    {
        foreach (var delay in checks)
        {
            await Task.Delay(delay);
            if (shouldStop()) return 0;
            try
            {
                var own = PowerSchemes.List().FirstOrDefault(s => s.Id == profile && s.Name == PowerPlanBlueprint.Name);
                if (own is null)
                {
                    log.Warn("Démarrage : le profil OptiLorz n'existe plus, rien n'a été activé.");
                    return 1;
                }
                if (own.IsActive) continue;
                PowerSchemes.SetActive(own.Id);
                log.Info("Démarrage : OPTILORZ ULTRA PERFORMANCE activé.");
            }
            catch (System.ComponentModel.Win32Exception e)
            {
                log.Error("Démarrage : activation du profil impossible", e);
                return 1;
            }
        }
        return 0;
    }
}
