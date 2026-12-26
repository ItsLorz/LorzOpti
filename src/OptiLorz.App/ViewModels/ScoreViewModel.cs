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
    [ObservableProperty] public partial string Value { get; set; } = L.T("Lecture…");
    [ObservableProperty] public partial string Detail { get; set; } = "";
    [ObservableProperty] public partial double? Percent { get; set; }

    public void Show(double? percent) => (Percent, Value) = (percent, percent is { } p ? L.Tf($"{p:0} %") : "–");
}

public sealed record Recommendation(string Title, string Detail, string Page, string Action);

/// <summary>Détail du score, pour le mode avancé : matériel, critères et points à examiner.</summary>
public sealed partial class ScoreViewModel : PageViewModel
{
    private readonly TileViewModel _cpu = new("\uE950", L.T("Processeur")), _gpu = new("\uE7F4", L.T("Carte graphique")), _ram = new("\uE9D9", L.T("Mémoire RAM")),
        _disk = new("\uEDA2", L.T("Stockage")), _windows = new("\uE770", "Windows"), _power = new("\uE945", L.T("Alimentation"));
    private ulong? _vram;

    public ScoreViewModel(AppServices app) : base(app, "score", L.T("Vue d'ensemble"), "\uE9D2")
    {
        Tiles = [_cpu, _gpu, _ram, _disk, _windows, _power];
    }

    public IReadOnlyList<TileViewModel> Tiles { get; }
    public ObservableCollection<ScoreCriterion> Criteria { get; } = [];
    public ObservableCollection<Recommendation> Recommendations { get; } = [];

