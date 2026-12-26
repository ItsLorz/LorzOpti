using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OptiLorz.App.Ui;
using OptiLorz.Core;
using OptiLorz.Models;
using OptiLorz.Services;

namespace OptiLorz.App.ViewModels;

/// <summary>Une optimisation du catalogue, avec son état réel sur ce PC.</summary>
public sealed partial class OptimizationItem(OptimizationStatus status, ChangeRecord? record) : ObservableObject
{
    public OptimizationDefinition Definition => status.Definition;
    public ChangeRecord? Record { get; } = record;
    public string StateText => status.StateText;
    public string? UnsupportedReason => status.UnsupportedReason;
    public bool IsApplied => status.State == OptimizationState.Applied;
    public bool CanApply => status.State == OptimizationState.NotApplied;
    public bool CanUndo => Record is not null;
    public bool IsRecommended => status.IsRecommended;
    public string RiskText => Definition.Risk == RiskLevel.Safe ? L.T("Risque faible") : L.T("Risque modéré");
    public bool IsSafe => Definition.Risk == RiskLevel.Safe;
    public string Badge => status.State switch
    {
        OptimizationState.Applied => L.T("Déjà en place"),
        OptimizationState.Unsupported => L.T("Non pris en charge"),
        OptimizationState.Unknown => L.T("État illisible"),
        _ => IsRecommended ? L.T("Recommandé pour ce PC") : L.T("Facultatif")
    };
    public string TechnicalDetails => string.Join(Environment.NewLine, Definition.Writes.Select(w => w.Target.Display));
    [ObservableProperty] public partial bool IsSelected { get; set; } = status.IsRecommended;
}

public sealed partial class StartupItem(StartupEntry entry) : ObservableObject
{
    public StartupEntry Entry { get; } = entry;
    public bool CanToggle => !Entry.IsProtected;
    public string Detail => string.Join(", ", new[] { Entry.Publisher, Entry.Origin switch { StartupOrigin.StoreTask => "Microsoft Store", StartupOrigin.UserRun or StartupOrigin.UserFolder => L.T("votre compte"), _ => L.T("tous les comptes") } }.Where(s => s.Length > 0));
    public string? Hint => Entry.ProtectionReason is { } r ? L.T("À conserver. ") + r : null;
    // La position ne change qu'après confirmation et relecture de l'état réel.
    public bool IsOn => Entry.IsEnabled;
    public void Refresh() => OnPropertyChanged(nameof(IsOn));
}

/// <summary>Tâche planifiée d'un logiciel tiers. Celles qui servent à la sécurité ou aux pilotes sont verrouillées.</summary>
public sealed partial class TaskItem(ScheduledTaskInfo info) : ObservableObject
{
    public ScheduledTaskInfo Info { get; } = info;
    public bool CanToggle => !Info.IsProtected;
    public bool IsOn => Info.Enabled;
    public string? Hint => Info.ProtectionReason is { } r ? L.T("À conserver. ") + r : null;
}

public sealed record ProcessRow(ProcessUsage Usage)
{
    public string CpuText => Usage.CpuPercent is { } c ? L.Tf($"{c:0.0} %") : L.T("Protégé");
    public string MemoryText => Format.Bytes(Usage.WorkingSetBytes);
    public string Subtitle => Usage.InstanceCount > 1 ? L.Tf($"{Usage.Category}, {Usage.InstanceCount} processus") : Usage.Category;
}

public sealed partial class OptimizationViewModel : PageViewModel
{
    private const string Safe = "Sécurisé", Advanced = "Avancé", Discouraged = "Ce qu'OptiLorz refuse", StartupTab = "Démarrage", ProcessTab = "Processus", TaskTab = "Tâches planifiées";
    private List<OptimizationItem> _all = [];

    public OptimizationViewModel(AppServices app) : base(app, "optimization", "Windows", "\uEC4A")
    {
        Tab = Safe;
        Shell.SystemChanged += () => { if (_all.Count > 0) _ = LoadAsync(); };
    }

    public IReadOnlyList<string> Tabs { get; } = [Safe, Advanced, Discouraged, StartupTab, ProcessTab, TaskTab];
    public IReadOnlyList<DiscouragedTweak> DiscouragedTweaks => OptimizationCatalog.Discouraged;
    public ObservableCollection<OptimizationItem> Items { get; } = [];
    public ObservableCollection<StartupItem> StartupItems { get; } = [];
    public ObservableCollection<ProcessRow> Processes { get; } = [];
    public ObservableCollection<TaskItem> Tasks { get; } = [];

