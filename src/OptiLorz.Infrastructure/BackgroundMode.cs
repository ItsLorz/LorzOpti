using System.Runtime;
using System.Runtime.InteropServices;

namespace OptiLorz.Infrastructure;

/// <summary>Rend OptiLorz le plus discret possible pendant qu'il attend un jeu, avec les réglages prévus par Windows pour les programmes de fond.</summary>
public static unsafe partial class BackgroundMode
{
    private const int MemoryPriorityClass = 0, PowerThrottlingClass = 4;
    private const uint LowMemoryPriority = 2;

    [StructLayout(LayoutKind.Sequential)] private struct Throttling { public uint Version, Control, State; }

    /// <summary>Mode d'efficacité de Windows : cœurs économes, et mémoire rendue en premier si un jeu en manque.</summary>
    public static void Enter()
    {
        var memory = LowMemoryPriority;
        _ = SetProcessInformation(GetCurrentProcess(), MemoryPriorityClass, &memory, sizeof(uint));
        var throttling = new Throttling { Version = 1, Control = 1, State = 1 };
        _ = SetProcessInformation(GetCurrentProcess(), PowerThrottlingClass, &throttling, (uint)sizeof(Throttling));
    }

    /// <summary>Rend à Windows la mémoire qui n'a servi qu'au démarrage ou pendant une partie. Appelé rarement, jamais en boucle.</summary>
    public static void Rest()
    {
        GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
        _ = SetProcessWorkingSetSize(GetCurrentProcess(), -1, -1);
    }

    [LibraryImport("kernel32.dll")] private static partial nint GetCurrentProcess();
    [LibraryImport("kernel32.dll")] private static partial int SetProcessInformation(nint process, int kind, void* data, uint size);
    [LibraryImport("kernel32.dll")] private static partial int SetProcessWorkingSetSize(nint process, nint min, nint max);
}
