using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OptiLorz.App.Ui;
using OptiLorz.Core;
using OptiLorz.Infrastructure;
using OptiLorz.Models;
using OptiLorz.Services;

namespace OptiLorz.App.ViewModels;

/// <summary>Un composant : vignette de l'Accueil et ligne du panneau Températures.</summary>
public sealed partial class HeatItem(HeatPart? part, string icon, string label) : ObservableObject
{
    private double? _min, _max;
    private int _hot;

    public string Icon { get; } = icon;
    public string Label { get; } = label;
    /// <summary>La mémoire n'a pas de capteur lisible : sa vignette n'affiche que son occupation.</summary>
    public bool HasHeat => part is not null;

    [ObservableProperty] public partial string Name { get; set; } = "";
    [ObservableProperty] public partial string Value { get; set; } = "";
    [ObservableProperty] public partial string Usage { get; set; } = "";
    [ObservableProperty] public partial double? Percent { get; set; }
    [ObservableProperty] public partial HeatLevel Level { get; set; }
    [ObservableProperty] public partial string Verdict { get; set; } = "";
    [ObservableProperty] public partial string Advice { get; set; } = "";
    [ObservableProperty] public partial string Range { get; set; } = "";
    [ObservableProperty] public partial IReadOnlyList<double> History { get; set; } = [];
    [ObservableProperty] public partial bool IsReadable { get; set; }
    /// <summary>Résumé lu par les lecteurs d'écran et affiché au survol.</summary>
    [ObservableProperty] public partial string Summary { get; set; } = "";

    /// <summary>Trop chaud sur plusieurs mesures de suite : un pic isolé n'alerte pas.</summary>
    public bool IsAlarming => _hot >= 4;

    public void Show(double? celsius, double? percent, string usage, double? warning = null, bool approximate = false)
    {
        (Percent, Usage) = (percent, usage);
        if (part is { } p)
        {
            Level = Heat.Judge(p, celsius, warning);
            IsReadable = celsius is not null;
            Value = celsius is { } t ? $"{(approximate ? "≈ " : "")}{t:0} °C" : "– °C";
            (Verdict, Advice) = (Heat.Word(Level), Heat.Advice(p, Level));
            _hot = Level == HeatLevel.Hot ? _hot + 1 : 0;
            if (celsius is { } c)
            {
                (_min, _max) = (Math.Min(_min ?? c, c), Math.Max(_max ?? c, c));
                Range = L.Tf($"min. {_min:0} °C, max. {_max:0} °C");
                History = History.Append(c).TakeLast(Sparkline.Capacity).ToList();
            }
        }
        Summary = part is null ? L.Tf($"{Label} : {usage}") : IsReadable ? L.Tf($"{Label} : {Value}, température {Verdict.ToLowerInvariant()}. {usage}") : L.Tf($"{Label} : température non lisible. {usage}");
    }
}

/// <summary>Températures en direct. Aucun pilote, aucun droit administrateur : OptiLorz ne montre que ce que Windows lui laisse lire.</summary>
public sealed partial class HeatViewModel : ObservableObject
{
    private readonly AppServices _app;
    private readonly HeatItem _cpu = new(HeatPart.Cpu, "\uE950", L.T("Processeur")), _gpu = new(HeatPart.Gpu, "\uE7F4", L.T("Carte graphique")),
        _ram = new(null, "\uE9D9", L.T("Mémoire")), _disk = new(HeatPart.Disk, "\uEDA2", L.T("Disque"));
    private SystemSnapshot? _system;

    public HeatViewModel(AppServices app)
    {
        _app = app;
        Tiles = [_cpu, _gpu, _ram, _disk];
        Parts = [_cpu, _gpu, _disk];
    }

    public IReadOnlyList<HeatItem> Tiles { get; }
    public IReadOnlyList<HeatItem> Parts { get; }

    /// <summary>D'où vient la température du processeur, ou pourquoi elle manque.</summary>
    [ObservableProperty] public partial string CpuSource { get; set; } = "";
    [ObservableProperty] public partial bool CpuIsMissing { get; set; }
    [ObservableProperty] public partial string? Alert { get; set; }
    [ObservableProperty] public partial string? LastGameTitle { get; set; }
    [ObservableProperty] public partial string? LastGameText { get; set; }

    public async Task PrepareAsync()
    {
        _system ??= await _app.Diagnostics.GetSnapshotAsync();
        _cpu.Name = _system.Cpu.Name;
        _gpu.Name = _system.MainGpu?.Name ?? L.T("Non détectée");
    }

    public void Show(LiveMetrics m)
    {
        _cpu.Show(m.CpuTemperature, m.CpuPercent, L.Tf($"{m.CpuPercent:0} %"), approximate: m.CpuTemperatureSource is not ("Core Temp" or "MSI Afterburner"));
        _gpu.Show(m.GpuTemperature, m.GpuPercent, m.GpuPercent is { } g ? L.Tf($"{g:0} %") : "");
        _ram.Show(null, m.MemoryPercent, L.Tf($"{m.MemoryPercent:0} %"));
        var volume = _system?.SystemVolume;
        // Le disque de Windows d'abord ; à défaut, le premier qui répond.
        var disk = m.Disks.Count > 0 ? m.Disks[0] : null;
        _disk.Name = disk?.Name ?? L.T("Température non communiquée par ce disque");
        _disk.Show(disk?.Celsius, volume?.UsedPercent, volume is null ? "" : L.Tf($"{volume.UsedPercent:0} % plein"), disk?.Warning);
        CpuIsMissing = !_cpu.IsReadable;
        CpuSource = m.CpuTemperatureSource is { } source ? L.Tf($"Lue grâce à : {source}.") : "";
        Alert = Parts.FirstOrDefault(p => p.IsAlarming) is { } hot ? hot == _gpu ? L.Tf($"{hot.Label} trop chaude : {hot.Value}. Que faire ?") : L.Tf($"{hot.Label} trop chaud : {hot.Value}. Que faire ?") : null;
    }

    public async Task LoadLastGameAsync()
    {
        var file = _app.Paths.LastGameFile;
        var last = await Task.Run(() => LastGameStore.Read(file));
        LastGameTitle = last is null ? null : L.Tf($"Dernière partie : {last.Name}");
        LastGameText = last is null ? null : Describe(last);
    }

    private static string Describe(LastGame g)
    {
        var length = g.Length.TotalHours >= 1 ? $"{(int)g.Length.TotalHours} h {g.Length.Minutes:00}" : L.Tf($"{g.Length.TotalMinutes:0} min");
        var parts = new List<string> { $"{g.Start.LocalDateTime.ToString(L.T("d MMMM 'à' HH:mm"), L.Culture)}, {length}." };
        if (g.GpuMax is { } gpu) parts.Add(L.Tf($"Carte graphique : {gpu:0} °C au plus{(g.GpuAverage is { } average ? L.Tf($", {average:0} °C en moyenne") : "")}. {Heat.Advice(HeatPart.Gpu, Heat.Judge(HeatPart.Gpu, gpu))}"));
        if (g.CpuMax is { } cpu) parts.Add(L.Tf($"Processeur : {cpu:0} °C au plus."));
        return string.Join(" ", parts);
    }

    [RelayCommand] private void Open() => _app.Shell.Panel = this;
    [RelayCommand] private void Close() => _app.Shell.Panel = null;
}
