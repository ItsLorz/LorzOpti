using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OptiLorz.App.Ui;
using OptiLorz.Models;
using OptiLorz.Services;

namespace OptiLorz.App.ViewModels;

/// <summary>Accueil : un état, un bouton, un nettoyage. L'analyse est automatique et ne modifie rien.</summary>
public sealed partial class HomeViewModel : PageViewModel
{
    private readonly TileViewModel _cpu = new("\uE950", "Processeur"), _gpu = new("\uE7F4", "Carte graphique"), _ram = new("\uE9D9", "Mémoire");
    private OneClickPlan? _plan;
    private AnalysisResult? _shown;
    private IReadOnlyList<CleanupCategory> _junk = [];
    private DateTime _junkDate;
    private bool _isOpen;

    public HomeViewModel(AppServices app) : base(app, "home", "Accueil", "\uE80F")
    {
        Live = [_cpu, _gpu, _ram];
        Shell.SystemChanged += () => { if (_isOpen && !IsBusy) _ = CheckAsync(); };
    }

    public IReadOnlyList<TileViewModel> Live { get; }

    [ObservableProperty] public partial double Gauge { get; set; }
    /// <summary>Nombre au centre de l'anneau. NaN tant que rien n'a été mesuré.</summary>
    [ObservableProperty] public partial double GaugeNumber { get; set; } = double.NaN;
    [ObservableProperty] public partial string GaugeCaption { get; set; } = "";
    [ObservableProperty] public partial string Headline { get; set; } = "Vérification de votre PC";
    [ObservableProperty] public partial string Detail { get; set; } = "Quelques secondes. Rien n'est modifié.";
    /// <summary>Vrai si l'optimisation a quelque chose à appliquer.</summary>
    [ObservableProperty] public partial bool CanImprove { get; set; } = true;
    [ObservableProperty] public partial bool IsReady { get; set; }
    /// <summary>Point qu'OptiLorz ne règle pas lui-même, mais que l'utilisateur doit connaître.</summary>
    [ObservableProperty] public partial string? Alert { get; set; }

