using System.Collections.ObjectModel;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using OptiLorz.App.Ui;
using OptiLorz.Core;
using OptiLorz.Infrastructure;
using OptiLorz.Models;
using OptiLorz.Services;

namespace OptiLorz.App.ViewModels;

// --- Applications --------------------------------------------------------------------------

public sealed partial class AppRow(InstalledApp app) : ObservableObject
{
    [ObservableProperty, NotifyPropertyChangedFor(nameof(SizeText))] public partial InstalledApp App { get; set; } = app;
    public bool HasFolder => App.InstallLocation is not null;
    public string Initial => App.Name[..1].ToUpperInvariant();
    public string TypeText => App.Kind == AppKind.Classic ? L.T("Logiciel installé") : App.IsWindowsApp ? L.T("Application Windows") : "Microsoft Store";
    public string SizeText => App.SizeBytes is { } s ? Format.Bytes(s) : "–";
    public string DateText => App.InstallDate?.ToString("dd/MM/yyyy", L.Culture) ?? "–";
    public string Subtitle => App.Publisher.Length > 0 ? $"{App.Publisher}, {Labels.LowerFirst(TypeText)}" : TypeText;
    public bool CanUninstall => !App.IsProtected;
    public string? Note => App.UselessReason ?? App.ProtectionReason;
    public bool IsSuggestion => App.UselessReason is not null;
}

public sealed partial class AppsViewModel(AppServices app) : PageViewModel(app, "apps", L.T("Mes Apps"), "\uE71D")
{
    private const string All = "Toutes", Windows = "Windows", Classic = "Installées", Startup = "Au démarrage", Useless = "Peut-être inutiles";
    private const string ByName = "Nom", BySize = "Taille", ByDate = "Date";
    private IReadOnlyList<AppRow> _all = [];
    private CancellationTokenSource? _measuring;

    /// <summary>Panneau des mises à jour. Un nouveau à chaque ouverture : la recherche ne part que sur ce clic.</summary>
    [RelayCommand] private void ShowUpdates() => new UpdatesViewModel(App, () => _ = LoadAsync()).OpenCommand.Execute(null);

    public IReadOnlyList<string> Filters { get; } = [All, Windows, Classic, Startup, Useless];
    [ObservableProperty] public partial string Filter { get; set; } = All;
    public IReadOnlyList<string> Sorts { get; } = [ByName, BySize, ByDate];
    [ObservableProperty] public partial string Sort { get; set; } = ByName;
    [ObservableProperty] public partial string Search { get; set; } = "";
    [ObservableProperty] public partial bool ShowProtected { get; set; }
    /// <summary>Filtres et tri, repliés par défaut.</summary>
    [ObservableProperty] public partial bool ShowOptions { get; set; }
    [RelayCommand] private void ToggleOptions() => ShowOptions = !ShowOptions;
    [ObservableProperty] public partial IReadOnlyList<AppRow> Items { get; set; } = [];
    [ObservableProperty] public partial string CountText { get; set; } = "";
    [ObservableProperty] public partial string? HiddenText { get; set; }

    partial void OnFilterChanged(string value) => Refresh();
    partial void OnSearchChanged(string value) => Refresh();
    partial void OnSortChanged(string value) => Refresh();
    partial void OnShowProtectedChanged(bool value) => Refresh();

    public override Task OnOpenedAsync()
    {
        if (_all.Count == 0) return LoadAsync();
        MeasureStoreApps();
        return Task.CompletedTask;
    }

    [RelayCommand]
    private Task LoadAsync() => RunAsync(async () =>
    {
        _all = (await App.Apps.ListAsync()).Select(a => new AppRow(a)).ToList();
        Refresh();
        MeasureStoreApps();
    });

    public override void OnClosed()
    {
        base.OnClosed();
        _measuring?.Cancel();
    }

