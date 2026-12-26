using System.Runtime.InteropServices;
using Microsoft.Win32;
using OptiLorz.Core;
using OptiLorz.Infrastructure;
using OptiLorz.Models;

namespace OptiLorz.Services;

/// <summary>Lecture réelle du matériel et de Windows. Toute information inaccessible est signalée comme telle.</summary>
public sealed class DiagnosticsService(IAppLog log) : IDisposable
{
    private readonly Lock _liveGate = new();
    private LiveCounters? _counters;
    private Task<SystemSnapshot>? _cached;
    private readonly ZoneFilter _zones = new();
    private IReadOnlyList<DiskTemperature> _disks = [];
    private long _disksAt;

    public Task<SystemSnapshot> GetSnapshotAsync(bool refresh = false)
    {
        if (_cached is null || refresh || _cached.IsFaulted) _cached = Task.Run(Read);
        return _cached;
    }

    public async Task<SystemContext> GetContextAsync()
    {
        var s = await GetSnapshotAsync();
        return new(s.Windows.Build, s.Memory.TotalBytes, s.HasBattery, s.Gpus.Count > 0 && s.Gpus.All(g => g.IsIntegrated));
    }

    /// <summary>SSD seulement : interroger un disque dur en veille pourrait le réveiller. Relevé toutes les cinq secondes au plus.</summary>
    private IReadOnlyList<DiskTemperature> ReadDiskHeat()
    {
        if (_cached is not { IsCompletedSuccessfully: true, Result: var s }) return [];
        if (_disksAt != 0 && System.Diagnostics.Stopwatch.GetElapsedTime(_disksAt) < TimeSpan.FromSeconds(5)) return _disks;
        _disksAt = System.Diagnostics.Stopwatch.GetTimestamp();
        var system = HeatSensors.DiskOf(Environment.SystemDirectory[0]);
        return _disks = s.Disks.Where(d => d.Kind is DiskKind.Ssd or DiskKind.Nvme && d.Number is not null)
            .Select(d => HeatSensors.Disk(d.Number!.Value) is { } h ? new DiskTemperature(d.Name, h.Celsius, h.Warning, d.Number == system) : null)
            .OfType<DiskTemperature>().OrderByDescending(d => d.IsSystem).ToList();
    }

    public LiveMetrics ReadLive(CpuInfo? cpu, GpuInfo? gpu)
    {
        lock (_liveGate)
        {
            _counters ??= new LiveCounters();
            var (cpuPercent, performance, gpuPercent) = _counters.Sample();
            var (total, available) = SystemNative.Memory();
            GpuReading? sensors = null;
            try { if (gpu is not null) sensors = GpuSensors.Read(gpu.Name); }
            catch (EntryPointNotFoundException) { /* Windows trop ancien pour cette mesure */ }
            var shared = HeatSensors.SharedCpu();
            var board = shared is null ? _zones.Accept(_counters.BoardTemperature()) : null;
            return new(Math.Clamp(cpuPercent ?? 0, 0, 100),
                performance is > 0 && cpu is { BaseMhz: > 0 } ? cpu.BaseMhz * performance / 100 : null,
                total, available, gpuPercent, sensors?.Temperature)
            {
                GpuMemoryUsed = sensors is { } s ? _counters.GpuMemoryUsed(s.Luid) : null,
                GpuCoreMhz = sensors?.CoreMhz, GpuMemoryMhz = sensors?.MemoryMhz, GpuFanRpm = sensors?.FanRpm,
                CpuTemperature = shared?.Celsius ?? board, CpuTemperatureSource = shared?.Source ?? (board is null ? null : L.T("capteur de la carte mère")),
                Disks = ReadDiskHeat()
            };
        }
    }

