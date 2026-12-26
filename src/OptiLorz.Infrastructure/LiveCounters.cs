using System.Runtime.InteropServices;

namespace OptiLorz.Infrastructure;

/// <summary>
/// Compteurs de performances Windows (PDH), interrogés par leur nom anglais pour fonctionner quelle que soit la langue.
/// Un compteur absent renvoie null au lieu d'une valeur inventée.
/// </summary>
public sealed unsafe partial class LiveCounters : IDisposable
{
    private const uint FormatDouble = 0x200, NoCap100 = 0x8000, MoreData = 0x800007D2;

    [StructLayout(LayoutKind.Explicit, Size = 16)]
    private struct CounterValue { [FieldOffset(0)] public uint Status; [FieldOffset(8)] public double Value; }

    [StructLayout(LayoutKind.Sequential)]
    private struct CounterItem { public char* Name; public CounterValue Value; }

    private nint _query;
    private readonly nint _cpu, _cpuPerformance, _gpu, _gpuMemory, _zones;

    public LiveCounters()
    {
        if (PdhOpenQuery(0, 0, out _query) != 0) { _query = 0; return; }
        _cpu = Add(@"\Processor Information(_Total)\% Processor Time");
        _cpuPerformance = Add(@"\Processor Information(_Total)\% Processor Performance");
        _gpu = Add(@"\GPU Engine(*)\Utilization Percentage");
        _gpuMemory = Add(@"\GPU Adapter Memory(*)\Dedicated Usage");
        _zones = Add(@"\Thermal Zone Information(*)\High Precision Temperature");
        _ = PdhCollectQueryData(_query);
    }

    /// <summary>Capteur le plus chaud de la carte mère, en °C, tel que le constructeur le déclare à Windows. Parfois figé ou absent.</summary>
    public double? BoardTemperature() => ReadAll(_zones) is { Count: > 0 } zones ? zones.Max(z => z.Value) / 10 - 273.15 : null;

    /// <summary>Mémoire vidéo dédiée utilisée par la carte désignée, relevée au dernier appel de <see cref="Sample"/>.</summary>
    public ulong? GpuMemoryUsed(string luid)
    {
        double? sum = null;
        foreach (var (name, value) in ReadAll(_gpuMemory))
            if (name.StartsWith(luid, StringComparison.OrdinalIgnoreCase)) sum = (sum ?? 0) + value;
        return sum is >= 0 ? (ulong)sum : null;
    }

    public (double? Cpu, double? CpuPerformance, double? Gpu) Sample()
    {
        if (_query == 0 || PdhCollectQueryData(_query) != 0) return default;
        return (Read(_cpu, 0), Read(_cpuPerformance, NoCap100), ReadGpu());
    }

    private nint Add(string path) => PdhAddEnglishCounter(_query, path, 0, out var counter) == 0 ? counter : 0;

    private static double? Read(nint counter, uint flags)
    {
        if (counter == 0) return null;
        return PdhGetFormattedCounterValue(counter, FormatDouble | flags, out _, out var value) == 0 && value.Status <= 1 ? value.Value : null;
    }

    /// <summary>Comme le Gestionnaire des tâches : somme par moteur GPU, puis moteur le plus chargé.</summary>
    private double? ReadGpu()
    {
        var engines = new Dictionary<string, double>();
        foreach (var (name, value) in ReadAll(_gpu))
        {
            var luid = name.IndexOf("luid_", StringComparison.Ordinal);
            if (luid < 0) continue;
            var engine = name[luid..];
            engines[engine] = engines.GetValueOrDefault(engine) + value;
        }
        return engines.Count == 0 ? null : Math.Clamp(engines.Values.Max(), 0, 100);
    }

    private static List<(string Name, double Value)> ReadAll(nint counter)
    {
        var result = new List<(string, double)>();
        uint size = 0, count = 0;
        if (counter == 0 || PdhGetFormattedCounterArray(counter, FormatDouble, ref size, ref count, null) != MoreData || size == 0) return result;
        var buffer = NativeMemory.Alloc(size);
        try
        {
            var items = (CounterItem*)buffer;
            if (PdhGetFormattedCounterArray(counter, FormatDouble, ref size, ref count, items) != 0) return result;
            for (var i = 0; i < count; i++)
                if (items[i].Value.Status <= 1) result.Add((new string(items[i].Name), items[i].Value.Value));
            return result;
        }
        finally { NativeMemory.Free(buffer); }
    }

    public void Dispose()
    {
        if (_query == 0) return;
        _ = PdhCloseQuery(_query);
        _query = 0;
    }