    [ObservableProperty] public partial string JunkText { get; set; } = "Recherche en cours";
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(CleanCommand))] public partial bool HasJunk { get; set; }

    public override async Task OnOpenedAsync()
    {
        _isOpen = true;
        StartLive(1500, ShowLive);
        if (Shell.Analysis is not { } last || DateTime.Now - last.Date > TimeSpan.FromMinutes(5)) await CheckAsync();
        else if (!ReferenceEquals(last, _shown)) await RunAsync(() => ShowAsync(last));
        if (DateTime.Now - _junkDate > TimeSpan.FromMinutes(5) || Shell.CleanedAt > _junkDate) await ScanJunkAsync();
    }

    public override void OnClosed()
    {
        base.OnClosed();
        _isOpen = false;
    }

    private void ShowLive(LiveMetrics m)
    {
        _cpu.Show(m.CpuPercent);
        _gpu.Show(m.GpuPercent);
        _ram.Show(m.MemoryPercent);
    }

    // --- État du PC

    [RelayCommand]
    private Task CheckAsync() => RunAsync(async () =>
    {
        (IsReady, Headline, Detail, GaugeCaption) = (false, "Vérification de votre PC", "Quelques secondes. Rien n'est modifié.", "");
        GaugeNumber = double.NaN;
        var progress = new Progress<(double Percent, string Step)>(p => { if (!IsReady && IsBusy) Gauge = p.Percent; });
        var result = await App.Analysis.RunAsync(progress);
        Shell.Analysis = result;
        await ShowAsync(result);
    });

    private async Task ShowAsync(AnalysisResult r)
    {
        _plan = await App.OneClick.PrepareAsync(r);
        _shown = r;
        IsReady = true; // les rapports de progression tardifs ne doivent plus écrire dans l'anneau
        Gauge = r.Score.Score ?? 0;
        GaugeNumber = r.Score.Score ?? double.NaN;
        GaugeCaption = r.Score.Score is null ? "Score indisponible" : "sur 100";
        var n = _plan.Items.Count(i => i.SelectedByDefault);
        CanImprove = n > 0;
        Headline = n > 0 ? "Votre PC peut être plus rapide" : "Votre PC est optimisé";
        Detail = n > 0 ? Format.Count(n, "amélioration sûre est prête.", "améliorations sûres sont prêtes.") : "Tout est déjà en place. Vous n'avez rien à faire.";
        Alert = r.System.Security.Any(s => s.Id is "antivirus" or "firewall" && s.Enabled == false) ? "Une protection de Windows est désactivée"
            : r.System.Windows.RebootPending == true ? "Windows attend un redémarrage" : null;
    }

    // --- Optimisation

    /// <summary>Un seul clic : sauvegarde, réglages sûrs, vérification. Les réglages avancés n'en font jamais partie.</summary>
    [RelayCommand] private Task OptimizeAsync() => OpenAsync(start: true);

    /// <summary>La même optimisation, avec la liste complète à cocher avant de commencer.</summary>
    [RelayCommand] private Task ShowDetailsAsync() => OpenAsync(start: false);

    private Task OpenAsync(bool start) => RunAsync(async () =>
    {
        if (_plan is not { } plan) return;
        var flow = new OptimizeViewModel(App, plan);
        Shell.Optimize = flow;
        if (start) flow.StartCommand.Execute(null);
        OneClickResult? result;
        try { result = await flow.Closed; }
        finally { Shell.Optimize = null; }
        if (result is not { Applied: > 0 }) return;
        Shell.NotifySystemChanged();
        // Le score affiché vient de l'analyse faite juste après les réglages.
        Shell.Analysis = result.After ?? await App.Analysis.RunAsync(new Progress<(double, string)>());
        await ShowAsync(Shell.Analysis);
    });

    // --- Nettoyage

    private async Task ScanJunkAsync()
    {
        try
        {
            JunkText = "Recherche en cours";
            // Seulement ce qui est sans conséquence : ni corbeille, ni navigateurs, ni jeux, ni dossiers de Windows.
            _junk = (await App.Cleanup.ScanAsync()).Where(c => c is { SelectedByDefault: true, RequiresAdmin: false, BlockedReason: null, NeedsElevatedScan: false, IsRecycleBin: false, ItemCount: > 0 }).ToList();
            _junkDate = DateTime.Now;
            var size = _junk.Sum(c => c.TotalBytes);
            HasJunk = size >= 1L << 20;
            JunkText = HasJunk ? $"{Format.Bytes(size)} à libérer" : "Rien à nettoyer";
        }
        catch (Exception e)
        {
            App.Log.Error("Recherche des fichiers inutiles impossible", e);
            (HasJunk, JunkText) = (false, "Recherche impossible");
        }
    }

    [RelayCommand(CanExecute = nameof(HasJunk))]
    private Task CleanAsync() => RunAsync(async () =>
    {
        var chosen = _junk;
        // Une suppression ne s'annule pas : c'est la seule action de l'accueil qui demande une confirmation.
        var (confirmed, _) = await Shell.AskAsync(new()
        {
            Title = $"Libérer {Format.Bytes(chosen.Sum(c => c.TotalBytes))} ?", ConfirmText = "Nettoyer", HideDetails = true,
            Message = "Seuls des fichiers temporaires et des rapports d'erreurs seront supprimés, définitivement. Vos documents, photos, téléchargements et jeux ne sont pas concernés.",
            Files = chosen.SelectMany(c => c.Files).OrderByDescending(f => f.SizeBytes).ToList()
        });
        if (!confirmed) return;
        HasJunk = false;
        Shell.Working = JunkText = "Nettoyage en cours";
        CleanupResult done;
        try { done = await App.Cleanup.CleanAsync(chosen, new Progress<double>()); }
        finally { Shell.Working = null; }
        await ScanJunkAsync();
        if (done.Warning is { } warning) Shell.Notify(warning, ToastKind.Error);
        if (done.Deleted == 0) { Shell.Notify("Ces fichiers sont utilisés en ce moment. Réessayez plus tard."); return; }
        HasJunk = false;
        JunkText = $"{Format.Bytes(done.FreedBytes)} libérés";
        Shell.Notify($"{Format.Bytes(done.FreedBytes)} libérés.", ToastKind.Success);
        Sounds.Success();
    });
}