    [ObservableProperty] public partial string Tab { get; set; }
    [ObservableProperty] public partial string TabDescription { get; set; } = "";
    [ObservableProperty] public partial string SelectionText { get; set; } = "";

    public bool ShowItems => Tab is Safe or Advanced;
    public bool ShowDiscouraged => Tab == Discouraged;
    public bool ShowStartup => Tab == StartupTab;
    public bool ShowProcesses => Tab == ProcessTab;
    public bool ShowTasks => Tab == TaskTab;

    partial void OnTabChanged(string value)
    {
        foreach (var name in new[] { nameof(ShowItems), nameof(ShowDiscouraged), nameof(ShowStartup), nameof(ShowProcesses), nameof(ShowTasks) }) OnPropertyChanged(name);
        TabDescription = value switch
        {
            Safe => L.T("Réglages réversibles à faible risque. Rien n'est appliqué sans votre confirmation."),
            Advanced => L.T("Réglages qui demandent de bien comprendre leur impact. Un point de restauration Windows est obligatoire."),
            Discouraged => L.Tf($"{OptimizationCatalog.Discouraged.Count} mythes d'optimisation très répandus, et pourquoi OptiLorz ne les applique pas."),
            StartupTab => L.T("Désactiver un programme ici ne le désinstalle pas. Vous pouvez le réactiver à tout moment."),
            ProcessTab => L.T("Les programmes qui occupent le plus le processeur et la mémoire en ce moment."),
            _ => L.T("Tâches automatiques ajoutées par vos logiciels. Un point de restauration Windows est obligatoire pour en changer une.")
        };
        FilterItems();
        if (value == ProcessTab) _ = LoadProcessesAsync();
        if (value == TaskTab) _ = LoadTasksAsync();
    }

    public override Task OnOpenedAsync() => LoadAsync();

    [RelayCommand]
    private Task LoadAsync() => RunAsync(async () =>
    {
        var states = await App.Optimizations.EvaluateAsync();
        var active = App.Journal.Active;
        _all = states.Where(s => !s.Definition.IsGaming).Select(s => new OptimizationItem(s, active.FirstOrDefault(r => r.SourceId == s.Definition.Id))).ToList();
        foreach (var i in _all) i.PropertyChanged += (_, _) => CountSelection();
        FilterItems();
        StartupItems.Clear();
        foreach (var e in await App.Startup.ListAsync()) StartupItems.Add(new(e));
    });

    private void FilterItems()
    {
        Items.Clear();
        foreach (var i in _all.Where(i => i.Definition.Risk == (Tab == Advanced ? RiskLevel.Advanced : RiskLevel.Safe)).OrderByDescending(i => i.CanApply).ThenByDescending(i => i.IsRecommended)) Items.Add(i);
        CountSelection();
    }

    private void CountSelection()
    {
        var n = Items.Count(i => i.IsSelected && i.CanApply);
        SelectionText = n == 0 ? L.T("Aucun réglage sélectionné") : Format.Count(n, L.T("réglage sélectionné"), L.T("réglages sélectionnés"));
        ApplySelectionCommand.NotifyCanExecuteChanged();
    }

    private bool HasSelection => Items.Any(i => i.IsSelected && i.CanApply);

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private Task ApplySelectionAsync() => ApplyAsync(Items.Where(i => i.IsSelected && i.CanApply).ToList());

    [RelayCommand]
    private Task ApplyOneAsync(OptimizationItem item) => ApplyAsync([item]);

    private async Task ApplyAsync(List<OptimizationItem> items)
    {
        var plans = items.Select(i => App.Optimizations.Plan(i.Definition, "Windows")).OfType<PlannedChange>().ToList();
        await Shell.ConfirmAndApplyAsync(plans, items.Count == 1 ? items[0].Definition.Name : L.T("Appliquer la sélection"), L.T("Voici ce qui va changer sur ce PC."));
    }

    [RelayCommand]
    private Task UndoAsync(OptimizationItem item) => item.Record is { } r ? Shell.RestoreAsync([r], L.T("Annuler cette modification")) : Task.CompletedTask;

    [RelayCommand]
    private async Task ToggleStartupAsync(StartupItem item)
    {
        var enable = !item.Entry.IsEnabled;
        await Shell.ConfirmAndApplyAsync([App.Startup.PlanToggle(item.Entry, enable)], $"{(enable ? L.T("Activer") : L.T("Désactiver"))} {item.Entry.DisplayName}",
            enable ? L.T("Ce programme se lancera à chaque ouverture de session.") : L.T("Ce programme ne se lancera plus tout seul. Il reste installé et utilisable."));
        item.Refresh();
    }

