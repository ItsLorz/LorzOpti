using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using OptiLorz.App.Ui;
using OptiLorz.Core;
using OptiLorz.Infrastructure;
using OptiLorz.Models;
using OptiLorz.Services;

namespace OptiLorz.App.ViewModels;

/// <summary>Jeu de la liste intégrée : décoché, le Game Booster l'ignore.</summary>
public sealed partial class KnownGameItem(string name, IReadOnlyList<string> executables, bool isOn, Action<KnownGameItem> changed) : ObservableObject
{
    public string Name { get; } = name;
    public IReadOnlyList<string> Executables { get; } = executables;
    [ObservableProperty] public partial bool IsOn { get; set; } = isOn;
    partial void OnIsOnChanged(bool value) => changed(this);
}

public sealed record AddedGame(string Entry)
{
    public string Name => Path.GetFileNameWithoutExtension(Entry);
}

/// <summary>Application ouverte ou déjà choisie, que le Mode Jeu peut fermer pendant une partie.</summary>
public sealed partial class ClosableApp(string path, bool isOn, Action<ClosableApp> changed) : ObservableObject
{
    public string Path { get; } = path;
    public string Name { get; } = NameOf(path);
    [ObservableProperty] public partial bool IsOn { get; set; } = isOn;
    partial void OnIsOnChanged(bool value) => changed(this);

    private static string NameOf(string path)
    {
        var file = System.IO.Path.GetFileNameWithoutExtension(path);
        try { return System.Diagnostics.FileVersionInfo.GetVersionInfo(path).FileDescription?.Trim() is { Length: > 0 and < 32 } name ? name : file; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return file; }
    }
}

/// <summary>Game Booster et alimentation NVIDIA par jeu. Une seule instance sert le Mode Jeu et le mode avancé.</summary>
public sealed partial class BoosterViewModel : ObservableObject
{
    private readonly AppServices _app;
    private readonly bool _ready;

    public BoosterViewModel(AppServices app)
    {
        _app = app;
        var s = Settings;
        RaisePriority = s.BoosterRaisePriority;
        SwitchPower = s.BoosterSwitchPower;
        CalmBackground = s.BoosterCalmBackground;
        // Un jeu peut avoir plusieurs exécutables : une seule étiquette les regroupe.
        Known = GameCatalog.All.GroupBy(g => g.Name).OrderBy(g => g.Key, StringComparer.CurrentCultureIgnoreCase)
            .Select(g => new KnownGameItem(g.Key, g.Select(x => x.Executable).ToList(), !g.All(x => s.BoosterExcluded.Contains(x.Executable, StringComparer.OrdinalIgnoreCase)), OnKnownChanged)).ToList();
        foreach (var g in s.BoosterGames) Added.Add(new(g));
        _ready = true;
    }

    private AppSettings Settings => _app.Settings.Current;
    private Shell Shell => _app.Shell;

    public IReadOnlyList<KnownGameItem> Known { get; }
    public ObservableCollection<AddedGame> Added { get; } = [];
    public ObservableCollection<ClosableApp> Closable { get; } = [];
    public ObservableCollection<ChangeRecord> NvidiaGames { get; } = [];

    [ObservableProperty] public partial bool IsOn { get; set; }
    [ObservableProperty] public partial string StateText { get; set; } = "";
    /// <summary>Le suivi des parties tourne en ce moment.</summary>
    [ObservableProperty] public partial bool IsRunning { get; set; }
    /// <summary>Activé, mais arrêté depuis son icône : un clic suffit à le relancer.</summary>
    [ObservableProperty] public partial bool CanResume { get; set; }
    [ObservableProperty] public partial string? ConflictText { get; set; }
    [ObservableProperty] public partial string? ProfileText { get; set; }
    [ObservableProperty] public partial bool RaisePriority { get; set; }
    [ObservableProperty] public partial bool SwitchPower { get; set; }
    [ObservableProperty] public partial bool CalmBackground { get; set; }
    /// <summary>Activé par une version précédente : les réglages Windows ou le profil manquent, ou l'ancien programme tourne encore.</summary>
    [ObservableProperty] public partial bool IsIncomplete { get; set; }
    [ObservableProperty] public partial bool HasNvidia { get; set; }