    /// <summary>Windows ne donne pas la taille des applications du Store : elle est calculée une par une, sans gêner la page.</summary>
    private async void MeasureStoreApps()
    {
        _measuring?.Cancel();
        var token = (_measuring = new()).Token;
        try
        {
            foreach (var row in _all.Where(r => r.App.SizeBytes is null && r.App.Kind == AppKind.Store).ToList())
                if (await App.Apps.MeasureAsync(row.App, token) is { } size) row.App = row.App with { SizeBytes = size };
            if (Sort == BySize) Refresh();
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { App.Log.Error("Taille des applications illisible", e); }
    }

    private void Refresh()
    {
        var shown = _all.Where(r => ShowProtected || !r.App.IsProtected)
            .Where(r => Filter switch { Windows => r.App.IsWindowsApp, Classic => !r.App.IsWindowsApp, Startup => r.App.RunsAtStartup, Useless => r.IsSuggestion, _ => true })
            .Where(r => Search.Length == 0 || r.App.Name.Contains(Search, StringComparison.CurrentCultureIgnoreCase) || r.App.Publisher.Contains(Search, StringComparison.CurrentCultureIgnoreCase)).ToDictionary<AppRow, object>(r => r.App, ReferenceEqualityComparer.Instance);
        Items = AppFolders.Sort(shown.Values.Select(r => r.App), Sort switch { BySize => AppSort.Size, ByDate => AppSort.Date, _ => AppSort.Name }).Select(a => shown[a]).ToList();
        var hidden = ShowProtected ? 0 : _all.Count(r => r.App.IsProtected);
        HiddenText = hidden > 0 ? $"{Format.Count(hidden, L.T("composant protégé de Windows masqué"), L.T("composants protégés de Windows masqués"))}" : null;
        CountText = Format.Count(Items.Count, L.T("application"), L.T("applications"));
    }

    [RelayCommand]
    private void OpenFolder(AppRow row)
    {
        if (App.Apps.OpenFolder(row.App) is { Success: false } failure) Shell.Notify(failure);
    }

    [RelayCommand]
    private async Task UninstallAsync(AppRow row)
    {
        var store = row.App.Kind == AppKind.Store;
        var (confirmed, _) = await Shell.AskAsync(new()
        {
            Title = L.Tf($"Désinstaller {row.App.Name}"), IsDanger = true, ConfirmText = L.T("Désinstaller"),
            Message = (row.App.UselessReason is { } why ? why + " " : "") + (store
                ? L.T("L'application sera retirée de votre compte avec ses réglages. Vous pourrez la réinstaller depuis le Microsoft Store.")
                : L.T("Le désinstalleur officiel de l'éditeur va s'ouvrir. OptiLorz ne peut pas annuler une désinstallation : il faudra réinstaller le logiciel.")),
            Consent = L.T("Je veux désinstaller cette application.")
        });
        if (!confirmed) return;
        await RunAsync(async () =>
        {
            Shell.Notify(L.Tf($"Désinstallation de {row.App.Name} en cours."));
            Shell.Notify(await App.Apps.UninstallAsync(row.App));
        });
        await LoadAsync();
    }
}

// --- Mode performance ----------------------------------------------------------------------

public sealed partial class PowerViewModel : PageViewModel
{
    public PowerViewModel(AppServices app) : base(app, "power", L.T("Alimentation"), "\uE945") => Shell.SystemChanged += () => { if (ActiveName.Length > 0) _ = LoadAsync(); };

    public ObservableCollection<PowerSettingDifference> Differences { get; } = [];
    [ObservableProperty] public partial string ActiveName { get; set; } = "";
    [ObservableProperty] public partial bool IsActive { get; set; }
    [ObservableProperty] public partial bool Exists { get; set; }
    [ObservableProperty] public partial string StateText { get; set; } = "";
    [ObservableProperty] public partial string BaseName { get; set; } = "Windows";
    [ObservableProperty] public partial bool HasBattery { get; set; }
    [ObservableProperty] public partial string? PreviousText { get; set; }
    [ObservableProperty] public partial bool RunsAtStartup { get; set; }

    public override Task OnOpenedAsync() => LoadAsync();

    [RelayCommand]
    private Task LoadAsync() => RunAsync(async () =>
    {
        var s = await App.Power.GetStateAsync();
        HasBattery = SystemNative.HasBattery();
        ActiveName = s.Active.Name;
        IsActive = s.OptiLorz is { IsActive: true };
        Exists = s.OptiLorz is not null;
        BaseName = s.Base?.Name ?? "Windows";
        StateText = s.Base is null ? L.T("Le profil équilibré de Windows est absent : création impossible sur ce PC.")
            : IsActive ? L.T("Le profil OptiLorz est actif.") : Exists ? L.T("Le profil est créé, mais pas actif.") : L.T("Le profil n'est pas encore créé. Vos profils existants ne seront pas modifiés.");
        RunsAtStartup = App.PowerStartup.IsEnabled;
        var previous = App.Power.Previous?.PreviousSchemeName;
        PreviousText = IsActive && previous is not null ? L.Tf($"Profil précédent : {previous}") : null;
        Differences.Clear();
        foreach (var d in s.Differences) Differences.Add(d);
    });

