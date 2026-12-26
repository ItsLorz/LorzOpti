using System.Diagnostics;
using OptiLorz.Core;
using OptiLorz.Infrastructure;
using OptiLorz.Models;

namespace OptiLorz.Services;

public sealed record BoostedGame(int Id, long StartTime, string Path, string Name, ProcessPriorityClass? PreviousPriority);

/// <summary>Programme ralenti le temps de la partie. Sa priorité était toujours Normale : c'est celle qu'il retrouve.</summary>
public sealed record CalmedProcess(int Id, long StartTime, string Path);

/// <summary>État initial, enregistré avant toute action : il permet de tout remettre, même après un arrêt brutal.</summary>
public sealed class BoosterState
{
    public Guid? PreviousScheme { get; set; }
    public Guid? BoostScheme { get; set; }
    public List<BoostedGame> Games { get; set; } = [];
    public List<CalmedProcess> Calmed { get; set; } = [];
    /// <summary>Applications fermées à la demande de l'utilisateur, à rouvrir après la partie.</summary>
    public List<string> ClosedApps { get; set; } = [];
}

/// <summary>
/// Pendant un jeu : priorité Haute, profil OptiLorz, programmes gourmands freinés et applications choisies fermées.
/// À sa fermeture : retour à l'état initial.
/// Une seule tentative par jeu : si un anti-triche refuse le changement de priorité, OptiLorz n'insiste pas.
/// </summary>
public sealed class GameBoosterService(string stateFile, Func<AppSettings> settings, IProcessControl processes, IPowerSwitch power, IAppLog log,
    IProcessTable? table = null, IAppWindows? windows = null, TimeSpan? interval = null, GameHeatRecorder? heat = null, Action? changed = null) : IAsyncDisposable
{
    /// <summary>Part du processeur entier à partir de laquelle un programme est jugé gourmand, deux mesures de suite.</summary>
    private const double GreedyShare = 0.05;
    private readonly TimeSpan _interval = interval ?? TimeSpan.FromSeconds(5);
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly CancellationTokenSource _stop = new();
    private readonly List<Task> _waits = [];
    private BoosterState _state = new();
    private Task _calming = Task.CompletedTask, _recording = Task.CompletedTask;
    private volatile int _foreground;

    public IReadOnlyList<BoostedGame> Games => [.. _state.Games];
    public IReadOnlyList<CalmedProcess> Calmed => [.. _state.Calmed];
    public IReadOnlyList<string> ClosedApps => [.. _state.ClosedApps];
    /// <summary>Nom du jeu en cours, pour l'icône près de l'horloge. Lu sans attendre le verrou.</summary>
    public string? CurrentGame { get; private set; }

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
            ReleaseCalmed();
            // Rouvrir des applications longtemps après la partie surprendrait : elles ne le sont qu'à la fermeture normale d'un jeu.
            if (saved.Games.Count == 0) { RestorePower(); saved.ClosedApps.Clear(); }
            else { StartCalming(); StartRecording(); }
            Save();
            log.Info($"Game Booster : état précédent repris, {saved.Games.Count} jeu(x) encore ouvert(s).");
            Announce();
        }
        finally { _gate.Release(); }
    }

    public async Task OnForegroundAsync(int processId)
    {
        await _gate.WaitAsync();
        try
        {
            if (_stop.IsCancellationRequested || processes.Describe(processId) is not { } process) return;
            _foreground = processId;
            // L'utilisateur se sert de ce programme : il retrouve aussitôt sa vitesse.
            if (_state.Calmed.Any(c => BackgroundPolicy.SameProgram(c.Path, process.Path))) { ReleaseCalmed(process.Path); Save(); }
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
            Announce();
            StartCalming();
            StartRecording();
            if (windows is not null && options.BoosterCloseApps.Count > 0 && _state.Games.Count == 1) _waits.Add(CloseAppsAsync(windows, options.BoosterCloseApps, game));
        }
        finally { _gate.Release(); }
    }

    // --- Températures de la partie

    private void StartRecording()
    {
        if (heat is null) return;
        if (_state.Games.Count == 1) heat.Begin(_state.Games[0].Name);
        if (_recording.IsCompleted) _recording = Task.Run(() => RecordAsync(heat));
    }

    private async Task RecordAsync(GameHeatRecorder recorder)
    {
        try
        {
            while (true)
            {
                await _gate.WaitAsync();
                try
                {
                    if (_state.Games.Count == 0) return;
                    // Le jeu en arrière-plan ne chauffe pas la carte : ces moments fausseraient la moyenne.
                    if (_state.Games.Any(g => g.Id == _foreground)) recorder.Sample();
                }
                finally { _gate.Release(); }
                await Task.Delay(_interval, _stop.Token);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { log.Error("Game Booster : relevé des températures arrêté", e); }
    }

    // --- Programmes gourmands

    private void StartCalming()
    {
        if (table is null || !_calming.IsCompleted || !settings().BoosterCalmBackground) return;
        _calming = Task.Run(() => CalmAsync(table));
    }

    /// <summary>
    /// Mesure régulière, uniquement pendant une partie. La priorité « inférieure à la normale » ne bloque rien :
    /// le programme continue, mais laisse passer le jeu lorsque les deux demandent le processeur.
    /// </summary>
    private async Task CalmAsync(IProcessTable source)
    {
        try
        {
            var before = new Dictionary<(int, long), long>();
            var greedy = new HashSet<(int, long)>();
            var refused = new HashSet<(int, long)>();
            var clock = Stopwatch.GetTimestamp();
            while (true)
            {
                var rows = source.Read();
                var elapsed = Stopwatch.GetElapsedTime(clock);
                clock = Stopwatch.GetTimestamp();
                var limit = elapsed.Ticks * Environment.ProcessorCount * GreedyShare;
                var now = rows.Where(r => before.TryGetValue((r.Id, r.StartTime), out var ticks) && r.CpuTicks - ticks >= limit).ToList();

                await _gate.WaitAsync();
                try
                {
                    if (_stop.IsCancellationRequested || _state.Games.Count == 0) return;
                    // Un autre gestionnaire de priorités est ouvert : deux outils se corrigeraient l'un l'autre.
                    var other = BoosterConflicts.ManagesPriorities(rows.Select(r => Path.GetFileNameWithoutExtension(r.Name)));
                    if (other && _state.Calmed.Count > 0) { ReleaseCalmed(); Save(); }
                    if (!other && _state.Games.Any(g => g.Id == _foreground)) Calm(rows, now.Where(r => greedy.Contains((r.Id, r.StartTime)) && !refused.Contains((r.Id, r.StartTime))), refused);
                }
                finally { _gate.Release(); }

                greedy = now.Select(r => (r.Id, r.StartTime)).ToHashSet();
                before = rows.ToDictionary(r => (r.Id, r.StartTime), r => r.CpuTicks);
                await Task.Delay(_interval, _stop.Token);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { log.Error("Game Booster : surveillance des programmes gourmands arrêtée", e); }
    }

    private void Calm(IReadOnlyList<ProcessRow> rows, IEnumerable<ProcessRow> candidates, HashSet<(int, long)> refused)
    {
        var games = _state.Games.Select(g => g.Id).ToHashSet();
        var session = rows.FirstOrDefault(r => games.Contains(r.Id)).Session;
        foreach (var row in candidates.Where(r => r.Session == session && r.Id != _foreground && _state.Calmed.All(c => c.Id != r.Id || c.StartTime != r.StartTime) && !games.Contains(r.Id) && !games.Contains(r.Parent)).ToList())
        {
            if (processes.Describe(row.Id) is not { } process || process.StartTime != row.StartTime || !BackgroundPolicy.CanCalm(process.Path, _state.Games.Select(g => g.Path))
                || processes.GetPriority(process) != ProcessPriorityClass.Normal)
            {
                refused.Add((row.Id, row.StartTime));
                continue;
            }
            var calmed = new CalmedProcess(process.Id, process.StartTime, process.Path);
            _state.Calmed.Add(calmed);
            // Sans sauvegarde, le retour à la normale n'est pas garanti : le programme n'est pas touché.
            try { Save(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _state.Calmed.Remove(calmed); return; }
            if (processes.SetPriority(process, ProcessPriorityClass.BelowNormal)) log.Info($"Game Booster : {row.Name} freiné pendant la partie.");
            else { _state.Calmed.Remove(calmed); refused.Add((row.Id, row.StartTime)); }
        }
    }

    /// <param name="path">null : tous les programmes freinés.</param>
    private void ReleaseCalmed(string? path = null)
    {
        foreach (var c in _state.Calmed.Where(c => path is null || BackgroundPolicy.SameProgram(c.Path, path)).ToList())
        {
            var process = new RunningProcess(c.Id, c.StartTime, c.Path);
            if (processes.GetPriority(process) == ProcessPriorityClass.BelowNormal) processes.SetPriority(process, ProcessPriorityClass.Normal);
            _state.Calmed.Remove(c);
        }
    }

    // --- Applications à fermer

    /// <summary>Seules les applications choisies par l'utilisateur. Celle qui demande une confirmation reste ouverte.</summary>
    private async Task CloseAppsAsync(IAppWindows source, IReadOnlyList<string> chosen, BoostedGame game)
    {
        try
        {
            bool IsChosen(string path) => BackgroundPolicy.RefuseCloseReason(path) is null && !path.Equals(game.Path, StringComparison.OrdinalIgnoreCase) && chosen.Any(c => BackgroundPolicy.SameProgram(c, path));
            var open = source.List().Where(IsChosen).ToList();
            if (open.Count == 0) return;
            foreach (var path in open) source.RequestClose(path);
            var left = open;
            for (var i = 0; i < 10 && left.Count > 0; i++)
            {
                await Task.WhenAny(Task.Delay(_interval / 5, _stop.Token));
                left = source.List().Where(IsChosen).ToList();
                if (_stop.IsCancellationRequested) break;
            }
            var closed = open.Except(left, StringComparer.OrdinalIgnoreCase).ToList();
            log.Info($"Game Booster : {closed.Count} application(s) fermée(s) pour la partie{(left.Count > 0 ? $", {left.Count} restée(s) ouverte(s)" : "")}.");
            await _gate.WaitAsync();
            try
            {
                _state.ClosedApps.AddRange(closed);
                // La partie s'est terminée entre-temps.
                if (_state.Games.Count == 0) ReopenApps();
                Save();
            }
            finally { _gate.Release(); }
        }
        catch (Exception e) { log.Error("Game Booster : fermeture des applications interrompue", e); }
    }

    private void ReopenApps()
    {
        if (windows is null || _state.ClosedApps.Count == 0) return;
        var open = windows.List();
        foreach (var path in _state.ClosedApps.Where(p => !open.Contains(p, StringComparer.OrdinalIgnoreCase)))
            if (!windows.Reopen(path)) log.Warn($"Game Booster : {Path.GetFileName(path)} n'a pas pu être rouvert.");
        _state.ClosedApps.Clear();
    }

    /// <summary>Plus aucun jeu ouvert : tout ce qui a été changé pour la partie est remis.</summary>
    private void EndSession()
    {
        heat?.Finish();
        RestorePower();
        ReleaseCalmed();
        ReopenApps();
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
            if (_state.Games.Count == 0) EndSession();
            Save();
            Announce();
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

    private void Announce()
    {
        CurrentGame = _state.Games.Count > 0 ? _state.Games[^1].Name : null;
        changed?.Invoke();
    }

    /// <summary>Arrêt demandé : les jeux encore ouverts retrouvent aussitôt leur priorité, et le PC son profil.</summary>
    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        // Un passage par le verrou garantit qu'aucune détection en cours n'ajoute encore une attente.
        await _gate.WaitAsync();
        Task[] waits = [.. _waits];
        _gate.Release();
        await Task.WhenAll([.. waits, _calming, _recording]);
        await _gate.WaitAsync();
        try
        {
            foreach (var game in _state.Games)
            {
                var process = new RunningProcess(game.Id, game.StartTime, game.Path);
                if (game.PreviousPriority is { } priority && processes.GetPriority(process) == ProcessPriorityClass.High) processes.SetPriority(process, priority);
            }
            _state.Games.Clear();
            EndSession();
            Save();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { log.Error("Game Booster : arrêt mal enregistré", e); }
        finally { _gate.Release(); }
    }
}

/// <summary>Processus discret du Game Booster : lancement, arrêt et inscription au démarrage de Windows.</summary>
public sealed class GameBoosterHost(LogonEntry entry, IAppLog log) : IGameBooster
{
    public const string Argument = "--game-booster";
    public const string SourceId = "game-booster";
    private const string InstanceName = @"Local\OptiLorz.GameBooster", StopName = @"Local\OptiLorz.GameBooster.Stop";

    public static LogonEntry CreateEntry(IRegistryStore registry, JournalService journal, ChangeCoordinator coordinator, IAppLog log) =>
        new(registry, journal, coordinator, log, "OptiLorz Game Booster", Argument, SourceId, "Game Booster", L.T("Gaming"));

    public bool IsEnabled => entry.IsEnabled;
    public bool IsFor(string exe) => entry.IsFor(exe);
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
        if (!result.Success) return result;
        // Une version précédente encore en mémoire garderait la place : elle remet tout en ordre, puis laisse la main.
        if (IsRunning && !await StopAsync()) return OperationResult.Fail(L.T("L'ancien Mode Jeu n'a pas fini de s'arrêter. Réessayez dans un instant."));
        return Start(exe);
    }

    public async Task<OperationResult> DisableAsync()
    {
        var stopped = await StopAsync();
        var result = await entry.DisableAsync();
        return result.Success && !stopped ? OperationResult.Fail(L.T("Le Game Booster ne se lancera plus, mais il n'a pas encore fini de s'arrêter.")) : result;
    }

    public OperationResult Start(string exe)
    {
        if (IsRunning) return OperationResult.Ok(L.T("Le Game Booster est actif."));
        try
        {
            Process.Start(new ProcessStartInfo(exe, Argument) { UseShellExecute = false, CreateNoWindow = true })?.Dispose();
            return OperationResult.Ok(L.T("Le Game Booster est actif."));
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            log.Error("Lancement du Game Booster impossible", e);
            return ProblemGuide.Fail(L.T("Le Game Booster n'a pas pu démarrer"), e);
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
        BackgroundMode.Enter();
        // Les réglages sont relus à chaque détection : un jeu ajouté dans l'application est pris en compte aussitôt.
        AppSettings Settings()
        {
            var current = JsonStore.Load<AppSettings>(paths.SettingsFile, out _) ?? new();
            // La langue peut changer pendant que le Mode Jeu attend une partie.
            if (current.Language is { } language && language != L.Language) L.Start(language);
            return current;
        }
        var control = new ProcessControl();
        TrayIcon? tray = null;
        GameBoosterService? booster = null;
        // Au repos, la mémoire du démarrage ou de la partie terminée ne sert plus à rien.
        void Changed()
        {
            tray?.Refresh();
            if (booster?.CurrentGame is null) _ = Task.Delay(TimeSpan.FromSeconds(4)).ContinueWith(_ => { if (booster?.CurrentGame is null) BackgroundMode.Rest(); }, TaskScheduler.Default);
        }
        booster = new GameBoosterService(paths.BoosterStateFile, Settings, control, new PowerSwitch(), log, new ProcessTable(), new AppWindows(control),
            heat: new(paths.LastGameFile, () => (HeatSensors.SharedCpu()?.Celsius, GpuSensors.Read(null)?.Temperature), log), changed: Changed);
        try
        {
            using var icon = tray = new TrayIcon(() => TrayText.Tip(booster.CurrentGame), () => TrayText.Menu(booster.CurrentGame, () => OpenWindow(log), () => stop.Set()), () => OpenWindow(log));
            // Hors de ce fil : lui seul répond à l'icône.
            Task.Run(booster.RecoverAsync).GetAwaiter().GetResult();
            using var watcher = new ForegroundWatcher(id => _ = Task.Run(async () =>
            {
                try { await booster.OnForegroundAsync(id); }
                catch (Exception e) { log.Error("Game Booster : détection interrompue", e); }
            }));
            log.Info($"Game Booster : surveillance démarrée{(icon.IsShown ? "" : ", sans icône près de l'horloge")}.");
            Changed();
            icon.WaitFor(stop);
            log.Info("Game Booster : arrêt demandé.");
        }
        finally
        {
            tray = null;
            Task.Run(async () => await booster.DisposeAsync()).GetAwaiter().GetResult();
        }
        return 0;
    }

    /// <summary>Ouvre la fenêtre d'OptiLorz, ou ramène celle qui est déjà ouverte.</summary>
    private static void OpenWindow(IAppLog log)
    {
        try { Process.Start(new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false })?.Dispose(); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { log.Error("Ouverture d'OptiLorz depuis son icône impossible", e); }
    }
}

/// <summary>Textes de l'icône près de l'horloge.</summary>
public static class TrayText
{
    public static string Tip(string? game) => game is null ? L.T("OptiLorz : en attente d'un jeu") : L.Tf($"OptiLorz : {game} est boosté");

    public static IReadOnlyList<TrayItem> Menu(string? game, Action open, Action quit) =>
    [
        new(game is null ? L.T("Mode Jeu actif, en attente d'un jeu") : L.Tf($"{game} est boosté")),
        new(""),
        new(L.T("Ouvrir OptiLorz"), open, IsDefault: true),
        new(L.T("Arrêter le Mode Jeu jusqu'au prochain démarrage"), quit)
    ];
}
