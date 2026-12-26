using System.Collections.ObjectModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OptiLorz.Core;
using OptiLorz.Infrastructure;
using OptiLorz.Models;
using OptiLorz.Services;

namespace OptiLorz.App.ViewModels;

/// <summary>Composition de l'application : un seul endroit construit et relie les services.</summary>
public sealed class AppServices : IDisposable
{
    public AppServices()
    {
        Paths = new();
        Log = new(Paths.Logs);
        Settings = new(Paths, Log);
        Journal = new(Paths, Log);
        Registry = new RegistryStore();
        var broker = new ElevationBroker(Log);
        Nvidia = new NvidiaProfiles();
        Coordinator = new(Registry, broker, Journal, Settings, Log, new TaskStore(), Nvidia);
        Diagnostics = new(Log);
        Optimizations = new(Diagnostics, Registry, Log);
        Startup = new(Registry, Log);
        Apps = new(Startup, Journal, Log);
        Processes = new(Log);
        Power = new(Settings, Journal, Coordinator, Log);
        PowerStartup = new(Registry, Journal, Coordinator, Log);
        Cleanup = new(new CleanupGuard(), Journal, broker, Log);
        Analysis = new(Diagnostics, Optimizations, Startup, Cleanup, Log);
        AutoStart = new(Registry, Log);
        Updates = new(Paths, Log);
        OneClick = new(Analysis.RunAsync, Optimizations, Coordinator, Power, () => CpuDetector.Current, Log, e => Startup.PlanToggle(e, enable: false));
        Booster = new(GameBoosterHost.CreateEntry(Registry, Journal, Coordinator, Log), Log);
        GameMode = new(Optimizations.EvaluateAsync, Optimizations, Coordinator, Journal, Power, Booster, Log);
        Shell = new(this);
    }

    public AppPaths Paths { get; }
    public FileLog Log { get; }
    public SettingsService Settings { get; }
    public JournalService Journal { get; }
    public IRegistryStore Registry { get; }
    public INvidiaProfiles Nvidia { get; }
    public ChangeCoordinator Coordinator { get; }
    public DiagnosticsService Diagnostics { get; }
    public OptimizationService Optimizations { get; }
    public StartupService Startup { get; }
    public AppsService Apps { get; }
    public ProcessService Processes { get; }
    public PowerPlanService Power { get; }
    public PowerStartupService PowerStartup { get; }
    public CleanupService Cleanup { get; }
    public AnalysisService Analysis { get; }
    public AutoStartService AutoStart { get; }
    public UpdateService Updates { get; }
    public OneClickService OneClick { get; }
    public GameBoosterHost Booster { get; }
    public GameModeService GameMode { get; }
    public Shell Shell { get; }

    /// <summary>Faux lorsque la fenêtre est réduite : les mesures en direct se mettent alors en pause.</summary>
    public bool IsWindowVisible { get; set; } = true;
    public event Action? BackgroundChanged;
    public void NotifyBackgroundChanged() => BackgroundChanged?.Invoke();
    public event Action? BackgroundImageChanged;
    public void NotifyBackgroundImageChanged() => BackgroundImageChanged?.Invoke();
    /// <summary>Seul le nom est enregistré : l'image est toujours cherchée dans le dossier de données d'OptiLorz.</summary>
    public string? CustomBackgroundFile => Settings.Current.CustomBackground is { Length: > 0 } name ? System.IO.Path.Combine(Paths.Root, System.IO.Path.GetFileName(name)) : null;

    public void Dispose() => Diagnostics.Dispose();
}

public enum ToastKind { Info, Success, Error }

public sealed record Toast(string Text, ToastKind Kind);

public sealed record DialogLine(string Title, string Before, string After, string? Detail = null);

public sealed record DialogRequest
{
    public required string Title { get; init; }
    public required string Message { get; init; }
    public string ConfirmText { get; init; } = "Confirmer";
    public bool IsDanger { get; init; }
    public IReadOnlyList<DialogLine> Lines { get; init; } = [];
    public IReadOnlyList<CleanupFile> Files { get; init; } = [];
    /// <summary>Affiche une case à cocher obligatoire avant de pouvoir confirmer.</summary>
    public string? Consent { get; init; }
    public bool OfferRestorePoint { get; init; }
    public bool RequireRestorePoint { get; init; }
    /// <summary>Replie les valeurs et les fichiers derrière « Voir les détails techniques ».</summary>
    public bool HideDetails { get; init; }
}