    [RelayCommand]
    private Task LoadProcessesAsync() => RunAsync(async () =>
    {
        var rows = await App.Processes.SampleAsync(14);
        Processes.Clear();
        foreach (var p in rows) Processes.Add(new(p));
    });

    private Task LoadTasksAsync() => RunAsync(async () =>
    {
        var found = await App.Processes.ListThirdPartyTasksAsync();
        Tasks.Clear();
        foreach (var t in found.OrderBy(t => t.IsProtected).ThenBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase)) Tasks.Add(new(t));
    });

    [RelayCommand]
    private async Task ToggleTaskAsync(TaskItem item)
    {
        var enable = !item.IsOn;
        var (confirmed, _) = await Shell.AskAsync(new()
        {
            Title = $"{(enable ? L.T("Activer") : L.T("Désactiver"))} {item.Info.Name}", ConfirmText = enable ? L.T("Activer") : L.T("Désactiver"), RequireRestorePoint = true,
            Message = enable ? L.T("Cette tâche se lancera de nouveau automatiquement.")
                : L.T("Cette tâche ne se lancera plus toute seule. Le logiciel reste installé, mais il peut perdre une fonction automatique, comme sa recherche de mises à jour."),
            Consent = enable ? null : L.T("Je connais le rôle de cette tâche et je souhaite la désactiver."),
            Lines = [new(item.Info.Name, item.IsOn ? L.T("Activée") : L.T("Désactivée"), enable ? L.T("Activée") : L.T("Désactivée"), item.Info.Path)]
        });
        if (!confirmed) return;
        Shell.Notify(await Shell.TrackAsync(L.T("Modification de la tâche planifiée"), () => App.Coordinator.SetTaskAsync(item.Info.Path, enable)));
        Shell.NotifySystemChanged();
        await LoadTasksAsync();
    }

    [RelayCommand]
    private async Task CloseProcessAsync(ProcessRow row)
    {
        if (await ProcessClosing.AskAsync(App, row)) await LoadProcessesAsync();
    }

    [RelayCommand] private void OpenScheduler() => Shell.OpenSystemTool("mmc.exe", "taskschd.msc");
}

internal static class ProcessClosing
{
    public static async Task<bool> AskAsync(AppServices app, ProcessRow row)
    {
        var (confirmed, _) = await app.Shell.AskAsync(new()
        {
            Title = L.Tf($"Fermer {row.Usage.Description}"), ConfirmText = L.T("Demander la fermeture"),
            Message = L.T("OptiLorz envoie une demande de fermeture normale, sans forcer. Enregistrez votre travail dans ce programme avant de continuer.")
        });
        if (!confirmed) return false;
        app.Shell.Notify(await app.Processes.RequestCloseAsync(row.Usage.Name));
        return true;
    }
}

public sealed record GamingCheck(string Name, string Value, string Hint, bool IsGood, bool IsNeutral, string? Link, string? LinkText);

public sealed partial class GamingViewModel : PageViewModel
{
    private List<OptimizationItem> _items = [];

    public GamingViewModel(AppServices app, BoosterViewModel booster) : base(app, "gaming", L.T("Jeux"), "\uE7FC")
    {
        Booster = booster;
        Metrics = [_temperature, _load, _vram, _core, _memory, _fan];
        Shell.SystemChanged += () => { if (_items.Count > 0) _ = LoadAsync(); };
    }

    private readonly TileViewModel _temperature = new("\uE9CA", L.T("Température")), _load = new("\uE9D9", L.T("Charge")), _vram = new("\uE7F4", L.T("Mémoire vidéo")),
        _core = new("\uE945", L.T("Fréquence du GPU")), _memory = new("\uE950", L.T("Fréquence de la VRAM")), _fan = new("\uE9F5", L.T("Ventilateur"));
    private ulong? _vramTotal;

    public BoosterViewModel Booster { get; }
    public IReadOnlyList<TileViewModel> Metrics { get; }
    [ObservableProperty] public partial string GpuName { get; set; } = "";
    public ObservableCollection<InfoRow> Configuration { get; } = [];
    public ObservableCollection<GamingCheck> Checks { get; } = [];
    public ObservableCollection<OptimizationItem> Items { get; } = [];
    public ObservableCollection<string> Advice { get; } = [];
    public ObservableCollection<ProcessRow> Processes { get; } = [];
    [ObservableProperty] public partial string Headline { get; set; } = L.T("Vérification de vos réglages de jeu");
    [ObservableProperty] public partial string Summary { get; set; } = "";
    [ObservableProperty] public partial bool CanRestore { get; set; }

    public override Task OnOpenedAsync()
    {
        StartLive(1000, ShowLive);
        return LoadAsync();
    }

