using System.Diagnostics;
using OptiLorz.Core;
using OptiLorz.Infrastructure;
using OptiLorz.Models;

namespace OptiLorz.Services;

public sealed record BoostedGame(int Id, long StartTime, string Path, string Name, ProcessPriorityClass? PreviousPriority);

/// <summary>État initial, enregistré avant toute action : il permet de tout remettre, même après un arrêt brutal.</summary>
public sealed class BoosterState
{
    public Guid? PreviousScheme { get; set; }
    public Guid? BoostScheme { get; set; }
    public List<BoostedGame> Games { get; set; } = [];
}

/// <summary>
/// Pendant un jeu : priorité Haute et profil OptiLorz. À sa fermeture : retour à l'état initial.
/// Une seule tentative par jeu : si un anti-triche refuse le changement de priorité, OptiLorz n'insiste pas.
/// </summary>
public sealed class GameBoosterService(string stateFile, Func<AppSettings> settings, IProcessControl processes, IPowerSwitch power, IAppLog log) : IAsyncDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly CancellationTokenSource _stop = new();
    private readonly List<Task> _waits = [];
    private BoosterState _state = new();

    public IReadOnlyList<BoostedGame> Games => [.. _state.Games];

    /// <summary>Reprend un état laissé par un arrêt brutal : jeu encore ouvert, suivi repris ; sinon, tout est remis.</summary>
    public async Task RecoverAsync()
    {
        await _gate.WaitAsync();
        try
        {
            if (JsonStore.Load<BoosterState>(stateFile, out _) is not { } saved) return;
            _state = saved;
            var closed = saved.Games.Where(g => processes.Describe(g.Id)?.StartTime != g.StartTime).ToList();
            saved.Games.RemoveAll(closed.Contains);
            foreach (var game in saved.Games) Watch(game);
            if (saved.Games.Count == 0) RestorePower();
            Save();
            log.Info($"Game Booster : état précédent repris, {saved.Games.Count} jeu(x) encore ouvert(s).");
        }
        finally { _gate.Release(); }
    }

    public async Task OnForegroundAsync(int processId)
    {
        await _gate.WaitAsync();
        try
        {
            if (_stop.IsCancellationRequested || processes.Describe(processId) is not { } process) return;
            if (_state.Games.Any(g => g.Id == process.Id && g.StartTime == process.StartTime)) return;
            var options = settings();
            if (GameCatalog.Match(process.Path, options.BoosterGames, options.BoosterExcluded) is not { } name) return;

            // Seule une priorité ordinaire est relevée : un choix plus élevé fait ailleurs est respecté.
            var priority = options.BoosterRaisePriority ? processes.GetPriority(process) : null;
            var raise = priority is ProcessPriorityClass.Normal or ProcessPriorityClass.AboveNormal or ProcessPriorityClass.BelowNormal;
            var game = new BoostedGame(process.Id, process.StartTime, process.Path, name, raise ? priority : null);
            var target = options.BoosterSwitchPower && _state.BoostScheme is null ? FindProfile(options) : null;
            _state.Games.Add(game);
            if (target is { } scheme) (_state.PreviousScheme, _state.BoostScheme) = (power.GetActive(), scheme);
            try { Save(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Sans sauvegarde, le retour en arrière n'est pas garanti : rien n'est modifié.
                _state.Games.Remove(game);
                if (target is not null) (_state.PreviousScheme, _state.BoostScheme) = (null, null);
                log.Error($"Game Booster : {name} ignoré, l'état initial n'a pas pu être enregistré", e);
                return;
            }

            if (target is { } wanted) TrySetScheme(wanted);
            var raised = raise && processes.SetPriority(process, ProcessPriorityClass.High);
            if (raise && !raised) Replace(game, game = game with { PreviousPriority = null });
            log.Info($"Game Booster : {name} détecté, priorité {(raised ? "Haute" : "inchangée")}{(target is null ? "" : ", profil de performance activé")}.");
            Watch(game);
        }
        finally { _gate.Release(); }
    }

    /// <summary>Profil OptiLorz, s'il existe et n'est pas déjà actif. Le Game Booster n'en crée jamais.</summary>
    private Guid? FindProfile(AppSettings options)
    {
        try { return power.List().FirstOrDefault(s => s.Id == options.OptiLorzSchemeId && s.Name == PowerPlanBlueprint.Name && !s.IsActive)?.Id; }
        catch (System.ComponentModel.Win32Exception e) { log.Error("Game Booster : profils illisibles", e); return null; }
    }

    private void Replace(BoostedGame before, BoostedGame after)
    {
        _state.Games[_state.Games.IndexOf(before)] = after;
        Save();
    }

    private void Watch(BoostedGame game) => _waits.Add(Task.Run(async () =>
    {
        try { await processes.WaitForExitAsync(new(game.Id, game.StartTime, game.Path), _stop.Token); }
        catch (OperationCanceledException) { return; }
        await _gate.WaitAsync();
        try
        {
            if (!_state.Games.Remove(game)) return;
            log.Info($"Game Booster : {game.Name} fermé.");
            if (_state.Games.Count == 0) RestorePower();
            Save();
        }
        catch (Exception e) { log.Error("Game Booster : fin de jeu mal enregistrée", e); }
        finally { _gate.Release(); }
    }));

    /// <summary>Si le profil a été changé à la main pendant le jeu, ce choix est conservé.</summary>
    private void RestorePower()
    {
        try
        {
            if (_state.BoostScheme is { } boost && _state.PreviousScheme is { } previous && power.GetActive() == boost && power.List().Any(s => s.Id == previous))
            {
                TrySetScheme(previous);
                log.Info("Game Booster : profil d'alimentation précédent rétabli.");
            }
        }
        catch (System.ComponentModel.Win32Exception e) { log.Error("Game Booster : profil précédent non rétabli", e); }
        (_state.PreviousScheme, _state.BoostScheme) = (null, null);
    }

    private void TrySetScheme(Guid scheme)
    {
        try { power.SetActive(scheme); }
        catch (System.ComponentModel.Win32Exception e) { log.Error("Game Booster : changement de profil refusé", e); }
    }

    private void Save() => JsonStore.Save(stateFile, _state);

    /// <summary>Arrêt demandé : les jeux encore ouverts retrouvent aussitôt leur priorité, et le PC son profil.</summary>
    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        // Un passage par le verrou garantit qu'aucune détection en cours n'ajoute encore une attente.
        await _gate.WaitAsync();
        Task[] waits = [.. _waits];
        _gate.Release();
        await Task.WhenAll(waits);
        await _gate.WaitAsync();
        try
        {
            foreach (var game in _state.Games)
            {
                var process = new RunningProcess(game.Id, game.StartTime, game.Path);
                if (game.PreviousPriority is { } priority && processes.GetPriority(process) == ProcessPriorityClass.High) processes.SetPriority(process, priority);
            }
            _state.Games.Clear();
            RestorePower();
            Save();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { log.Error("Game Booster : arrêt mal enregistré", e); }
        finally { _gate.Release(); }
    }
}

