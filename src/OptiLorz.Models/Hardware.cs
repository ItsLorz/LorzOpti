namespace OptiLorz.Models;

public enum DiskKind { Unknown, Hdd, Ssd, Nvme }

public sealed record CpuInfo(string Name, string Manufacturer, int Cores, int Threads, int BaseMhz)
{
    public CpuTopology Topology { get; init; } = CpuTopology.Unknown;
}

/// <param name="PerformanceCores">Cœurs de la classe la plus rapide ; tous les cœurs si le processeur n'est pas hybride.</param>
/// <param name="L3Bytes">Taille de chaque cache L3 : un par bloc de cœurs sur AMD Ryzen.</param>
public sealed record CpuTopology(int PerformanceCores, int EfficientCores, IReadOnlyList<long> L3Bytes)
{
    public static readonly CpuTopology Unknown = new(0, 0, []);
    public bool IsHybrid => EfficientCores > 0;
}

public sealed record GpuInfo(string Name, string Vendor, ulong? VramBytes, string DriverVersion, DateTime? DriverDate, bool IsIntegrated);

public sealed record MemoryInfo(ulong TotalBytes, int? ConfiguredMhz, int? RatedMhz, int Modules)
{
    /// <summary>Emplacements de la carte mère, si le fabricant les déclare.</summary>
    public int? Slots { get; init; }
}

public sealed record PhysicalDiskInfo(string Name, DiskKind Kind, string Bus, ulong SizeBytes, string Health)
{
    public int? Number { get; init; }
}

/// <param name="Warning">Limite annoncée par le disque lui-même.</param>
public sealed record DiskTemperature(string Name, double Celsius, double? Warning, bool IsSystem);

public sealed record VolumeInfo(string Letter, string Label, long TotalBytes, long FreeBytes, DiskKind Kind, bool IsSystem)
{
    public long UsedBytes => TotalBytes - FreeBytes;
    public double FreePercent => TotalBytes > 0 ? FreeBytes * 100.0 / TotalBytes : 0;
    public double UsedPercent => TotalBytes > 0 ? UsedBytes * 100.0 / TotalBytes : 0;
}

public sealed record WindowsInfo(
    string Product, string DisplayVersion, int Build, int Revision, string Architecture,
    DateTime? LastUpdateCheck, DateTime? LastUpdateInstall, bool? RebootPending);

/// <summary>État d'une protection Windows. Enabled = null signifie « non vérifiable ».</summary>
public sealed record SecurityItem(string Id, string Name, bool? Enabled, string Detail);

public sealed record DisplayInfo(string Name, int Width, int Height, int CurrentHz, int MaxHz, bool IsPrimary);

public sealed record PowerSchemeInfo(Guid Id, string Name, bool IsActive);

public sealed record SystemSnapshot(
    CpuInfo Cpu,
    IReadOnlyList<GpuInfo> Gpus,
    MemoryInfo Memory,
    IReadOnlyList<PhysicalDiskInfo> Disks,
    IReadOnlyList<VolumeInfo> Volumes,
    WindowsInfo Windows,
    IReadOnlyList<SecurityItem> Security,
    IReadOnlyList<DisplayInfo> Displays,
    bool HasBattery,
    string MachineModel)
{
    public GpuInfo? MainGpu => Gpus.OrderBy(g => g.IsIntegrated).ThenByDescending(g => g.VramBytes ?? 0).FirstOrDefault();
    public VolumeInfo? SystemVolume => Volumes.FirstOrDefault(v => v.IsSystem);
}

public sealed record LiveMetrics(
    double CpuPercent, double? CpuMhz,
    ulong MemoryTotal, ulong MemoryAvailable,
    double? GpuPercent, double? GpuTemperature)
{
    public ulong? GpuMemoryUsed { get; init; }
    public double? GpuCoreMhz { get; init; }
    public double? GpuMemoryMhz { get; init; }
    public int? GpuFanRpm { get; init; }
    public double? CpuTemperature { get; init; }
    /// <summary>D'où vient la température du processeur : un logiciel ouvert, ou la carte mère.</summary>
    public string? CpuTemperatureSource { get; init; }
    public IReadOnlyList<DiskTemperature> Disks { get; init; } = [];
    public ulong MemoryUsed => MemoryTotal - MemoryAvailable;
    public double MemoryPercent => MemoryTotal > 0 ? MemoryUsed * 100.0 / MemoryTotal : 0;
}

public sealed record ProcessUsage(
    string Name, string Description, int InstanceCount, double? CpuPercent, long WorkingSetBytes,
    string Category, string? Advice, bool CanRequestClose);
