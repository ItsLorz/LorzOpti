using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OptiLorz.App.Ui;
using OptiLorz.Models;
using OptiLorz.Services;

namespace OptiLorz.App.ViewModels;

public sealed record InfoRow(string Label, string Value);

public sealed partial class HardwareCard(string icon, string title) : ObservableObject
{
    private readonly List<double> _history = [];
    public string Icon { get; } = icon;
    public string Title { get; } = title;
    [ObservableProperty] public partial string Name { get; set; } = L.T("Lecture…");
    [ObservableProperty] public partial string UsageText { get; set; } = "–";
    [ObservableProperty] public partial string LiveText { get; set; } = "";
    [ObservableProperty] public partial IReadOnlyList<double> History { get; set; } = [];
    [ObservableProperty] public partial IReadOnlyList<InfoRow> Rows { get; set; } = [];

    public void Push(double? percent, string live)
    {
        LiveText = live;
        UsageText = percent is { } p ? L.Tf($"{p:0} %") : L.T("Non mesurable");
        if (percent is null) return;
        _history.Add(percent.Value);
        if (_history.Count > Sparkline.Capacity) _history.RemoveAt(0);
        History = [.. _history];
    }
}

public sealed record StatusRow(string Name, string Detail, string State, bool IsGood, bool IsUnknown);

public sealed partial class DiagnosticViewModel(AppServices app) : PageViewModel(app, "diagnostic", L.T("Diagnostic"), "\uE9D9")
{
    public HardwareCard Cpu { get; } = new("\uE950", L.T("Processeur"));
    public HardwareCard Gpu { get; } = new("\uE7F4", L.T("Carte graphique"));
    public HardwareCard Ram { get; } = new("\uE9D9", L.T("Mémoire RAM"));
    public ObservableCollection<VolumeInfo> Volumes { get; } = [];
    public ObservableCollection<InfoRow> Disks { get; } = [];
    public ObservableCollection<InfoRow> Windows { get; } = [];
    public ObservableCollection<InfoRow> Displays { get; } = [];
    public ObservableCollection<StatusRow> Security { get; } = [];
    [ObservableProperty] public partial string Machine { get; set; } = "";

    public override async Task OnOpenedAsync()
    {
        if (Volumes.Count == 0) await LoadAsync(false);
        StartLive(1000, ShowLive);
    }

    [RelayCommand] private Task RefreshAsync() => LoadAsync(true);