/// <summary>Processus discret du Game Booster : lancement, arrêt et inscription au démarrage de Windows.</summary>
public sealed class GameBoosterHost(LogonEntry entry, IAppLog log)
{
    public const string Argument = "--game-booster";
    public const string SourceId = "game-booster";
    private const string InstanceName = @"Local\OptiLorz.GameBooster", StopName = @"Local\OptiLorz.GameBooster.Stop";

    public static LogonEntry CreateEntry(IRegistryStore registry, JournalService journal, ChangeCoordinator coordinator, IAppLog log) =>
        new(registry, journal, coordinator, log, "OptiLorz Game Booster", Argument, SourceId, "Game Booster", "Gaming");

    public bool IsEnabled => entry.IsEnabled;
    public void RepairPath(string exe) => entry.RepairPath(exe);

    public static bool IsRunning
    {
        get
        {
            if (!Mutex.TryOpenExisting(InstanceName, out var open)) return false;
            open.Dispose();
            return true;
        }
    }

    /// <summary>Autres gestionnaires de priorité en cours d'exécution, à signaler avant l'activation.</summary>
    public static IReadOnlyList<string> Conflicts()
    {
        var running = Process.GetProcesses();
        try { return BoosterConflicts.Find(running.Select(p => p.ProcessName)); }
        finally { foreach (var p in running) p.Dispose(); }
    }

    public async Task<OperationResult> EnableAsync(string exe)
    {
        var result = await entry.EnableAsync(exe);
        return result.Success ? Start(exe) : result;
    }

    public async Task<OperationResult> DisableAsync()
    {
        var stopped = await StopAsync();
        var result = await entry.DisableAsync();
        return result.Success && !stopped ? OperationResult.Fail("Le Game Booster ne se lancera plus, mais il n'a pas encore fini de s'arrêter.") : result;
    }

    public OperationResult Start(string exe)
    {
        if (IsRunning) return OperationResult.Ok("Le Game Booster est actif.");
        try
        {
            Process.Start(new ProcessStartInfo(exe, Argument) { UseShellExecute = false, CreateNoWindow = true })?.Dispose();
            return OperationResult.Ok("Le Game Booster est actif.");
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            log.Error("Lancement du Game Booster impossible", e);
            return OperationResult.Fail("Le Game Booster n'a pas pu démarrer : " + e.Message);
        }
    }

    /// <returns>Vrai si le Game Booster est bien arrêté, après avoir tout remis.</returns>
    public static async Task<bool> StopAsync()
    {
        if (EventWaitHandle.TryOpenExisting(StopName, out var stop))
            using (stop) stop.Set();
        for (var i = 0; i < 50 && IsRunning; i++) await Task.Delay(100);
        return !IsRunning;
    }

    /// <summary>Boucle du processus discret. Se termine sur demande de l'application.</summary>
    public static int Run(AppPaths paths, IAppLog log)
    {
        using var instance = new Mutex(true, InstanceName, out var isFirst);
        if (!isFirst) return 0;
        using var stop = new EventWaitHandle(false, EventResetMode.ManualReset, StopName);
        RunAsync(paths, log, stop).GetAwaiter().GetResult();
        return 0;
    }

    private static async Task RunAsync(AppPaths paths, IAppLog log, EventWaitHandle stop)
    {
        // Les réglages sont relus à chaque détection : un jeu ajouté dans l'application est pris en compte aussitôt.
        AppSettings Settings() => JsonStore.Load<AppSettings>(paths.SettingsFile, out _) ?? new();
        await using var booster = new GameBoosterService(paths.BoosterStateFile, Settings, new ProcessControl(), new PowerSwitch(), log);
        await booster.RecoverAsync();
        using var watcher = new ForegroundWatcher(id => _ = Task.Run(async () =>
        {
            try { await booster.OnForegroundAsync(id); }
            catch (Exception e) { log.Error("Game Booster : détection interrompue", e); }
        }));
        log.Info("Game Booster : surveillance démarrée.");
        await Task.Run(stop.WaitOne);
        log.Info("Game Booster : arrêt demandé.");
    }
}