    private void ShowLive(LiveMetrics m)
    {
        var unknown = L.T("Non communiqué");
        _temperature.Value = m.GpuTemperature is { } t ? $"{t:0} °C" : unknown;
        _temperature.Percent = m.GpuTemperature;
        _load.Value = m.GpuPercent is { } p ? L.Tf($"{p:0} %") : unknown;
        _load.Percent = m.GpuPercent;
        _vram.Value = m.GpuMemoryUsed is { } used ? _vramTotal is { } total ? L.Tf($"{Format.Bytes(used)} sur {Format.Bytes(total)}") : Format.Bytes(used) : unknown;
        _vram.Percent = m.GpuMemoryUsed is { } v && _vramTotal is > 0 ? v * 100.0 / _vramTotal : null;
        _core.Value = m.GpuCoreMhz is { } c ? $"{c:0} MHz" : unknown;
        _memory.Value = m.GpuMemoryMhz is { } f ? $"{f:0} MHz" : unknown;
        _fan.Value = m.GpuFanRpm is { } r ? r == 0 ? L.T("À l'arrêt") : L.Tf($"{r:N0} tr/min") : unknown;
    }

    [RelayCommand]
    private Task LoadAsync() => RunAsync(async () =>
    {
        await Booster.RefreshAsync();
        var s = await App.Diagnostics.GetSnapshotAsync();
        var states = await App.Optimizations.EvaluateAsync();
        var startup = (await App.Startup.ListAsync()).Count(e => e.IsEnabled);
        var power = await App.Power.GetStateAsync();
        var active = App.Journal.Active;

        _items = states.Where(o => o.Definition.IsGaming).Select(o => new OptimizationItem(o, active.FirstOrDefault(r => r.SourceId == o.Definition.Id))).ToList();
        Fill(Items, _items);
        CanRestore = active.Any(r => r.Group == "Gaming");
        var remaining = _items.Count(i => i.IsRecommended);
        Headline = remaining == 0 ? L.T("Vos réglages de jeu essentiels sont en place") : $"{Format.Count(remaining, L.T("réglage de jeu à activer"), L.T("réglages de jeu à activer"))}";
        Summary = L.T("Ces réglages visent la régularité et la latence. OptiLorz ne mesure pas les FPS et n'annonce donc aucun gain chiffré.");

        GpuName = s.MainGpu?.Name ?? L.T("Aucune carte graphique détectée");
        _vramTotal = s.MainGpu?.VramBytes;
        var screen = s.Displays.FirstOrDefault(d => d.IsPrimary);
        Fill(Configuration,
        [
            new(L.T("Processeur"), s.Cpu.Name), new(L.T("Carte graphique"), s.MainGpu?.Name ?? L.T("Non détectée")), new(L.T("Mémoire vidéo"), s.MainGpu?.VramBytes is { } v ? Format.Bytes(v) : L.T("Non communiquée")),
            new(L.T("Mémoire RAM"), Format.Bytes(s.Memory.TotalBytes) + (s.Memory.ConfiguredMhz is { } f ? L.Tf($" à {f} MT/s") : "")),
            new(L.T("Écran principal"), screen is null ? L.T("Non détecté") : L.Tf($"{screen.Width} × {screen.Height} à {screen.CurrentHz} Hz"))
        ]);

        var checks = new List<GamingCheck>();
        if (screen is not null)
        {
            var full = screen.CurrentHz >= screen.MaxHz - 1;
            checks.Add(new(L.T("Fréquence de l'écran"), $"{screen.CurrentHz} Hz", full ? L.T("C'est le maximum à cette définition.") : L.Tf($"Votre écran accepte {screen.MaxHz} Hz."), full, false, full ? null : "ms-settings:display-advanced", L.T("Régler")));
        }
        if (s.Memory is { ConfiguredMhz: { } used, RatedMhz: { } rated })
        {
            var full = used >= rated * 0.97;
            checks.Add(new(L.T("Fréquence de la RAM"), $"{used} MT/s", full ? L.T("La mémoire utilise la fréquence annoncée.") : L.Tf($"Vos barrettes annoncent {rated} MT/s. Le profil XMP ou EXPO se règle dans le BIOS, qu'OptiLorz ne modifie pas."), full, !full, null, null));
        }
        checks.Add(new(L.T("Profil d'alimentation"), power.Active.Name, L.T("Le mode Performance propose un profil ajusté à ce PC."), power.OptiLorz is { IsActive: true }, power.OptiLorz is not { IsActive: true }, null, null));
        checks.Add(new(L.T("Programmes au démarrage"), startup.ToString(), startup <= 5 ? L.T("Un nombre raisonnable.") : L.T("Chaque programme garde de la mémoire pendant vos parties."), startup <= 5, false, null, null));
        checks.Add(new(L.T("Jeux et carte graphique"), L.T("Choix par jeu"), L.T("Vérifiez qu'un jeu utilise bien la carte graphique principale."), false, true, "ms-settings:display-advancedgraphics", L.T("Ouvrir")));
        Fill(Checks, checks);
        Fill(Advice, BuildAdvice(s));

        Fill(Processes, (await App.Processes.SampleAsync(14)).Where(p => p.Category != "Windows" && p.Category != L.T("Sécurité")).Take(6).Select(p => new ProcessRow(p)));
    });