    [RelayCommand]
    private async Task ActivateAsync()
    {
        var (confirmed, point) = await Shell.AskAsync(new()
        {
            Title = Exists ? L.T("Activer le profil OptiLorz") : L.T("Créer et activer le profil OptiLorz"), ConfirmText = L.T("Activer"), OfferRestorePoint = true,
            Message = HasBattery ? L.T("Le profil augmente la consommation sur secteur. Sur batterie, les réglages d'origine restent presque inchangés.") : L.T("Le profil augmente légèrement la consommation électrique. Le processeur pourra toujours ralentir au repos."),
            Lines = [new(L.T("Profil d'alimentation actif"), ActiveName, PowerPlanBlueprint.Name)]
        });
        if (!confirmed) return;
        await RunAsync(async () =>
        {
            if (point && !await Shell.PreparePointAsync()) return;
            Shell.Notify(await App.Power.ActivateAsync());
        });
        Shell.NotifySystemChanged();
    }

    [RelayCommand]
    private async Task ToggleStartupAsync()
    {
        if (App.PowerStartup.IsEnabled)
        {
            await RunAsync(async () => Shell.Notify(await App.PowerStartup.DisableAsync()));
            Shell.NotifySystemChanged();
            return;
        }
        var lines = new List<DialogLine> { new(L.T("Mode performance à l'ouverture de session"), L.T("Désactivé"), L.T("Activé")) };
        if (!IsActive) lines.Insert(0, new(L.T("Profil d'alimentation actif"), ActiveName, PowerPlanBlueprint.Name));
        var (confirmed, point) = await Shell.AskAsync(new()
        {
            Title = L.T("Activer au démarrage"), ConfirmText = L.T("Activer"), OfferRestorePoint = true, Lines = lines,
            Message = L.T("À chaque ouverture de session, OptiLorz active son profil sans afficher de fenêtre, puis se ferme en moins de deux minutes. Gardez OptiLorz.exe sur ce PC.")
        });
        if (!confirmed) return;
        await RunAsync(async () =>
        {
            if (point && !await Shell.PreparePointAsync()) return;
            if (!IsActive && await App.Power.ActivateAsync() is { Success: false } refused) { Shell.Notify(refused); return; }
            var result = await App.PowerStartup.EnableAsync(Environment.ProcessPath!);
            Shell.Notify(result.Success ? OperationResult.Ok(L.T("Le mode performance s'activera à chaque démarrage.")) : result);
        });
        Shell.NotifySystemChanged();
    }

    [RelayCommand]
    private async Task DeactivateAsync()
    {
        await RunAsync(async () => Shell.Notify(await App.Power.DeactivateAsync()));
        Shell.NotifySystemChanged();
    }

    [RelayCommand]
    private async Task DeleteAsync()
    {
        var (confirmed, _) = await Shell.AskAsync(new()
        {
            Title = L.T("Supprimer le profil OptiLorz"), ConfirmText = L.T("Supprimer"), IsDanger = true,
            Message = L.T("Seul le profil créé par OptiLorz sera supprimé. S'il est actif, votre profil précédent reprend sa place. Vous pourrez le recréer à tout moment.")
        });
        if (!confirmed) return;
        await RunAsync(async () =>
        {
            if (App.PowerStartup.IsEnabled && await App.PowerStartup.DisableAsync() is { Success: false } refused) { Shell.Notify(refused); return; }
            Shell.Notify(await App.Power.DeleteAsync());
        });
        Shell.NotifySystemChanged();
    }

    [RelayCommand] private void OpenWindowsPower() => Shell.OpenSystemTool("control.exe", "powercfg.cpl");
}

// --- Nettoyage -----------------------------------------------------------------------------

public sealed partial class CleanupItem(CleanupCategory category) : ObservableObject
{
    public CleanupCategory Category { get; } = category;
    public bool IsAvailable => Category.BlockedReason is null && !Category.NeedsElevatedScan;
    public string? Notice => Category.BlockedReason ?? (Category.NeedsElevatedScan ? L.T("Taille masquée par Windows. Utilisez « Afficher les tailles masquées » pour la lire.") : null);
    public string CountText => Category.NeedsElevatedScan ? "" : Format.Count(Category.ItemCount, L.T("élément"), L.T("éléments"));
    public string SizeText => Category.NeedsElevatedScan ? "?" : Format.Bytes(Category.TotalBytes);
    [ObservableProperty] public partial bool IsSelected { get; set; } = category is { SelectedByDefault: true, BlockedReason: null, NeedsElevatedScan: false };
}

public sealed partial class CleanupViewModel(AppServices app) : PageViewModel(app, "cleanup", L.T("Nettoyage"), "\uE74D")
{
    public ObservableCollection<VolumeInfo> SolidDisks { get; } = [];
    /// <summary>Un dossier de Windows ne peut pas être mesuré sans autorisation.</summary>
    [ObservableProperty] public partial bool HasHidden { get; set; }
    [ObservableProperty] public partial string CleanText { get; set; } = L.T("Nettoyer la sélection");
    [ObservableProperty] public partial bool IsCelebrating { get; set; }