    public async Task RefreshAsync()
    {
        var (running, conflicts, nvidia) = await Task.Run(() => (GameBoosterHost.IsRunning, GameBoosterHost.Conflicts(), _app.Nvidia.IsAvailable));
        IsOn = _app.Booster.IsEnabled;
        StateText = (IsOn, running) switch
        {
            (true, true) => L.T("Actif : il attend le lancement d'un jeu, et se relance tout seul avec Windows, sans fenêtre. Son icône est près de l'horloge, dans les icônes cachées."),
            (true, false) => L.T("En pause jusqu'à la prochaine ouverture de session."),
            (false, true) => L.T("Arrêt en cours."),
            _ => L.T("Désactivé.")
        };
        (IsRunning, CanResume) = (IsOn && running, IsOn && !running);
        ConflictText = conflicts.Count == 0 ? null
            : L.Tf($"{string.Join(L.T(" et "), conflicts)} {(conflicts.Count > 1 ? L.T("font") : L.T("fait"))} déjà ce travail sur ce PC. Gardez un seul outil : ils se gêneraient.");
        ProfileText = SwitchPower && (await _app.Power.GetStateAsync()).OptiLorz is null ? L.T("Le profil OptiLorz sera créé à l'activation du Game Booster.") : null;
        IsIncomplete = IsOn && (!_app.Booster.IsFor(Environment.ProcessPath!) || !await _app.GameMode.IsCompleteAsync(SwitchPower));
        await RefreshClosableAsync();
        HasNvidia = nvidia;
        NvidiaGames.Clear();
        foreach (var r in _app.Journal.Active.Where(r => r.Nvidia is { Setting: NvidiaSettings.Power })) NvidiaGames.Add(r);
    }

    partial void OnRaisePriorityChanged(bool value) => Save(() => Settings.BoosterRaisePriority = value);
    partial void OnSwitchPowerChanged(bool value) => Save(() => Settings.BoosterSwitchPower = value);
    partial void OnCalmBackgroundChanged(bool value) => Save(() => Settings.BoosterCalmBackground = value);

    // --- Applications à fermer pendant une partie

    private async Task RefreshClosableAsync()
    {
        var chosen = Settings.BoosterCloseApps.ToList();
        var games = Settings.BoosterGames.ToList();
        var apps = await Task.Run(() =>
        {
            var open = new AppWindows(new ProcessControl()).List().Where(p => BackgroundPolicy.RefuseCloseReason(p) is null && !games.Contains(p, StringComparer.OrdinalIgnoreCase));
            return chosen.Concat(open.Where(p => !chosen.Any(c => BackgroundPolicy.SameProgram(c, p)))).Select(p => new ClosableApp(p, chosen.Contains(p), OnClosableChanged))
                .OrderByDescending(a => a.IsOn).ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        });
        Closable.Clear();
        foreach (var a in apps) Closable.Add(a);
    }

    private void OnClosableChanged(ClosableApp app) => Save(() =>
    {
        Settings.BoosterCloseApps.RemoveAll(p => BackgroundPolicy.SameProgram(p, app.Path));
        if (app.IsOn) Settings.BoosterCloseApps.Add(app.Path);
    });

    [RelayCommand]
    private void AddClosable()
    {
        var dialog = new OpenFileDialog { Title = L.T("Choisir le programme à fermer pendant vos parties"), Filter = L.T("Programme (*.exe)|*.exe"), CheckFileExists = true };
        if (dialog.ShowDialog() != true) return;
        if (BackgroundPolicy.RefuseCloseReason(dialog.FileName) is { } reason) { Shell.Notify(reason, ToastKind.Error); return; }
        if (Closable.FirstOrDefault(a => BackgroundPolicy.SameProgram(a.Path, dialog.FileName)) is { } known) { known.IsOn = true; return; }
        var app = new ClosableApp(dialog.FileName, false, OnClosableChanged);
        Closable.Insert(0, app);
        app.IsOn = true;
    }

    private void OnKnownChanged(KnownGameItem item) => Save(() =>
    {
        Settings.BoosterExcluded.RemoveAll(e => item.Executables.Contains(e, StringComparer.OrdinalIgnoreCase));
        if (!item.IsOn) Settings.BoosterExcluded.AddRange(item.Executables);
    });

    /// <summary>Le Game Booster relit ces choix au lancement de chaque jeu : aucun redémarrage n'est nécessaire.</summary>
    private void Save(Action change)
    {
        if (!_ready) return;
        change();
        _app.Settings.Save();
    }

    [RelayCommand]
    private async Task ResumeAsync()
    {
        var result = _app.Booster.Start(Environment.ProcessPath!);
        if (!result.Success) Shell.Notify(result);
        for (var i = 0; i < 20 && !GameBoosterHost.IsRunning; i++) await Task.Delay(150);
        await RefreshAsync();
    }

    [RelayCommand]
    private async Task ToggleAsync()
    {
        if (_app.Booster.IsEnabled)
        {
            Shell.Notify(await Shell.TrackAsync(L.T("Arrêt en cours"), _app.GameMode.DisableAsync));
            _app.KeepBackgroundIcon();
            Shell.NotifySystemChanged();
            return;
        }
        await ActivateAsync();
    }