public sealed partial class DialogViewModel : ObservableObject
{
    private readonly TaskCompletionSource<bool> _result = new();

    public DialogViewModel(DialogRequest request, bool hasRecentPoint)
    {
        Request = request;
        CanShowDetails = request.HideDetails && request.Lines.Count + request.Files.Count > 0;
        ShowDetails = !request.HideDetails;
        var wanted = request.OfferRestorePoint || request.RequireRestorePoint;
        var available = RestorePoints.IsProtectionEnabled() != false;
        ShowRestorePoint = wanted && !hasRecentPoint;
        // Coché d'office lorsque Windows le permet ; imposé pour les réglages avancés.
        CreateRestorePoint = ShowRestorePoint && (request.RequireRestorePoint || available);
        CanToggleRestorePoint = !request.RequireRestorePoint;
        RestorePointNote = wanted && hasRecentPoint ? "Un point de restauration Windows de moins de 24 heures existe déjà."
            : !wanted ? null
            : !available ? "La protection du système est désactivée sur ce PC : Windows ne peut pas créer de point. OptiLorz garde tout de même les valeurs initiales."
            : request.RequireRestorePoint ? "Obligatoire pour un réglage avancé. Windows demandera une autorisation administrateur."
            : "Recommandé. Windows demandera une autorisation administrateur. Vos valeurs initiales sont sauvegardées dans tous les cas.";
    }

    public DialogRequest Request { get; }
    public bool CanShowDetails { get; }
    public bool ShowRestorePoint { get; }
    public bool CanToggleRestorePoint { get; }
    public string? RestorePointNote { get; }
    public Task<bool> Result => _result.Task;

    [ObservableProperty] public partial bool CreateRestorePoint { get; set; }
    [ObservableProperty] public partial bool ShowDetails { get; set; }
    [RelayCommand] private void ToggleDetails() => ShowDetails = !ShowDetails;
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(ConfirmCommand))] public partial bool HasConsent { get; set; }

    private bool CanConfirm => Request.Consent is null || HasConsent;
    [RelayCommand(CanExecute = nameof(CanConfirm))] private void Confirm() => _result.TrySetResult(true);
    [RelayCommand] private void Cancel() => _result.TrySetResult(false);
}

/// <summary>Navigation, dialogues et notifications, partagés par toutes les pages.</summary>
public sealed partial class Shell(AppServices app) : ObservableObject
{
    private readonly SemaphoreSlim _dialogs = new(1, 1);

    [ObservableProperty] public partial DialogViewModel? Dialog { get; set; }
    /// <summary>Parcours « OPTIMISER MON PC » affiché par-dessus la page, ou null.</summary>
    [ObservableProperty] public partial OptimizeViewModel? Optimize { get; set; }
    [ObservableProperty] public partial AnalysisResult? Analysis { get; set; }
    /// <summary>Opération longue en cours, affichée en bas de la fenêtre. null lorsqu'il n'y en a pas.</summary>
    [ObservableProperty] public partial string? Working { get; set; }

    public async Task<OperationResult> TrackAsync(string label, Func<Task<OperationResult>> work)
    {
        Working = label;
        try { return await work(); }
        finally { Working = null; }
    }

    public const string CreatingPoint = "Windows crée un point de restauration. Cela peut prendre deux minutes.";

    public ObservableCollection<Toast> Toasts { get; } = [];
    public event Action<string>? NavigationRequested;
    /// <summary>Signale qu'un réglage a changé : les pages relisent l'état réel du PC.</summary>
    public event Action? SystemChanged;

    public void Navigate(string page) => NavigationRequested?.Invoke(page);
    public void NotifySystemChanged()
    {
        // L'analyse précédente ne décrit plus ce PC : la page affichée en refera une.
        Analysis = null;
        SystemChanged?.Invoke();
    }
    /// <summary>Dernier nettoyage effectué depuis n'importe quelle page.</summary>
    public DateTime CleanedAt { get; set; }

