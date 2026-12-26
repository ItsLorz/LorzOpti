using OptiLorz.Core;
using OptiLorz.Models;

namespace OptiLorz.Services;

/// <summary>Le profil d'alimentation, vu par le Mode Jeu.</summary>
public interface IGameModePower
{
    Task<bool> ExistsAsync();
    Task<OperationResult> CreateAsync(string group);
}

/// <summary>Le processus discret qui suit les parties.</summary>
public interface IGameBooster
{
    bool IsEnabled { get; }
    Task<OperationResult> EnableAsync(string exe);
    Task<OperationResult> DisableAsync();
}

/// <summary>
/// Interrupteur « Booster automatiquement mes jeux ». À l'activation : réglages Windows utiles au jeu, profil de performance et suivi des parties.
/// À la désactivation : seuls les réglages que cet interrupteur a changés sont remis, jamais ceux appliqués depuis une autre page.
/// </summary>
public sealed class GameModeService(Func<Task<IReadOnlyList<OptimizationStatus>>> evaluate, OptimizationService optimizations, ChangeCoordinator coordinator,
    JournalService journal, IGameModePower power, IGameBooster booster, IAppLog log)
{
    public const string Group = "Mode Jeu";

    public bool IsEnabled => booster.IsEnabled;

    /// <summary>Réglages de jeu sûrs, conseillés pour ce PC et pas encore en place.</summary>
    public async Task<IReadOnlyList<PlannedChange>> PrepareAsync() =>
        (await evaluate()).Where(o => o.IsRecommended && o.Definition is { IsGaming: true, Risk: RiskLevel.Safe })
            .Select(o => optimizations.Plan(o.Definition, Group)).OfType<PlannedChange>().ToList();

    /// <summary>Faux si le Mode Jeu a été activé par une version plus ancienne, qui ne réglait pas Windows.</summary>
    public async Task<bool> IsCompleteAsync(bool usesPower) => (!usesPower || await power.ExistsAsync()) && (await PrepareAsync()).Count == 0;

    public async Task<OperationResult> EnableAsync(IReadOnlyList<PlannedChange> settings, bool usesPower, string exe)
    {
        var warnings = new List<OperationResult>();
        if (settings.Count > 0 && await coordinator.ApplyAsync(settings, createRestorePoint: false) is { Success: false } refused) warnings.Add(refused);
        if (usesPower && await power.CreateAsync(Group) is { Success: false } noProfile) warnings.Add(noProfile);
        var started = await booster.EnableAsync(exe);
        if (!started.Success)
        {
            // Sans suivi des parties, l'interrupteur reste sur « désactivé » : ses réglages ne doivent pas rester seuls.
            if (!booster.IsEnabled) await UndoAsync();
            return started;
        }
        foreach (var w in warnings) log.Warn("Mode Jeu : " + w.Message);
        return warnings.Count == 0 ? OperationResult.Ok(L.T("Vos jeux seront boostés automatiquement.")) 
            : OperationResult.Fail(L.T("Mode Jeu actif, mais incomplet. ") + string.Join(" ", warnings.Select(w => w.Message)), warnings[0].Problem, warnings[0].Code);
    }

    public async Task<OperationResult> DisableAsync()
    {
        var stopped = await booster.DisableAsync();
        if (booster.IsEnabled) return stopped;
        var undone = await UndoAsync();
        return !stopped.Success ? stopped : undone.Success ? OperationResult.Ok(L.T("Vos jeux ne sont plus boostés. Vos réglages d'avant sont revenus.")) : undone;
    }

    private Task<OperationResult> UndoAsync()
    {
        var active = journal.Active;
        // Le profil reste s'il sert encore ailleurs : actif depuis l'Accueil ou lancé à l'ouverture de session.
        var profileInUse = active.Any(r => r.Kind == ChangeKind.PowerActivation || r.SourceId == PowerStartupService.SourceId);
        return coordinator.RestoreAsync(active.Where(r => r.Group == Group && (r.Kind != ChangeKind.PowerSchemeCreation || !profileInUse)).ToList());
    }
}