    /// <summary>Activation complète. Sert aussi à compléter un Mode Jeu activé par une version précédente.</summary>
    [RelayCommand]
    private async Task ActivateAsync()
    {
        var settings = await _app.GameMode.PrepareAsync();
        var signOut = settings.Any(p => OptimizationCatalog.Find(p.SourceId)?.Restart == RestartNeed.SignOut);
        var during = new[] { RaisePriority ? L.T("priorité Haute") : null, SwitchPower ? L.T("profil OptiLorz") : null, CalmBackground ? L.T("programmes gourmands freinés") : null }.OfType<string>().DefaultIfEmpty(L.T("aucune action choisie"));
        var (confirmed, point) = await Shell.AskAsync(new()
        {
            Title = L.T("Booster automatiquement vos jeux ?"), ConfirmText = L.T("Activer"), OfferRestorePoint = true, HideDetails = true,
            Message = L.T("OptiLorz règle Windows pour le jeu, puis attend vos parties en arrière-plan, sans fenêtre ni droits administrateur. Pendant un jeu, il lui donne la priorité et freine les programmes trop gourmands, jusqu'à ce que vous quittiez. Désactiver l'interrupteur remet vos réglages d'avant. Gardez OptiLorz.exe sur ce PC.")
                + (signOut ? L.T(" Le réglage de la souris prend effet à la prochaine ouverture de session.") : "")
                + (ConflictText is { } conflict ? " " + conflict : ""),
            Lines =
            [
                .. settings.SelectMany(p => p.Writes.Select(w => new DialogLine(L.Tf($"{p.Title} : {Labels.LowerFirst(w.Label)}"), w.CurrentText, w.DesiredText, w.Target.Display))),
                new(L.T("Game Booster à l'ouverture de session"), L.T("Désactivé"), L.T("Activé")),
                new(L.T("Pendant un jeu de la liste"), L.T("Réglages habituels"), string.Join(", ", during)),
                new(L.T("À la fermeture du jeu"), "–", L.T("Retour à l'état initial"))
            ]
        });
        if (!confirmed) return;
        if (point && !await Shell.PreparePointAsync()) return;
        var result = await Shell.TrackAsync(L.T("Activation en cours"), () => _app.GameMode.EnableAsync(settings, SwitchPower, Environment.ProcessPath!));
        Shell.Notify(result);
        // Le processus met un instant à se déclarer actif.
        for (var i = 0; i < 20 && !GameBoosterHost.IsRunning; i++) await Task.Delay(150);
        Shell.NotifySystemChanged();
    }

    private string? PickGame(string title)
    {
        var dialog = new OpenFileDialog { Title = title, Filter = L.T("Programme (*.exe)|*.exe"), CheckFileExists = true };
        if (dialog.ShowDialog() != true) return null;
        if (GameCatalog.RefuseReason(dialog.FileName) is not { } reason) return dialog.FileName;
        Shell.Notify(reason, ToastKind.Error);
        return null;
    }

    [RelayCommand]
    private void AddGame()
    {
        if (PickGame(L.T("Choisir l'exécutable du jeu")) is not { } file) return;
        if (Settings.BoosterGames.Contains(file, StringComparer.OrdinalIgnoreCase)) { Shell.Notify(L.T("Ce jeu est déjà dans votre liste.")); return; }
        Save(() => Settings.BoosterGames.Add(file));
        Added.Add(new(file));
        Shell.Notify(L.Tf($"{Path.GetFileNameWithoutExtension(file)} est ajouté."), ToastKind.Success);
    }

    [RelayCommand]
    private void RemoveGame(AddedGame game)
    {
        Save(() => Settings.BoosterGames.Remove(game.Entry));
        Added.Remove(game);
    }

    [RelayCommand]
    private async Task AddNvidiaAsync()
    {
        if (PickGame(L.T("Choisir le jeu à régler")) is not { } file) return;
        var state = await Task.Run(() => _app.Nvidia.Find(file));
        if (state is null) { Shell.Notify(L.T("Le pilote NVIDIA n'a pas de profil pour ce jeu. Ajoutez-le d'abord dans le Panneau de configuration NVIDIA."), ToastKind.Error); return; }
        var (confirmed, _) = await Shell.AskAsync(new()
        {
            Title = L.Tf($"Alimentation maximale pour {state.Name}"), ConfirmText = L.T("Appliquer"), RequireRestorePoint = true,
            Message = L.T("La carte graphique garde ses fréquences normales les plus élevées pendant ce jeu, sans surcadençage. Utile seulement si le jeu saccade en scène calme. Consommation et chaleur augmentent."),
            Consent = L.T("J'accepte de modifier ce réglage du pilote NVIDIA."),
            Lines = [new(L.T("Mode de gestion de l'alimentation"), NvidiaSettings.Describe(NvidiaSettings.Power, state.Own(NvidiaSettings.Power)), L.T("Performances maximales"), state.Name)]
        });
        if (!confirmed) return;
        Shell.Notify(await Shell.TrackAsync(L.T("Réglage du pilote NVIDIA"), () => _app.Coordinator.SetNvidiaPowerAsync(file, state.Name)));
        Shell.NotifySystemChanged();
    }

    [RelayCommand] private Task RestoreNvidiaAsync(ChangeRecord record) => Shell.RestoreAsync([record], L.T("Rétablir l'alimentation du GPU"));
}
