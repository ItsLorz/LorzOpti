using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using OptiLorz.Core;

namespace OptiLorz.Infrastructure;

public sealed record DiskHeat(double Celsius, double? Warning);

/// <summary>Températures en lecture seule, sans pilote et sans droits administrateur.</summary>
public static unsafe partial class HeatSensors
{
    private const uint QueryProperty = 0x2D1400, GetDeviceNumber = 0x2D1080;
    private const int DeviceTemperature = 52;

    [StructLayout(LayoutKind.Sequential)] private struct PropertyQuery { public int Id, Type; public uint Extra; }
    [StructLayout(LayoutKind.Sequential)] private struct DeviceNumber { public uint Type, Number, Partition; }

    /// <summary>Numéro du disque physique qui porte ce volume, ou null (volume réparti, réseau…).</summary>
    public static int? DiskOf(char letter)
    {
        using var volume = Open($@"\\.\{letter}:");
        if (volume.IsInvalid) return null;
        DeviceNumber number;
        return DeviceIoControl(volume, GetDeviceNumber, null, 0, &number, (uint)sizeof(DeviceNumber), out _, 0) && number.Number < 128 ? (int)number.Number : null;
    }

    /// <summary>Capteur principal du disque, par la commande standard de Windows 10. null si le disque ne le communique pas.</summary>
    public static DiskHeat? Disk(int number)
    {
        using var disk = Open($@"\\.\PhysicalDrive{number}");
        if (disk.IsInvalid) return null;
        var query = new PropertyQuery { Id = DeviceTemperature };
        // En-tête de 24 octets, puis 16 octets par capteur.
        const int header = 24, size = header + 16 * 16;
        var data = stackalloc byte[size];
        new Span<byte>(data, size).Clear();
        if (!DeviceIoControl(disk, QueryProperty, &query, (uint)sizeof(PropertyQuery), data, size, out var read, 0) || read < header + 16 || *(ushort*)(data + 12) == 0) return null;
        var warning = *(short*)(data + 10);
        var celsius = *(short*)(data + header + 2);
        return celsius is > 0 and < 130 ? new(celsius, warning is > 0 and < 130 ? warning : null) : null;
    }

    /// <summary>Température du processeur, si Core Temp ou MSI Afterburner est ouvert et la partage.</summary>
    public static (double Celsius, string Source)? SharedCpu()
    {
        if (ReadShared("CoreTempMappingObjectEx", 4096) is { } core && SharedHeat.ParseCoreTemp(core) is { } a) return (a, "Core Temp");
        if (ReadShared("MAHMSharedMemory", 1 << 20) is { } msi && SharedHeat.ParseAfterburner(msi) is { } b) return (b, "MSI Afterburner");
        return null;
    }

    private static byte[]? ReadShared(string name, int most)
    {
        // Test sans exception : ces zones sont absentes sur la plupart des PC.
        var probe = OpenFileMapping(4, false, name);
        if (probe == 0) return null;
        _ = CloseHandle(probe);
        try
        {
            using var file = MemoryMappedFile.OpenExisting(name, MemoryMappedFileRights.Read);
            using var view = file.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);
            var data = new byte[(int)Math.Min(view.Capacity, most)];
            view.ReadArray(0, data, 0, data.Length);
            return data;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Accès « aucun » : assez pour interroger le disque, pas pour lire ni écrire son contenu.</summary>
    private static SafeFileHandle Open(string path) => CreateFile(path, 0, 3, 0, 3, 0, 0);

    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial SafeFileHandle CreateFile(string path, uint access, uint share, nint security, uint creation, uint flags, nint template);
    [LibraryImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeviceIoControl(SafeFileHandle device, uint code, void* input, uint inputSize, void* output, uint outputSize, out uint returned, nint overlapped);
    [LibraryImport("kernel32.dll", EntryPoint = "OpenFileMappingW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint OpenFileMapping(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, string name);
    [LibraryImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool CloseHandle(nint handle);
}