    private SystemSnapshot Read()
    {
        // Les requêtes WMI sont indépendantes : les lancer ensemble divise le temps d'attente.
        var cpu = Task.Run(() => Guard(ReadCpu, new CpuInfo(L.T("Processeur non identifié"), "", Environment.ProcessorCount, Environment.ProcessorCount, 0)));
        var gpus = Task.Run(() => Guard(ReadGpus, []));
        var memory = Task.Run(() => Guard(ReadMemory, new MemoryInfo(SystemNative.Memory().Total, null, null, 0)));
        var disks = Task.Run(() => Guard(ReadDisks, ([], new Dictionary<char, DiskKind>())));
        var windows = Task.Run(() => Guard(ReadWindows, new WindowsInfo("Windows", "", Environment.OSVersion.Version.Build, 0, L.T("64 bits"), null, null, null)));
        var security = Task.Run(() => Guard(ReadSecurity, []));
        var model = Task.Run(() => Guard(() =>
        {
            var row = Wmi.Query(Wmi.Cimv2, "SELECT Manufacturer, Model FROM Win32_ComputerSystem").FirstOrDefault();
            return row is null ? "" : $"{row.Text("Manufacturer")} {row.Text("Model")}".Trim();
        }, ""));
        Task.WaitAll(cpu, gpus, memory, disks, windows, security, model);
        return new(cpu.Result, gpus.Result, memory.Result, disks.Result.Item1, Guard(() => ReadVolumes(disks.Result.Item2), []),
            windows.Result, security.Result, Guard(SystemNative.Displays, []), SystemNative.HasBattery(), model.Result);
    }

    private T Guard<T>(Func<T> read, T fallback)
    {
        try { return read(); }
        catch (Exception e)
        {
            log.Error("Lecture du diagnostic incomplète", e);
            return fallback;
        }
    }

    private static CpuInfo ReadCpu()
    {
        var rows = Wmi.Query(Wmi.Cimv2, "SELECT Name, Manufacturer, NumberOfCores, NumberOfLogicalProcessors, MaxClockSpeed FROM Win32_Processor");
        if (rows.Count == 0) throw new InvalidOperationException(L.T("Win32_Processor est indisponible."));
        var maker = rows[0].Text("Manufacturer") switch { "GenuineIntel" => "Intel", "AuthenticAMD" => "AMD", var m => m };
        return new(CleanName(rows[0].Text("Name")), maker,
            (int)rows.Sum(r => r.Number("NumberOfCores") ?? 0), (int)rows.Sum(r => r.Number("NumberOfLogicalProcessors") ?? 0),
            (int)(rows[0].Number("MaxClockSpeed") ?? 0)) { Topology = CpuTopologyReader.Read() };
    }

    private static string CleanName(string name) =>
        string.Join(' ', name.Replace("(R)", "").Replace("(TM)", "").Replace(" CPU", "").Split(' ', StringSplitOptions.RemoveEmptyEntries));

    private static IReadOnlyList<GpuInfo> ReadGpus()
    {
        var vram = new Dictionary<string, ulong>(StringComparer.OrdinalIgnoreCase);
        using (var root = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}"))
        {
            foreach (var name in root?.GetSubKeyNames().Where(n => n.Length == 4 && n.All(char.IsDigit)) ?? [])
            {
                try
                {
                    using var key = root!.OpenSubKey(name);
                    if (key?.GetValue("DriverDesc") is string desc && key.GetValue("HardwareInformation.qwMemorySize") is long size && size > 0) vram[desc] = (ulong)size;
                }
                catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException) { }
            }
        }