    [ObservableProperty] public partial double Gauge { get; set; }
    /// <summary>Nombre au centre de la jauge. NaN tant que rien n'a été mesuré.</summary>
    [ObservableProperty] public partial double GaugeNumber { get; set; } = double.NaN;
    [ObservableProperty] public partial string GaugeCaption { get; set; } = L.T("Pas encore analysé");
    [ObservableProperty] public partial string Headline { get; set; } = L.T("Prêt à examiner votre PC");
    [ObservableProperty] public partial string Summary { get; set; } = L.T("L'analyse lit votre configuration sans rien modifier.");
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
        _power.Detail = power.OptiLorz is { IsActive: true } ? L.T("Profil OptiLorz actif") : snapshot.HasBattery ? L.T("Ordinateur portable") : L.T("Profil actif");
        if (Shell.Analysis is { } last) Show(last);
        else await AnalyzeAsync();
    }

    private void ShowLive(LiveMetrics m)
    {
        _cpu.Percent = m.CpuPercent;
        _gpu.Percent = m.GpuPercent;
        var gpu = new[]
        {
            m.GpuTemperature is { } t ? $"{t:0} °C" : null,
            m.GpuMemoryUsed is { } used && _vram is { } total ? L.Tf($"{Format.Bytes(used)} sur {Format.Bytes(total)}") : null
        }.OfType<string>().ToList();
        if (gpu.Count > 0) _gpu.Detail = string.Join(", ", gpu);
        _ram.Percent = m.MemoryPercent;
        _ram.Detail = L.Tf($"{Format.Bytes(m.MemoryAvailable)} disponibles");
    }

    private void FillTiles(SystemSnapshot s)
    {
        _cpu.Value = s.Cpu.Name;
        _cpu.Detail = L.Tf($"{s.Cpu.Cores} cœurs, {s.Cpu.Threads} threads");
        _vram = s.MainGpu?.VramBytes;
        _gpu.Value = s.MainGpu?.Name ?? L.T("Non détectée");
        _gpu.Detail = s.MainGpu?.VramBytes is { } v ? L.Tf($"{Format.Bytes(v)} de mémoire vidéo") : L.T("Mémoire vidéo non communiquée");
        _ram.Value = Format.Bytes(s.Memory.TotalBytes);
        if (s.SystemVolume is { } disk)
        {
            _disk.Value = L.Tf($"{Format.Bytes(disk.FreeBytes)} libres");
            _disk.Detail = L.Tf($"{disk.Letter} sur {Format.Bytes(disk.TotalBytes)}{(disk.Kind == DiskKind.Unknown ? "" : $", {Labels.Disk(disk.Kind)}")}");
            _disk.Percent = disk.UsedPercent;
        }
        else _disk.Value = L.T("Non détecté");
        _windows.Value = s.Windows.Product;
        _windows.Detail = $"Version {s.Windows.DisplayVersion}, build {s.Windows.Build}";
    }

    [RelayCommand]
    private Task AnalyzeAsync() => RunAsync(async () => Show(await MeasureAsync()));

    private async Task<AnalysisResult> MeasureAsync()
    {
        GaugeCaption = L.T("Analyse en cours");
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

    private void Show(AnalysisResult r)
    {
        IsBusy = false; // les rapports de progression tardifs ne doivent plus écrire dans la jauge
        Gauge = r.Score.Score ?? 0;
        GaugeNumber = r.Score.Score ?? double.NaN;
        GaugeCaption = L.T("Score de configuration");
        Headline = r.Score.Score switch { null => L.T("Mesures insuffisantes"), >= 85 => L.T("Excellente configuration"), >= 65 => L.T("Bonne configuration"), >= 45 => L.T("Configuration à améliorer"), _ => L.T("Attention requise") };
        Criteria.Clear();
        foreach (var c in r.Score.Criteria) Criteria.Add(c);
        Recommendations.Clear();
        foreach (var item in Recommend(r)) Recommendations.Add(item);
        Level = r.OptimizationLevel;
        LevelText = L.Tf($"{r.OptimizationLevel} %");
        RecommendationText = Recommendations.Count.ToString();
        Summary = Recommendations.Count == 0 ? L.Tf($"Rien à corriger. Analyse de {r.Date:HH:mm}.") : L.Tf($"{Format.Count(Recommendations.Count, L.T("point à examiner"), L.T("points à examiner"))}. Analyse de {r.Date:HH:mm}.");
        HasResult = true;
    }

    private static IEnumerable<Recommendation> Recommend(AnalysisResult r)
    {
        foreach (var o in r.Optimizations.Where(o => o.IsRecommended))
            yield return new(o.Definition.Name, o.Definition.Benefit, o.Definition.IsGaming ? "gaming" : "optimization", L.T("Voir le réglage"));
        if (r.System.Security.Any(s => s.Id is "antivirus" or "firewall" && s.Enabled == false))
            yield return new(L.T("Une protection Windows est inactive"), L.T("Réactivez-la dans Sécurité Windows avant toute autre optimisation."), "diagnostic", L.T("Voir le diagnostic"));
        var startup = r.Startup.Count(s => s.IsEnabled);
        if (startup > 5) yield return new(L.Tf($"{startup} programmes se lancent avec Windows"), L.T("En réduire le nombre raccourcit l'ouverture de session et libère de la mémoire."), "optimization", L.T("Choisir lesquels garder"));
        if (r.System.SystemVolume is { FreePercent: < 20 } v) yield return new(L.Tf($"Il reste {v.FreePercent:0} % d'espace sur {v.Letter}"), L.T("Windows et les SSD fonctionnent mieux avec au moins 20 % d'espace libre."), "cleanup", L.T("Libérer de l'espace"));
        if (r.TempBytes > 1L << 30) yield return new(L.Tf($"{Format.Bytes(r.TempBytes)} de fichiers temporaires anciens"), L.T("Inutilisés depuis plus de 24 heures."), "cleanup", L.T("Voir les fichiers"));
        if (r.System.Displays.FirstOrDefault(d => d.IsPrimary) is { } d && d.CurrentHz < d.MaxHz - 1)
            yield return new(L.Tf($"Votre écran tourne à {d.CurrentHz} Hz au lieu de {d.MaxHz} Hz"), L.T("Augmenter la fréquence rend l'image plus fluide sans dépense."), "gaming", L.T("Corriger l'affichage"));
        if (r.System.Windows.RebootPending == true) yield return new(L.T("Windows attend un redémarrage"), L.T("Des mises à jour installées ne sont pas encore actives."), "diagnostic", L.T("Voir le diagnostic"));
    }
}

public static class Labels
{
    /// <summary>Minuscule au premier mot seulement : « Windows » et « GPU » gardent leurs majuscules.</summary>
    public static string LowerFirst(string text) => text.Length > 1 && char.IsLower(text[1]) ? char.ToLowerInvariant(text[0]) + text[1..] : text;

    public static string Disk(DiskKind kind) => kind switch { DiskKind.Nvme => L.T("SSD NVMe"), DiskKind.Ssd => "SSD", DiskKind.Hdd => L.T("disque dur"), _ => L.T("type non détecté") };
}
