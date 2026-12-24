using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OptiLorz.App.Ui;
using OptiLorz.Core;
using OptiLorz.Models;
using OptiLorz.Services;

namespace OptiLorz.App.ViewModels;

public sealed partial class TileViewModel(string icon, string label) : ObservableObject
{
    public string Icon { get; } = icon;
    public string Label { get; } = label;
    [ObservableProperty] public partial string Value { get; set; } = "Lecture…";
    [ObservableProperty] public partial string Detail { get; set; } = "";
    [ObservableProperty] public partial double? Percent { get; set; }
}

public sealed record Recommendation(string Title, string Detail, string Page, string Action);

public sealed partial class HomeViewModel : PageViewModel
{
    private readonly TileViewModel _cpu = new("\uE950", "Processeur"), _gpu = new("\uE7F4", "Carte graphique"), _ram = new("\uE9D9", "Mémoire RAM"),
        _disk = new("\uEDA2", "Stockage"), _windows = new("\uE770", "Windows"), _power = new("\uE945", "Alimentation");
    private ulong? _vram;

    public HomeViewModel(AppServices app) : base(app, "home", "Accueil", "\uE80F")
    {
        LeftTiles = [_cpu, _gpu, _ram];
        RightTiles = [_disk, _windows, _power];
        Shell.SystemChanged += async () => { if (Shell.Analysis is not null && !IsBusy) await AnalyzeAsync(); };
    }

    public IReadOnlyList<TileViewModel> LeftTiles { get; }
    public IReadOnlyList<TileViewModel> RightTiles { get; }
    public ObservableCollection<ScoreCriterion> Criteria { get; } = [];
    public ObservableCollection<Recommendation> Recommendations { get; } = [];

    [ObservableProperty] public partial double Gauge { get; set; }
    /// <summary>Nombre au centre de la jauge. NaN tant que rien n'a été mesuré.</summary>
    [ObservableProperty] public partial double GaugeNumber { get; set; } = double.NaN;
    [ObservableProperty] public partial string GaugeCaption { get; set; } = "Pas encore analysé";
    [ObservableProperty] public partial string Headline { get; set; } = "Prêt à examiner votre PC";
    [ObservableProperty] public partial string Summary { get; set; } = "L'analyse lit votre configuration sans rien modifier.";
    [ObservableProperty] public partial bool HasResult { get; set; }
    [ObservableProperty] public partial string LevelText { get; set; } = "–";
    [ObservableProperty] public partial double Level { get; set; }
    [ObservableProperty] public partial string RecommendationText { get; set; } = "–";

    public override async Task OnOpenedAsync()
    {
        StartLive(1500, ShowLive);
        var snapshot = await App.Diagnostics.GetSnapshotAsync();
        FillTiles(snapshot);
        var power = await App.Power.GetStateAsync();
        _power.Value = power.Active.Name;
        _power.Detail = power.OptiLorz is { IsActive: true } ? "Profil OptiLorz actif" : snapshot.HasBattery ? "Ordinateur portable" : "Profil actif";
    }

    private void ShowLive(LiveMetrics m)
    {
        _cpu.Percent = m.CpuPercent;
        _gpu.Percent = m.GpuPercent;
        var gpu = new[]
        {
            m.GpuTemperature is { } t ? $"{t:0} °C" : null,
            m.GpuMemoryUsed is { } used && _vram is { } total ? $"{Format.Bytes(used)} sur {Format.Bytes(total)}" : null
        }.OfType<string>().ToList();
        if (gpu.Count > 0) _gpu.Detail = string.Join(", ", gpu);
        _ram.Percent = m.MemoryPercent;
        _ram.Detail = $"{Format.Bytes(m.MemoryAvailable)} disponibles";
    }

    private void FillTiles(SystemSnapshot s)
    {
        _cpu.Value = s.Cpu.Name;
        _cpu.Detail = $"{s.Cpu.Cores} cœurs, {s.Cpu.Threads} threads";
        _vram = s.MainGpu?.VramBytes;
        _gpu.Value = s.MainGpu?.Name ?? "Non détectée";
        _gpu.Detail = s.MainGpu?.VramBytes is { } v ? $"{Format.Bytes(v)} de mémoire vidéo" : "Mémoire vidéo non communiquée";
        _ram.Value = Format.Bytes(s.Memory.TotalBytes);
        if (s.SystemVolume is { } disk)
        {
            _disk.Value = $"{Format.Bytes(disk.FreeBytes)} libres";
            _disk.Detail = $"{disk.Letter} sur {Format.Bytes(disk.TotalBytes)}{(disk.Kind == DiskKind.Unknown ? "" : $", {Labels.Disk(disk.Kind)}")}";
            _disk.Percent = disk.UsedPercent;
        }
        else _disk.Value = "Non détecté";
        _windows.Value = s.Windows.Product;
        _windows.Detail = $"Version {s.Windows.DisplayVersion}, build {s.Windows.Build}";
    }

    [RelayCommand]
    private Task AnalyzeAsync() => RunAsync(async () => Show(await MeasureAsync()));