    private const string Dll = "pdh.dll";
    [LibraryImport(Dll, EntryPoint = "PdhOpenQueryW")] private static partial uint PdhOpenQuery(nint source, nint userData, out nint query);
    [LibraryImport(Dll, EntryPoint = "PdhAddEnglishCounterW", StringMarshalling = StringMarshalling.Utf16)] private static partial uint PdhAddEnglishCounter(nint query, string path, nint userData, out nint counter);
    [LibraryImport(Dll)] private static partial uint PdhCollectQueryData(nint query);
    [LibraryImport(Dll)] private static partial uint PdhGetFormattedCounterValue(nint counter, uint format, out uint type, out CounterValue value);
    [LibraryImport(Dll, EntryPoint = "PdhGetFormattedCounterArrayW")] private static partial uint PdhGetFormattedCounterArray(nint counter, uint format, ref uint size, ref uint count, CounterItem* items);
    [LibraryImport(Dll)] private static partial uint PdhCloseQuery(nint query);
}

/// <param name="Luid">Identifiant de la carte, tel que l'écrivent les compteurs de Windows.</param>
public sealed record GpuReading(string Luid, double? Temperature, double? CoreMhz, double? MemoryMhz, int? FanRpm);

/// <summary>Température, fréquences et ventilateur du GPU, en lecture seule, par l'interface noyau graphique de Windows, celle du Gestionnaire des tâches. Fonctionne avec NVIDIA, AMD et Intel récents.</summary>
public static unsafe partial class GpuSensors
{
    [StructLayout(LayoutKind.Sequential)] private struct AdapterInfo { public uint Handle, LuidLow; public int LuidHigh; public uint Sources; public int Precise; }
    [StructLayout(LayoutKind.Sequential)] private struct EnumAdapters { public uint Count; public AdapterInfo* Adapters; }
    [StructLayout(LayoutKind.Sequential)] private struct QueryInfo { public uint Handle; public int Type; public void* Data; public uint Size; }
    [StructLayout(LayoutKind.Sequential)]
    private struct PerfData
    {
        public uint AdapterIndex;
        public ulong MemoryFrequency, MaxMemoryFrequency, MaxMemoryFrequencyOc, MemoryBandwidth, PcieBandwidth;
        public uint FanRpm, Power, Temperature;
        public byte PowerStateOverride;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NodePerfData
    {
        public uint NodeOrdinal, AdapterIndex;
        public ulong Frequency, MaxFrequency, MaxFrequencyOc;
        public uint Voltage, VoltageMax, VoltageMaxOc;
        public ulong MaxTransitionLatency;
    }

    private const int TypeRegistryInfo = 8, TypeNodePerfData = 61, TypePerfData = 62, NameChars = 260;

    /// <param name="gpuName">null : la carte la plus chaude du PC.</param>
    public static GpuReading? Read(string? gpuName)
    {
        var request = new EnumAdapters();
        if (D3DKMTEnumAdapters2(&request) != 0 || request.Count == 0) return null;
        var adapters = stackalloc AdapterInfo[(int)request.Count];
        request.Adapters = adapters;
        if (D3DKMTEnumAdapters2(&request) != 0) return null;

        GpuReading? result = null;
        var names = stackalloc char[NameChars * 4];
        for (var i = 0; i < request.Count; i++)
        {
            var handle = adapters[i].Handle;
            if (result is null || gpuName is null)
            {
                new Span<char>(names, NameChars * 4).Clear();
                var query = new QueryInfo { Handle = handle, Type = TypeRegistryInfo, Data = names, Size = NameChars * 4 * 2 };
                if (D3DKMTQueryAdapterInfo(&query) == 0 && (gpuName is null || new string(names).Equals(gpuName, StringComparison.OrdinalIgnoreCase)))
                {
                    var node = new NodePerfData();
                    query = new QueryInfo { Handle = handle, Type = TypeNodePerfData, Data = &node, Size = (uint)sizeof(NodePerfData) };
                    // Zéro signifie que le pilote ne communique pas la valeur. Fréquences en hertz.
                    double? core = D3DKMTQueryAdapterInfo(&query) == 0 && node.Frequency > 0 ? node.Frequency / 1e6 : null;
                    var perf = new PerfData();
                    query = new QueryInfo { Handle = handle, Type = TypePerfData, Data = &perf, Size = (uint)sizeof(PerfData) };
                    var read = D3DKMTQueryAdapterInfo(&query) == 0;
                    var found = new GpuReading($"luid_0x{adapters[i].LuidHigh:X8}_0x{adapters[i].LuidLow:X8}",
                        read && perf.Temperature is > 0 and < 1500 ? perf.Temperature / 10.0 : null, core,
                        read && perf.MemoryFrequency > 0 ? perf.MemoryFrequency / 1e6 : null,
                        read && perf.FanRpm is > 0 and < 20000 ? (int)perf.FanRpm : null);
                    if (result is null || found.Temperature > (result.Temperature ?? 0)) result = found;
                }
            }
            _ = D3DKMTCloseAdapter(&handle);
        }
        return result;
    }

    [LibraryImport("gdi32.dll")] private static partial int D3DKMTEnumAdapters2(EnumAdapters* data);
    [LibraryImport("gdi32.dll")] private static partial int D3DKMTQueryAdapterInfo(QueryInfo* data);
    [LibraryImport("gdi32.dll")] private static partial int D3DKMTCloseAdapter(uint* handle);
}