    public async void Notify(string text, ToastKind kind = ToastKind.Info)
    {
        // Les erreurs restent toujours visibles, même notifications coupées.
        if (string.IsNullOrWhiteSpace(text) || kind != ToastKind.Error && !app.Settings.Current.Notifications) return;
        var toast = new Toast(text, kind);
        Toasts.Add(toast);
        while (Toasts.Count > 4) Toasts.RemoveAt(0);
        await Task.Delay(kind == ToastKind.Error ? 9000 : 4500);
        Toasts.Remove(toast);
    }

    public void Notify(OperationResult result) => Notify(result.Message, result.Success ? ToastKind.Success : ToastKind.Error);

    [RelayCommand] private void Dismiss(Toast toast) => Toasts.Remove(toast);

    public async Task<(bool Confirmed, bool RestorePoint)> AskAsync(DialogRequest request)
    {
        await _dialogs.WaitAsync();
        try
        {
            var dialog = new DialogViewModel(request, app.Settings.HasRecentRestorePoint);
            Dialog = dialog;
            var confirmed = await dialog.Result;
            return (confirmed, confirmed && dialog.CreateRestorePoint);
        }
        finally
        {
            Dialog = null;
            _dialogs.Release();
        }
    }

    /// <summary>Parcours commun : changements affichés, confirmation, sauvegarde, application, compte rendu.</summary>
    public async Task<bool> ConfirmAndApplyAsync(IReadOnlyList<PlannedChange> plans, string title, string message)
    {
        if (plans.Count == 0)
        {
            Notify("Ces réglages sont déjà en place.");
            return false;
        }
        var advanced = plans.Any(p => p.Risk == RiskLevel.Advanced);
        var restarts = plans.Select(p => OptimizationCatalog.Find(p.SourceId)?.Restart ?? RestartNeed.None).DefaultIfEmpty().Max();
        var suffix = restarts switch { RestartNeed.Reboot => " Un redémarrage sera nécessaire.", RestartNeed.SignOut => " Certains effets apparaîtront à la prochaine ouverture de session.", _ => "" };
        var (confirmed, point) = await AskAsync(new()
        {
            Title = title, Message = message + suffix, ConfirmText = "Appliquer", OfferRestorePoint = true, RequireRestorePoint = advanced,
            Consent = advanced ? "J'ai lu l'impact de ces réglages avancés et je souhaite les appliquer." : null,
            Lines = plans.SelectMany(p => p.Writes.Select(w => new DialogLine(plans.Count > 1 || p.Writes.Count > 1 ? $"{p.Title} : {Labels.LowerFirst(w.Label)}" : p.Title, w.CurrentText, w.DesiredText, w.Target.Display))).ToList()
        });
        if (!confirmed) return false;
        var result = await TrackAsync((point || advanced) && !app.Settings.HasRecentRestorePoint ? CreatingPoint : "Application des réglages", () => app.Coordinator.ApplyAsync(plans, point));
        Notify(result);
        NotifySystemChanged();
        return result.Success;
    }

    public async Task RestoreAsync(IReadOnlyList<ChangeRecord> records, string title)
    {
        if (records.Count == 0) return;
        // Sans le profil, son activation au démarrage n'a plus de sens : les deux partent ensemble.
        if (records.Any(r => r.Kind == ChangeKind.PowerSchemeCreation))
            records = records.Union(app.Journal.Active.Where(r => r.SourceId == PowerStartupService.SourceId)).ToList();
        var (confirmed, _) = await AskAsync(new()
        {
            Title = title, ConfirmText = "Remettre comme avant", HideDetails = true,
            Message = "OptiLorz remet les valeurs enregistrées avant ses modifications. Le reste de Windows n'est pas touché.",
            Lines = records.SelectMany(r => r.Power is { } p
                ? [new DialogLine(r.Title, p.SchemeName, r.Kind == ChangeKind.PowerSchemeCreation ? "Profil supprimé" : p.PreviousSchemeName)]
                : r.Task is { } t ? [new DialogLine(r.Title, t.Enabled ? "Activée" : "Désactivée", t.WasEnabled ? "Activée" : "Désactivée")]
                : r.Nvidia is { } n ? [new DialogLine(r.Title, "Performances maximales", n.Previous is null ? "Valeur NVIDIA" : $"Valeur précédente ({n.Previous})")]
                : r.Registry.Select(i => new DialogLine($"{r.Title} : {Labels.LowerFirst(i.Label)}", app.Coordinator.DescribeCurrent(i), i.Before?.ToString() ?? "absente", i.Target.Display))).ToList()
        });
        if (!confirmed) return;
        Notify(await TrackAsync("Restauration des valeurs initiales", async () =>
        {
            // Le Mode Jeu s'arrête d'abord : il remet lui-même ce qu'il a changé pour une partie en cours.
            if (records.Any(r => r.SourceId == GameBoosterHost.SourceId)) await GameBoosterHost.StopAsync();
            return await app.Coordinator.RestoreAsync(records);
        }));
        NotifySystemChanged();
    }