    private async Task<AnalysisResult> MeasureAsync()
    {
        GaugeCaption = "Analyse en cours";
        var progress = new Progress<(double Percent, string Step)>(p =>
        {
            if (!IsBusy) return;
            Gauge = p.Percent;
            GaugeNumber = p.Percent;
            Headline = p.Step;
        });
        var result = await App.Analysis.RunAsync(progress);
        await Task.Delay(Motion.IsActive ? 350 : 0);
        Shell.Analysis = result;
        FillTiles(result.System);
        return result;
    }

    /// <summary>Analyse, liste à cocher, puis application : rien ne change avant la validation de cette liste.</summary>
    [RelayCommand]
    private Task OptimizeAsync() => RunAsync(async () =>
    {
        // Une analyse très récente suffit ; au-delà, l'état du PC a pu changer.
        var recent = Shell.Analysis is { } last && DateTime.Now - last.Date < TimeSpan.FromMinutes(2) ? last : null;
        var analysis = recent ?? await MeasureAsync();
        var plan = await App.OneClick.PrepareAsync(analysis);
        Show(analysis);
        IsBusy = true;
        var flow = new OptimizeViewModel(App, plan);
        Shell.Optimize = flow;
        OneClickResult? result;
        try { result = await flow.Closed; }
        finally { Shell.Optimize = null; }
        if (result is not { Applied: > 0 }) return;
        // Les autres pages relisent leur état ; celle-ci affiche l'analyse qui vient d'être faite.
        if (result.After is { } after) Shell.Analysis = after;
        Shell.NotifySystemChanged();
        var power = await App.Power.GetStateAsync();
        _power.Value = power.Active.Name;
        _power.Detail = power.OptiLorz is { IsActive: true } ? "Profil OptiLorz actif" : "Profil actif";
        if (result.After is { } fresh) Show(fresh);
    });

    private void Show(AnalysisResult r)
    {
        IsBusy = false; // les rapports de progression tardifs ne doivent plus écrire dans la jauge
        Gauge = r.Score.Score ?? 0;
        GaugeNumber = r.Score.Score ?? double.NaN;
        GaugeCaption = "Score de configuration";
        Headline = r.Score.Score switch { null => "Mesures insuffisantes", >= 85 => "Excellente configuration", >= 65 => "Bonne configuration", >= 45 => "Configuration à améliorer", _ => "Attention requise" };
        Criteria.Clear();
        foreach (var c in r.Score.Criteria) Criteria.Add(c);
        Recommendations.Clear();
        foreach (var item in Recommend(r)) Recommendations.Add(item);
        Level = r.OptimizationLevel;
        LevelText = $"{r.OptimizationLevel} %";
        RecommendationText = Recommendations.Count.ToString();
        Summary = Recommendations.Count == 0 ? $"Rien à corriger. Analyse de {r.Date:HH:mm}." : $"{Format.Count(Recommendations.Count, "point à examiner", "points à examiner")}. Analyse de {r.Date:HH:mm}.";
        HasResult = true;
    }

    private static IEnumerable<Recommendation> Recommend(AnalysisResult r)
    {
        foreach (var o in r.Optimizations.Where(o => o.IsRecommended))
            yield return new(o.Definition.Name, o.Definition.Benefit, o.Definition.IsGaming ? "gaming" : "optimization", "Voir le réglage");
        if (r.System.Security.Any(s => s.Id is "antivirus" or "firewall" && s.Enabled == false))
            yield return new("Une protection Windows est inactive", "Réactivez-la dans Sécurité Windows avant toute autre optimisation.", "diagnostic", "Voir le diagnostic");
        var startup = r.Startup.Count(s => s.IsEnabled);
        if (startup > 5) yield return new($"{startup} programmes se lancent avec Windows", "En réduire le nombre raccourcit l'ouverture de session et libère de la mémoire.", "optimization", "Choisir lesquels garder");
        if (r.System.SystemVolume is { FreePercent: < 20 } v) yield return new($"Il reste {v.FreePercent:0} % d'espace sur {v.Letter}", "Windows et les SSD fonctionnent mieux avec au moins 20 % d'espace libre.", "cleanup", "Libérer de l'espace");
        if (r.TempBytes > 1L << 30) yield return new($"{Format.Bytes(r.TempBytes)} de fichiers temporaires anciens", "Inutilisés depuis plus de 24 heures.", "cleanup", "Voir les fichiers");
        if (r.System.Displays.FirstOrDefault(d => d.IsPrimary) is { } d && d.CurrentHz < d.MaxHz - 1)
            yield return new($"Votre écran tourne à {d.CurrentHz} Hz au lieu de {d.MaxHz} Hz", "Augmenter la fréquence rend l'image plus fluide sans dépense.", "gaming", "Corriger l'affichage");
        if (r.System.Windows.RebootPending == true) yield return new("Windows attend un redémarrage", "Des mises à jour installées ne sont pas encore actives.", "diagnostic", "Voir le diagnostic");
    }
}

public static class Labels
{
    /// <summary>Minuscule au premier mot seulement : « Windows » et « GPU » gardent leurs majuscules.</summary>
    public static string LowerFirst(string text) => text.Length > 1 && char.IsLower(text[1]) ? char.ToLowerInvariant(text[0]) + text[1..] : text;

    public static string Disk(DiskKind kind) => kind switch { DiskKind.Nvme => "SSD NVMe", DiskKind.Ssd => "SSD", DiskKind.Hdd => "disque dur", _ => "type non détecté" };
}