    private static IEnumerable<string> BuildAdvice(SystemSnapshot s)
    {
        if (s.MainGpu is { } gpu)
        {
            if (gpu.IsIntegrated) yield return L.T("Circuit graphique intégré : baissez d'abord la définition du jeu, c'est le réglage le plus efficace.");
            else if (gpu.VramBytes is { } v)
                yield return v < 7UL << 30 ? L.T("Moins de 8 Go de mémoire vidéo : réduisez la qualité des textures si le jeu saccade.")
                    : v < 11UL << 30 ? L.T("8 à 10 Go de mémoire vidéo : en 1440p et plus, évitez les textures maximales dans les jeux récents.") : L.T("Mémoire vidéo confortable : les textures élevées ne devraient pas vous limiter.");
            if (gpu.Vendor == "NVIDIA" && gpu.Name.Contains("RTX")) yield return L.T("Activez NVIDIA Reflex dans les jeux compatibles : c'est le moyen le plus sûr de réduire la latence. DLSS aide lorsque la carte graphique est à 100 %.");
            if (gpu.Vendor == "AMD" && !gpu.IsIntegrated) yield return L.T("Essayez Radeon Anti-Lag et FSR dans les jeux compatibles lorsque la carte graphique est à 100 %.");
            if (gpu.DriverDate is { } d && DateTime.Now - d > TimeSpan.FromDays(270)) yield return L.Tf($"Votre pilote graphique date de {d.ToString("MMMM yyyy", L.Culture)}. Cherchez une version récente sur le site de {gpu.Vendor}.");
        }
        if (s.Memory.TotalBytes < 15UL << 30) yield return L.T("Moins de 16 Go de RAM : fermez votre navigateur avant de lancer un jeu récent.");
        if (s.Memory.Modules == 1) yield return L.T("Une seule barrette de RAM : deux barrettes identiques doublent la bande passante et aident nettement le processeur en jeu.");
        if (s.SystemVolume?.Kind == DiskKind.Hdd) yield return L.T("Windows est sur un disque dur : un SSD réduirait fortement les temps de chargement.");
        if (s.HasBattery) yield return L.T("Jouez branché sur secteur : sur batterie, le processeur et la carte graphique sont limités.");
        yield return L.T("Limitez les FPS juste sous la fréquence de l'écran avec G-Sync ou FreeSync pour une image plus régulière.");
    }

    [RelayCommand]
    private async Task ActivateAsync()
    {
        var plans = _items.Where(i => i.IsSelected && i.CanApply).Select(i => App.Optimizations.Plan(i.Definition, L.T("Gaming"))).OfType<PlannedChange>().ToList();
        if (plans.Count == 0)
        {
            Shell.Notify(_items.Any(i => i.CanApply) ? L.T("Cochez au moins un réglage à appliquer.") : L.T("Tous les réglages de jeu pris en charge sont déjà en place."));
            return;
        }
        await Shell.ConfirmAndApplyAsync(plans, L.T("Activer l'optimisation gaming"), L.T("Seuls ces réglages vont changer. Vous pourrez tout restaurer ensuite."));
    }

    [RelayCommand]
    private Task RestoreAsync() => Shell.RestoreAsync(App.Journal.Active.Where(r => r.Group == "Gaming").ToList(), L.T("Restaurer les réglages de jeu"));

    [RelayCommand]
    private Task UndoAsync(OptimizationItem item) => item.Record is { } r ? Shell.RestoreAsync([r], L.T("Annuler cette modification")) : Task.CompletedTask;

    [RelayCommand]
    private async Task CloseProcessAsync(ProcessRow row)
    {
        if (await ProcessClosing.AskAsync(App, row)) await LoadAsync();
    }

    private static void Fill<T>(ObservableCollection<T> target, IEnumerable<T> items)
    {
        target.Clear();
        foreach (var i in items) target.Add(i);
    }
}