    private Task LoadAsync(bool refresh) => RunAsync(async () =>
    {
        var s = await App.Diagnostics.GetSnapshotAsync(refresh);
        var unknown = L.T("Non communiqué");
        Machine = s.MachineModel;

        Cpu.Name = s.Cpu.Name;
        var t = s.Cpu.Topology;
        Cpu.Rows = [new(L.T("Famille"), CpuDetector.Current.Label), new(L.T("Cœurs"), t.IsHybrid ? L.Tf($"{s.Cpu.Cores} ({t.PerformanceCores} performance, {t.EfficientCores} efficacité)") : s.Cpu.Cores.ToString()), new("Threads", s.Cpu.Threads.ToString()), new(L.T("Fréquence de base"), s.Cpu.BaseMhz > 0 ? Ghz(s.Cpu.BaseMhz) : unknown),
            new(L.T("Cache L3"), t.L3Bytes.Count > 0 ? string.Join(" + ", t.L3Bytes.Select(b => Format.Bytes(b))) : unknown)];

        var gpu = s.MainGpu;
        Gpu.Name = gpu?.Name ?? L.T("Aucune carte détectée");
        var rows = new List<InfoRow>
        {
            new(L.T("Fabricant"), gpu?.Vendor ?? unknown), new(L.T("Mémoire vidéo"), gpu?.VramBytes is { } v ? Format.Bytes(v) : unknown),
            new(L.T("Pilote"), gpu is null ? unknown : gpu.DriverVersion), new(L.T("Date du pilote"), gpu?.DriverDate?.ToString("d MMMM yyyy", L.Culture) ?? unknown)
        };
        rows.AddRange(s.Gpus.Where(g => g != gpu).Select(g => new InfoRow(L.T("Autre carte"), g.Name)));
        Gpu.Rows = rows;

        Ram.Name = L.Tf($"{Format.Bytes(s.Memory.TotalBytes)} installés");
        Ram.Rows =
        [
            new(L.T("Barrettes"), s.Memory.Modules > 0 ? s.Memory.Modules + (s.Memory.Slots is { } slots && slots >= s.Memory.Modules ? L.Tf($" sur {slots} emplacements") : "") : unknown), new(L.T("Fréquence utilisée"), s.Memory.ConfiguredMhz is { } c ? $"{c} MT/s" : unknown),
            new(L.T("Fréquence annoncée"), s.Memory.RatedMhz is { } r ? $"{r} MT/s" : unknown)
        ];

        Replace(Volumes, s.Volumes);
        Replace(Disks, s.Disks.Select(d => new InfoRow(d.Name, $"{Labels.Disk(d.Kind)}, {Format.Bytes(d.SizeBytes)}, {d.Health.ToLowerInvariant()}")));
        Replace(Displays, s.Displays.Select(d => new InfoRow(d.IsPrimary ? L.T("Écran principal") : L.T("Écran secondaire"), $"{d.Width} × {d.Height}, {d.CurrentHz} Hz{(d.MaxHz > d.CurrentHz + 1 ? L.Tf($" ({d.MaxHz} Hz possibles)") : "")}")));
        var w = s.Windows;
        Replace(Windows,
        [
            new(L.T("Édition"), w.Product), new("Version", w.DisplayVersion.Length > 0 ? w.DisplayVersion : unknown), new("Build", w.Revision > 0 ? $"{w.Build}.{w.Revision}" : w.Build.ToString()), new("Architecture", w.Architecture),
            new(L.T("Dernière recherche de mises à jour"), Date(w.LastUpdateCheck)), new(L.T("Dernière mise à jour installée"), Date(w.LastUpdateInstall)),
            new(L.T("Redémarrage en attente"), w.RebootPending switch { true => L.T("Oui"), false => L.T("Non"), _ => L.T("Non vérifiable") })
        ]);
        Replace(Security, s.Security.Select(i => new StatusRow(i.Name, i.Detail, i.Enabled switch { true => L.T("Actif"), false => L.T("Inactif"), _ => L.T("Non vérifiable") }, i.Enabled == true, i.Enabled is null)));
    });

    private void ShowLive(LiveMetrics m)
    {
        Cpu.Push(m.CpuPercent, m.CpuMhz is { } mhz ? L.Tf($"{Ghz(mhz)} en ce moment") : L.T("Fréquence actuelle non mesurable"));
        Gpu.Push(m.GpuPercent, GpuText(m));
        Ram.Push(m.MemoryPercent, L.Tf($"{Format.Bytes(m.MemoryUsed)} utilisés, {Format.Bytes(m.MemoryAvailable)} disponibles"));
    }

    private static string GpuText(LiveMetrics m)
    {
        var parts = new[] { m.GpuTemperature is { } t ? $"{t:0} °C" : null, m.GpuCoreMhz is { } c ? $"{c:0} MHz" : null, m.GpuMemoryUsed is { } v ? L.Tf($"{Format.Bytes(v)} de VRAM utilisés") : null }.OfType<string>().ToList();
        return parts.Count == 0 ? L.T("Température non communiquée") : string.Join(", ", parts);
    }

    private static string Ghz(double mhz) => string.Create(L.Culture, $"{mhz / 1000:0.0} GHz");
    private static string Date(DateTime? d) => d?.ToString(L.T("d MMMM yyyy 'à' HH:mm"), L.Culture) ?? L.T("Non vérifiable");

    private static void Replace<T>(ObservableCollection<T> target, IEnumerable<T> items)
    {
        target.Clear();
        foreach (var i in items) target.Add(i);
    }
}