        return Wmi.Query(Wmi.Cimv2, "SELECT Name, AdapterCompatibility, AdapterRAM, DriverVersion, DriverDate, PNPDeviceID FROM Win32_VideoController")
            .Where(r => r.Text("PNPDeviceID").StartsWith("PCI", StringComparison.OrdinalIgnoreCase))
            .Select(r =>
            {
                var name = r.Text("Name");
                var vendor = r.Text("AdapterCompatibility") switch { "Advanced Micro Devices, Inc." => "AMD", "Intel Corporation" => "Intel", var v => v };
                // AdapterRAM plafonne à 4 Go : il ne sert que si le pilote n'a rien publié.
                ulong? memory = vram.TryGetValue(name, out var v64) ? v64 : r.Number("AdapterRAM") is > 0 and var ram ? (ulong)ram : null;
                DateTime? date = r.Text("DriverDate") is { Length: >= 8 } d && DateTime.TryParseExact(d[..8], "yyyyMMdd", null, System.Globalization.DateTimeStyles.None, out var parsed) ? parsed : null;
                var integrated = (vendor == "Intel" && !name.Contains("Arc", StringComparison.OrdinalIgnoreCase))
                    || (vendor == "AMD" && !name.Contains("RX", StringComparison.OrdinalIgnoreCase) && !name.Contains("Pro W", StringComparison.OrdinalIgnoreCase));
                return new GpuInfo(name, vendor, memory, r.Text("DriverVersion"), date, integrated);
            }).ToList();
    }

    private static MemoryInfo ReadMemory()
    {
        var rows = Wmi.Query(Wmi.Cimv2, "SELECT Capacity, Speed, ConfiguredClockSpeed FROM Win32_PhysicalMemory");
        static int? Positive(long? v) => v is > 0 ? (int)v : null;
        return new(SystemNative.Memory().Total, Positive(rows.Min(r => r.Number("ConfiguredClockSpeed"))), Positive(rows.Min(r => r.Number("Speed"))), rows.Count)
        {
            Slots = Positive(Wmi.Query(Wmi.Cimv2, "SELECT MemoryDevices FROM Win32_PhysicalMemoryArray WHERE Use = 3").Sum(r => r.Number("MemoryDevices"))) is { } slots && slots >= rows.Count ? slots : null
        };
    }

    private static (IReadOnlyList<PhysicalDiskInfo>, Dictionary<char, DiskKind>) ReadDisks()
    {
        var kinds = new Dictionary<string, DiskKind>();
        var disks = new List<PhysicalDiskInfo>();
        foreach (var r in Wmi.Query(Wmi.Storage, "SELECT DeviceId, FriendlyName, MediaType, BusType, Size, HealthStatus FROM MSFT_PhysicalDisk"))
        {
            var bus = r.Number("BusType");
            var kind = bus == 17 ? DiskKind.Nvme : r.Number("MediaType") switch { 3 => DiskKind.Hdd, 4 => DiskKind.Ssd, _ => DiskKind.Unknown };
            kinds[r.Text("DeviceId")] = kind;
            disks.Add(new(r.Text("FriendlyName"), kind,
                bus switch { 17 => "NVMe", 11 => "SATA", 7 => "USB", 8 => "RAID", 12 => "SD", 10 => "SAS", _ => L.T("Bus non précisé") },
                (ulong)(r.Number("Size") ?? 0),
                r.Number("HealthStatus") switch { 0 => L.T("Bon état"), 1 => L.T("À surveiller"), 2 => L.T("Défaillant"), _ => L.T("État inconnu") }) { Number = int.TryParse(r.Text("DeviceId"), out var number) ? number : null });
        }
        var letters = new Dictionary<char, DiskKind>();
        foreach (var r in Wmi.Query(Wmi.Storage, "SELECT DiskNumber, DriveLetter FROM MSFT_Partition"))
            if (r.GetValueOrDefault("DriveLetter") is char letter && char.IsLetter(letter)) letters[letter] = kinds.GetValueOrDefault(r.Text("DiskNumber"));
        return (disks, letters);
    }

    private static IReadOnlyList<VolumeInfo> ReadVolumes(Dictionary<char, DiskKind> kinds)
    {
        var system = Path.GetPathRoot(Environment.SystemDirectory)!;
        var volumes = new List<VolumeInfo>();
        foreach (var drive in DriveInfo.GetDrives().Where(d => d.DriveType is DriveType.Fixed or DriveType.Removable))
        {
            try
            {
                if (!drive.IsReady || drive.TotalSize == 0) continue;
                volumes.Add(new(drive.Name.TrimEnd('\\'), drive.VolumeLabel, drive.TotalSize, drive.AvailableFreeSpace,
                    kinds.GetValueOrDefault(char.ToUpperInvariant(drive.Name[0])), drive.Name.Equals(system, StringComparison.OrdinalIgnoreCase)));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* lecteur retiré ou verrouillé */ }
        }
        return volumes;
    }

    private static WindowsInfo ReadWindows()
    {
        using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var key = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
        var build = int.TryParse(key?.GetValue("CurrentBuildNumber") as string, out var b) ? b : Environment.OSVersion.Version.Build;
        // ProductName indique encore « Windows 10 » sur Windows 11 : le numéro de build fait foi.
        var product = (key?.GetValue("ProductName") as string ?? "Windows").Replace("Windows 10", build >= 22000 ? "Windows 11" : "Windows 10");

        DateTime? check = null, install = null;
        bool? reboot = null;
        try
        {
            if (Type.GetTypeFromProgID("Microsoft.Update.AutoUpdate") is { } type && Activator.CreateInstance(type) is { } update)
            {
                dynamic results = ((dynamic)update).Results;
                check = ToLocal(results.LastSearchSuccessDate);
                install = ToLocal(results.LastInstallationSuccessDate);
                Marshal.FinalReleaseComObject(update);
            }
            using var pending = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired");
            reboot = pending is not null;
        }
        catch (Exception e) when (e is COMException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException or UnauthorizedAccessException) { }

        return new(product, key?.GetValue("DisplayVersion") as string ?? "", build, key?.GetValue("UBR") is int ubr ? ubr : 0,
            RuntimeInformation.OSArchitecture switch { Architecture.X64 => L.T("64 bits (x64)"), Architecture.Arm64 => L.T("64 bits (ARM64)"), var a => a.ToString() },
            check, install, reboot);
    }

    private static DateTime? ToLocal(object? value) =>
        value is DateTime { Year: > 2000 } d ? DateTime.SpecifyKind(d, DateTimeKind.Utc).ToLocalTime() : null;

    private static IReadOnlyList<SecurityItem> ReadSecurity()
    {
        var items = new List<SecurityItem>();

        var antivirus = Wmi.Query(Wmi.SecurityCenter, "SELECT displayName, productState FROM AntiVirusProduct");
        static bool IsOn(Dictionary<string, object?> r) => ((r.Number("productState") ?? 0) & 0x1000) != 0;
        var activeAv = antivirus.Where(IsOn).Select(r => r.Text("displayName")).Distinct().ToList();
        items.Add(new("antivirus", L.T("Antivirus en temps réel"), antivirus.Count == 0 ? null : activeAv.Count > 0,
            activeAv.Count > 0 ? string.Join(", ", activeAv) : antivirus.Count == 0 ? L.T("État non communiqué par Windows") : L.T("Aucun antivirus actif")));

        items.Add(ReadFirewall());

        using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        bool? Flag(string path, string name)
        {
            using var key = root.OpenSubKey(path);
            return key?.GetValue(name) is int v ? v != 0 : null;
        }
        items.Add(new("uac", L.T("Contrôle de compte d'utilisateur"), Flag(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System", "EnableLUA"), L.T("Demande une autorisation avant les actions sensibles")));
        items.Add(new("secureboot", L.T("Démarrage sécurisé"), Flag(@"SYSTEM\CurrentControlSet\Control\SecureBoot\State", "UEFISecureBootEnabled"), L.T("Vérifie les logiciels chargés au démarrage du PC")));

        var guard = Wmi.Query(@"\\.\root\Microsoft\Windows\DeviceGuard", "SELECT SecurityServicesRunning FROM Win32_DeviceGuard").FirstOrDefault();
        bool? hvci = guard?.GetValueOrDefault("SecurityServicesRunning") is uint[] running ? running.Contains(2u) : null;
        items.Add(new("hvci", L.T("Intégrité de la mémoire"), hvci, L.T("Protège le noyau de Windows")));
        return items;
    }

    private static SecurityItem ReadFirewall()
    {
        var name = L.T("Pare-feu");
        var thirdParty = Wmi.Query(Wmi.SecurityCenter, "SELECT displayName, productState FROM FirewallProduct")
            .Where(r => ((r.Number("productState") ?? 0) & 0x1000) != 0).Select(r => r.Text("displayName")).FirstOrDefault();
        if (thirdParty is not null) return new("firewall", name, true, thirdParty);
        try
        {
            if (Type.GetTypeFromProgID("HNetCfg.FwPolicy2") is not { } type || Activator.CreateInstance(type) is not { } policy) return new("firewall", name, null, L.T("État non vérifiable"));
            dynamic fw = policy;
            int profiles = fw.CurrentProfileTypes;
            var on = new[] { 1, 2, 4 }.Where(p => (profiles & p) != 0).All(p => (bool)fw.FirewallEnabled[p]);
            Marshal.FinalReleaseComObject(policy);
            return new("firewall", name, on, on ? L.T("Pare-feu Windows actif sur le réseau en cours") : L.T("Pare-feu Windows inactif sur le réseau en cours"));
        }
        catch (Exception e) when (e is COMException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException or UnauthorizedAccessException or InvalidCastException)
        {
            return new("firewall", name, null, L.T("État non vérifiable"));
        }
    }

    public void Dispose()
    {
        lock (_liveGate) _counters?.Dispose();
    }
}