    public override async Task OnOpenedAsync()
    {
        var s = await App.Diagnostics.GetSnapshotAsync();
        SolidDisks.Clear();
        // Uniquement les SSD : un disque dur n'a pas besoin de TRIM.
        foreach (var v in s.Volumes.Where(v => v.Kind is DiskKind.Ssd or DiskKind.Nvme)) SolidDisks.Add(v);
    }

    public ObservableCollection<CleanupItem> Items { get; } = [];
    [ObservableProperty] public partial bool HasScanned { get; set; }
    [ObservableProperty] public partial string TotalText { get; set; } = "–";
    [ObservableProperty] public partial string Status { get; set; } = L.T("OptiLorz cherche d'abord, puis vous montre chaque catégorie et sa taille. Rien n'est supprimé sans votre accord.");
    [ObservableProperty] public partial double Progress { get; set; }
    [ObservableProperty] public partial bool IsCleaning { get; set; }

    [RelayCommand]
    private Task ScanAsync() => RunAsync(async () =>
    {
        Status = L.T("Analyse en cours");
        IsCelebrating = false;
        Show(await App.Cleanup.ScanAsync());
        HasScanned = true;
        Status = Items.Count == 0 ? L.T("Aucun fichier à nettoyer.") : L.T("Choisissez les catégories à nettoyer. La liste des fichiers s'affiche avant la suppression.");
        Count();
    });

    private void Show(IEnumerable<CleanupCategory> categories)
    {
        Items.Clear();
        foreach (var c in categories)
        {
            var item = new CleanupItem(c);
            item.PropertyChanged += (_, _) => Count();
            Items.Add(item);
        }
        HasHidden = Items.Any(i => i.Category.NeedsElevatedScan);
    }

    /// <summary>Lecture seule, dans un processus administrateur que Windows fait valider.</summary>
    [RelayCommand]
    private Task RevealAsync() => RunAsync(async () =>
    {
        IReadOnlyList<CleanupCategory> machine = [];
        var result = await Shell.TrackAsync(L.T("Lecture des dossiers de Windows"), async () =>
        {
            var (r, categories) = await App.Cleanup.ScanMachineAsync();
            machine = categories;
            return r;
        });
        if (!result.Success) { Shell.Notify(result); return; }
        var ids = machine.Select(c => c.Id).ToHashSet();
        Show(machine.Where(c => c.ItemCount > 0).Concat(Items.Select(i => i.Category).Where(c => !ids.Contains(c.Id))).ToList());
        Count();
    });

    [RelayCommand] private void OpenDiskCleanup() => Shell.OpenSystemTool("cleanmgr.exe");

    [RelayCommand]
    private async Task TrimAsync(VolumeInfo volume)
    {
        var (confirmed, _) = await Shell.AskAsync(new()
        {
            Title = L.Tf($"Optimiser le SSD {volume.Letter}"), ConfirmText = L.T("Lancer le TRIM"),
            Message = L.T("Windows indique au SSD les blocs devenus libres, comme il le fait déjà de lui-même chaque semaine. Aucun fichier n'est déplacé ni supprimé, et le disque n'est pas défragmenté. Windows demandera une autorisation administrateur.")
        });
        if (!confirmed) return;
        Shell.Notify(await Shell.TrackAsync(L.Tf($"TRIM du SSD {volume.Letter}"), () => App.Cleanup.TrimAsync(volume)));
    }

    private void Count()
    {
        TotalText = Format.Bytes(Items.Where(i => i.IsSelected && i.IsAvailable).Sum(i => i.Category.TotalBytes));
        CleanText = L.Tf($"Nettoyer {TotalText}");
        CleanCommand.NotifyCanExecuteChanged();
    }