    public const string DiscordUrl = "https://discord.gg/p2cSqDW8uQ";
    [RelayCommand] private void Go(string page) => Navigate(page);
    [RelayCommand] private void OpenDiscord() => Open(DiscordUrl);

    /// <summary>Ouvre une page des Paramètres Windows, le site du projet ou son Discord. Rien d'autre n'est accepté.</summary>
    public void Open(string uri)
    {
        if (uri != DiscordUrl && !uri.StartsWith("ms-settings:", StringComparison.Ordinal) && !uri.StartsWith("windowsdefender:", StringComparison.Ordinal) && !uri.StartsWith("https://github.com/", StringComparison.Ordinal)) return;
        try { Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true })?.Dispose(); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { Notify("Windows n'a pas pu ouvrir cette page.", ToastKind.Error); }
    }

    public void OpenSystemTool(string file, string arguments = "")
    {
        try { Process.Start(new ProcessStartInfo(System.IO.Path.Combine(Environment.SystemDirectory, file), arguments) { UseShellExecute = true })?.Dispose(); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { Notify("Windows n'a pas pu ouvrir cet outil.", ToastKind.Error); }
    }
}

public abstract partial class PageViewModel(AppServices app, string id, string title, string icon) : ObservableObject
{
    protected AppServices App { get; } = app;
    protected Shell Shell => App.Shell;
    public string Id { get; } = id;
    public string Title { get; } = title;
    public string Icon { get; } = icon;

    private CancellationTokenSource? _live;

    [ObservableProperty] public partial bool IsBusy { get; set; }

    public virtual Task OnOpenedAsync() => Task.CompletedTask;
    public virtual void OnClosed() => _live?.Cancel();

    /// <summary>Mesures en direct de la page affichée. Elles s'arrêtent dès qu'on la quitte et se mettent en pause fenêtre réduite.</summary>
    protected async void StartLive(int interval, Action<LiveMetrics> show)
    {
        _live?.Cancel();
        var token = (_live = new()).Token;
        try
        {
            var s = await App.Diagnostics.GetSnapshotAsync();
            while (!token.IsCancellationRequested)
            {
                if (App.IsWindowVisible)
                {
                    var m = await Task.Run(() => App.Diagnostics.ReadLive(s.Cpu, s.MainGpu), token);
                    if (token.IsCancellationRequested) return;
                    show(m);
                }
                await Task.Delay(interval, token);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { App.Log.Error("Mesures en direct interrompues", e); }
    }

    /// <summary>Exécute un chargement en signalant l'activité. Une erreur est journalisée et affichée, jamais fatale.</summary>
    protected async Task RunAsync(Func<Task> work)
    {
        if (IsBusy) return;
        IsBusy = true;
        try { await work(); }
        catch (Exception e)
        {
            App.Log.Error($"Page {Title}", e);
            Shell.Notify("L'opération n'a pas abouti : " + e.Message, ToastKind.Error);
        }
        finally { IsBusy = false; }
    }

    /// <summary>Nom affiché dans les listes d'onglets et lu par les lecteurs d'écran.</summary>
    public override string ToString() => Title;

    [RelayCommand] private void Open(string uri) => Shell.Open(uri);
    [RelayCommand] private void Go(string page) => Shell.Navigate(page);
}