    private bool HasSelection => Items.Any(i => i.IsSelected && i.IsAvailable);

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private async Task CleanAsync()
    {
        var selected = Items.Where(i => i.IsSelected && i.IsAvailable).Select(i => i.Category).ToList();
        var files = selected.SelectMany(c => c.Files).OrderByDescending(f => f.SizeBytes).ToList();
        var warnings = string.Join(" ", selected.Select(c => c.Warning).OfType<string>().Distinct());
        if (selected.Any(c => c.RequiresAdmin)) warnings += L.T(" Windows demandera une autorisation administrateur pour ses propres dossiers temporaires.");
        var summary = string.Join(", ", selected.Select(c => $"{c.Name} ({Format.Bytes(c.TotalBytes)})"));
        var (confirmed, _) = await Shell.AskAsync(new()
        {
            Title = L.Tf($"Supprimer définitivement {Format.Bytes(selected.Sum(c => c.TotalBytes))}"), IsDanger = true, ConfirmText = L.T("Supprimer"), Files = files,
            Message = L.Tf($"{summary}. Cette suppression ne peut pas être annulée. {warnings.Trim()}").Trim(),
            Consent = L.T("J'ai vérifié les éléments à supprimer.")
        });
        if (!confirmed) return;
        CleanupResult? done = null;
        await RunAsync(async () =>
        {
            IsCleaning = true;
            Shell.Working = L.T("Nettoyage en cours");
            Progress = 0;
            try
            {
                var r = done = await App.Cleanup.CleanAsync(selected, new Progress<double>(p => Progress = p));
                Shell.Notify(L.Tf($"{Format.Bytes(r.FreedBytes)} libérés, {Format.Count(r.Deleted, L.T("élément supprimé"), L.T("éléments supprimés"))}{(r.Skipped > 0 ? $", {Format.Count(r.Skipped, L.T("ignoré car utilisé"), L.T("ignorés car utilisés"))}" : "")}."), ToastKind.Success);
                if (r.Warning is { } warning) Shell.Notify(warning, ToastKind.Error);
            }
            finally { IsCleaning = false; Shell.Working = null; }
        });
        await ScanAsync();
        if (done is not { Deleted: > 0 }) return;
        Shell.CleanedAt = DateTime.Now;
        Status = L.Tf($"{Format.Bytes(done.FreedBytes)} libérés. Voici ce qui reste.");
        IsCelebrating = true;
        Sounds.Success();
    }
}

// --- Restauration --------------------------------------------------------------------------

public sealed record HistoryItem(ChangeRecord Record, IReadOnlyList<DialogLine> Values)
{
    public string DateText => Record.Date.LocalDateTime.ToString(L.T("d MMMM yyyy 'à' HH:mm"), L.Culture);
    public bool CanRestore => Record.IsReversible && Record.Status is RecordStatus.Applied or RecordStatus.Pending;
    public bool IsActive => CanRestore;
    public string StateText => Record.Status switch
    {
        RecordStatus.Restored => L.T("Restauré"),
        RecordStatus.Failed => L.T("Non appliqué"),
        RecordStatus.Pending => L.T("Interrompu, à restaurer"),
        _ => Record.IsReversible ? L.T("Actif") : L.T("Non réversible")
    };
}

public sealed partial class RestoreViewModel : PageViewModel
{
    public RestoreViewModel(AppServices app) : base(app, "restore", L.T("Historique"), "\uE81C")
    {
        Shell.SystemChanged += Load;
        if (app.Journal.WasDamaged) Warning = L.T("Le journal précédent était illisible. Une copie a été conservée dans le dossier de sauvegarde.");
    }

    [ObservableProperty] public partial IReadOnlyList<HistoryItem> Items { get; set; } = [];
    [ObservableProperty] public partial string Summary { get; set; } = "";
    /// <summary>Le même état, en une phrase simple.</summary>
    [ObservableProperty] public partial string SimpleText { get; set; } = "";
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(RestoreAllCommand))] public partial bool HasActive { get; set; }
    [ObservableProperty] public partial string? Warning { get; set; }

    public override Task OnOpenedAsync()
    {
        Load();
        return Task.CompletedTask;
    }

    private void Load()
    {
        var schemes = App.Journal.All.Any(r => r.Power is not null) ? PowerSchemes.List() : [];
        var activeScheme = schemes.FirstOrDefault(s => s.IsActive)?.Name ?? L.T("inconnu");
        Items = App.Journal.All.Select(r => new HistoryItem(r, r.Power is { } p
            ? [r.Kind == ChangeKind.PowerSchemeCreation
                ? new(L.T("Profil OptiLorz"), L.T("absent"), schemes.Any(s => s.Id == p.SchemeId) ? L.T("présent") : L.T("absent"))
                : new(L.T("Profil d'alimentation"), p.PreviousSchemeName, activeScheme)]
            : r.Task is { } t ? [new(L.T("Tâche planifiée"), t.WasEnabled ? L.T("activée") : L.T("désactivée"), t.Enabled ? L.T("activée") : L.T("désactivée"), t.Path)]
            : r.Nvidia is { } n ? [new(L.T("Alimentation GPU"), n.Previous is null ? L.T("valeur NVIDIA") : n.Previous.ToString()!, L.T("performances maximales"), n.ProfileName)]
            : r.Registry.Select(i => new DialogLine(i.Label, i.Before?.ToString() ?? L.T("absente"), App.Coordinator.DescribeCurrent(i), i.Target.Display)).ToList())).ToList();
        var n = App.Journal.Active.Count;
        HasActive = n > 0;
        Summary = n == 0 ? L.T("Aucune modification OptiLorz n'est active sur ce PC.") : Format.Count(n, L.T("modification active, annulable"), L.T("modifications actives, annulables"));
        SimpleText = n == 0 ? L.T("OptiLorz n'a rien changé sur ce PC. Il n'y a rien à annuler.")
            : L.Tf($"{Format.Count(n, L.T("changement est actif"), L.T("changements sont actifs"))}. Vos réglages d'origine sont sauvegardés, prêts à revenir.");
    }

    [RelayCommand] private Task RestoreAsync(HistoryItem item) => Shell.RestoreAsync([item.Record], L.T("Annuler cette modification"));
    [RelayCommand(CanExecute = nameof(HasActive))] private Task RestoreAllAsync() => Shell.RestoreAsync(App.Journal.Active, L.T("Tout remettre comme avant ?"));
    [RelayCommand] private void OpenWindowsRestore() => Shell.OpenSystemTool("rstrui.exe");
    [RelayCommand] private void OpenProtection() => Shell.OpenSystemTool("SystemPropertiesProtection.exe");
}

// --- Paramètres ----------------------------------------------------------------------------

public sealed record LanguageChoice(string Code, string Name)
{
    public override string ToString() => Name;
}

public sealed partial class SettingsViewModel : PageViewModel
{
    private readonly AppSettings _settings;
    private readonly bool _ready;

    public SettingsViewModel(AppServices app) : base(app, "preferences", L.T("Préférences"), "\uE713")
    {
        _settings = app.Settings.Current;
        Accent = Accents.All.FirstOrDefault(a => a.Name == _settings.Accent) ?? Accents.All[0];
        Language = Languages.First(l => l.Code == (_settings.Language ?? L.Language));
        AnimationsOn = _settings.Animations;
        PlaySounds = _settings.Sounds;
        HasCustomBackground = _settings.CustomBackground is not null;
        Notifications = _settings.Notifications;
        BackgroundDim = _settings.BackgroundDim * 100;
        try { AutoStart = app.AutoStart.IsEnabled; } catch (NotSupportedException) { }
        DesktopIcon = app.Shortcut.Exists;
        // Le raccourci peut aussi être retiré depuis la notification du premier lancement.
        app.Shortcut.Changed += () => DesktopIcon = app.Shortcut.Exists;
        _ready = true;
    }

    public IReadOnlyList<LanguageChoice> Languages { get; } = [new(L.French, "Français"), new(L.English, "English")];
    [ObservableProperty] public partial LanguageChoice Language { get; set; }

    /// <summary>Tous les textes sont lus à l'ouverture : l'application propose de se rouvrir tout de suite.</summary>
    async partial void OnLanguageChanged(LanguageChoice value)
    {
        if (!_ready || value.Code == _settings.Language) return;
        Save(() => _settings.Language = value.Code);
        if (value.Code == L.Language) return;
        // La question est posée dans la langue choisie.
        var english = value.Code == L.English;
        var (confirmed, _) = await Shell.AskAsync(new()
        {
            Title = english ? "Switch to English?" : "Passer en français ?", ConfirmText = english ? "Reopen now" : "Rouvrir maintenant", CancelText = english ? "Later" : "Plus tard",
            Message = english ? "OptiLorz closes and reopens in English. Otherwise, the change is made the next time it starts." : "OptiLorz se ferme et se rouvre en français. Sinon, le changement se fait à son prochain lancement."
        });
        if (confirmed) Program.Restart();
    }

    public IReadOnlyList<AccentTheme> AccentThemes => Accents.All;
    public static Version Version => Assembly.GetExecutingAssembly().GetName().Version ?? new(1, 0, 0);
    public string VersionText => "Version " + Version.ToString(3);
    public string DataFolder => App.Paths.Root;

    [ObservableProperty] public partial bool AutoStart { get; set; }
    [ObservableProperty] public partial bool DesktopIcon { get; set; }
    [ObservableProperty] public partial AccentTheme Accent { get; set; }
    [ObservableProperty] public partial bool AnimationsOn { get; set; }
    [ObservableProperty] public partial bool PlaySounds { get; set; }
    [ObservableProperty] public partial bool HasCustomBackground { get; set; }
    [ObservableProperty] public partial bool Notifications { get; set; }
    [ObservableProperty] public partial double BackgroundDim { get; set; }
    [ObservableProperty] public partial string UpdateMessage { get; set; } = L.T("La vérification n'a lieu que lorsque vous la demandez.");
    [ObservableProperty] public partial string? UpdateUrl { get; set; }
    [ObservableProperty] public partial string? Changelog { get; set; }
    [ObservableProperty] public partial string? InstallText { get; set; }
    [ObservableProperty] public partial bool IsDownloading { get; set; }
    [ObservableProperty] public partial double DownloadPercent { get; set; }
    private UpdateRelease? _release;
    private CancellationTokenSource? _download;

    partial void OnAutoStartChanged(bool value)
    {
        if (!_ready) return;
        try
        {
            App.AutoStart.Set(value, Environment.ProcessPath!);
            if (value) App.KeepBackgroundIcon();
            else BackgroundIcon.RequestStop();
            Shell.Notify(value ? L.T("OptiLorz se lancera avec Windows, en arrière-plan.")
                : App.Booster.IsEnabled ? L.T("C'est noté. Le Mode Jeu, lui, continue de se lancer avec Windows tant qu'il est activé.")
                : L.T("OptiLorz ne se lancera plus avec Windows."), ToastKind.Success);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { Shell.Notify(ProblemGuide.Fail(L.T("Windows a refusé ce réglage"), e)); }
    }

    partial void OnDesktopIconChanged(bool value)
    {
        if (!_ready || value == App.Shortcut.Exists) return;
        try
        {
            if (value) App.Shortcut.Create(Environment.ProcessPath!);
            else App.Shortcut.Remove();
            Save(() => _settings.ShortcutOffered = true);
            Shell.Notify(value ? L.T("OptiLorz est sur votre Bureau.") : L.T("Le raccourci est retiré du Bureau."), ToastKind.Success);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Shell.Notify(ProblemGuide.Fail(L.T("Raccourci impossible"), e));
            // Une fois ce clic terminé, l'interrupteur montre l'état réel.
            System.Windows.Application.Current.Dispatcher.BeginInvoke(() => DesktopIcon = App.Shortcut.Exists);
        }
    }

    partial void OnAccentChanged(AccentTheme value) => Save(() => { _settings.Accent = value.Name; Accents.Apply(value.Name); });
    partial void OnAnimationsOnChanged(bool value) => Save(() => { _settings.Animations = Motion.Enabled = value; Spotlight.Clear(); });
    partial void OnPlaySoundsChanged(bool value) => Save(() => { _settings.Sounds = value; Sounds.Enabled = value; });
    partial void OnNotificationsChanged(bool value) => Save(() => _settings.Notifications = value);
    partial void OnBackgroundDimChanged(double value) => Save(() => { _settings.BackgroundDim = Math.Clamp(value, 0, 85) / 100; App.NotifyBackgroundChanged(); });

    private void Save(Action change)
    {
        if (!_ready) return;
        change();
        App.Settings.Save();
    }

    [RelayCommand]
    private Task CheckUpdatesAsync() => RunAsync(async () =>
    {
        (UpdateUrl, Changelog, InstallText, _release) = (null, null, null, null);
        UpdateMessage = L.T("Vérification en cours");
        var check = await App.Updates.CheckAsync(Version);
        (UpdateMessage, UpdateUrl, _release) = (check.Message, check.PageUrl, check.Release);
        if (check.Release is not { } release) return;
        Changelog = PlainText(release.Changelog);
        InstallText = L.Tf($"Installer la version {release.Version} ({Format.Bytes(release.Size)})");
    });

    /// <summary>Le texte vient de GitHub : il est affiché tel quel, sans lien ni mise en forme active.</summary>
    private static string PlainText(string markdown)
    {
        var lines = markdown.ReplaceLineEndings("\n").Split('\n').Select(l => l.TrimEnd().TrimStart('#').Replace("**", "").Replace("`", "")).Select(l => l.StartsWith("- ", StringComparison.Ordinal) ? "•  " + l[2..] : l.TrimStart());
        var text = string.Join(Environment.NewLine, lines).Trim();
        return text.Length == 0 ? L.T("Aucune note pour cette version.") : text;
    }

    [RelayCommand]
    private async Task InstallUpdateAsync()
    {
        if (_release is not { } release || Environment.ProcessPath is not { } exe) return;
        if (!UpdateService.CanReplace(exe))
        {
            Shell.Notify(L.T("OptiLorz n'a pas le droit d'écrire dans son dossier. Déplacez OptiLorz.exe, par exemple sur le Bureau, puis réessayez."), ToastKind.Error);
            return;
        }
        var (confirmed, _) = await Shell.AskAsync(new()
        {
            Title = L.Tf($"Installer OptiLorz {release.Version}"), ConfirmText = L.T("Télécharger et installer"),
            Message = L.T("Le fichier vient de la page officielle du projet et son empreinte SHA-256 est contrôlée. OptiLorz se ferme ensuite, puis se rouvre à jour. Vos réglages et sauvegardes sont conservés, et l'ancienne version est gardée en secours."),
            Lines = [new(L.T("Version d'OptiLorz"), Version.ToString(3), release.Version.ToString(), exe)]
        });
        if (!confirmed) return;
        await RunAsync(async () =>
        {
            using var cancel = _download = new();
            (IsDownloading, DownloadPercent) = (true, 0);
            try
            {
                var (result, file) = await App.Updates.DownloadAsync(release, Version, new Progress<double>(p => DownloadPercent = p), cancel.Token);
                if (result.Success && file is not null) result = App.Updates.StartInstall(file, exe);
                else file = null;
                if (!result.Success) { Shell.Notify(result); return; }
                System.Windows.Application.Current.Shutdown();
            }
            finally { IsDownloading = false; _download = null; }
        });
    }

    [RelayCommand] private void CancelDownload() => _download?.Cancel();

    [RelayCommand]
    private void ChooseBackground()
    {
        var dialog = new OpenFileDialog { Title = L.T("Choisir une image de fond"), Filter = "Images|*.png;*.jpg;*.jpeg;*.bmp;*.webp", CheckFileExists = true };
        if (dialog.ShowDialog() != true) return;
        if (BackgroundImage.LoadCustom(dialog.FileName) is null) { Shell.Notify(L.T("Cette image est illisible. Essayez un fichier PNG ou JPEG."), ToastKind.Error); return; }
        try
        {
            // Une copie : le fond reste en place même si l'image d'origine est déplacée. L'original n'est jamais modifié.
            var name = "fond-personnel" + Path.GetExtension(dialog.FileName).ToLowerInvariant();
            var previous = App.CustomBackgroundFile;
            var target = Path.Combine(App.Paths.Root, name);
            if (!string.Equals(Path.GetFullPath(dialog.FileName), target, StringComparison.OrdinalIgnoreCase)) File.Copy(dialog.FileName, target, overwrite: true);
            if (previous is not null && !previous.Equals(target, StringComparison.OrdinalIgnoreCase)) File.Delete(previous);
            Save(() => _settings.CustomBackground = name);
            HasCustomBackground = true;
            App.NotifyBackgroundImageChanged();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Shell.Notify(ProblemGuide.Fail(L.T("Cette image n'a pas pu être copiée"), e)); }
    }

    [RelayCommand]
    private void ResetBackground()
    {
        var copy = App.CustomBackgroundFile;
        Save(() => _settings.CustomBackground = null);
        HasCustomBackground = false;
        App.NotifyBackgroundImageChanged();
        try { if (copy is not null) File.Delete(copy); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { App.Log.Warn("Ancien fond personnalisé non supprimé : " + e.Message); }
    }

    [RelayCommand]
    private void ExportLog()
    {
        var dialog = new SaveFileDialog { FileName = L.Tf($"OptiLorz-journal-{DateTime.Now:yyyy-MM-dd}"), Filter = L.T("Texte (*.txt)|*.txt|Données JSON (*.json)|*.json"), Title = L.T("Exporter le journal des opérations") };
        if (dialog.ShowDialog() != true) return;
        try
        {
            var content = dialog.FilterIndex == 2 ? JsonSerializer.Serialize(App.Journal.All, JsonStore.Options) : BuildText();
            File.WriteAllText(dialog.FileName, content, Encoding.UTF8);
            Shell.Notify(L.T("Journal exporté."), ToastKind.Success);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Shell.Notify(ProblemGuide.Fail(L.T("Export impossible"), e)); }
    }

    private string BuildText()
    {
        var sb = new StringBuilder(L.T("JOURNAL OPTILORZ")).AppendLine().AppendLine();
        foreach (var r in App.Journal.All)
        {
            sb.AppendLine($"{r.Date.LocalDateTime:dd/MM/yyyy HH:mm:ss}  {r.Title}  [{r.Status}] {r.Note}");
            foreach (var i in r.Registry) sb.AppendLine($"    {i.Target.Display} : {i.Before?.ToString() ?? L.T("absente")} -> {i.After}");
            if (r.Power is { } p) sb.AppendLine($"    {p.PreviousSchemeName} -> {p.SchemeName}");
            if (r.Task is { } t) sb.AppendLine($"    {t.Path} : {(t.WasEnabled ? L.T("activée") : L.T("désactivée"))} -> {(t.Enabled ? L.T("activée") : L.T("désactivée"))}");
            if (r.Nvidia is { } n) sb.AppendLine($"    {n.ProfileName} : {n.Previous?.ToString() ?? L.T("valeur NVIDIA")} -> {n.Value}");
        }
        return sb.AppendLine().AppendLine(L.T("JOURNAL TECHNIQUE")).AppendLine().Append(App.Log.ReadAll()).ToString();
    }

    [RelayCommand]
    private void OpenDataFolder()
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"\"{App.Paths.Root}\"") { UseShellExecute = true })?.Dispose(); }
        catch (System.ComponentModel.Win32Exception e) { Shell.Notify(ProblemGuide.Fail(L.T("Dossier non ouvert"), e)); }
    }
}
