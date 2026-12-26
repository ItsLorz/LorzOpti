using System.Runtime.InteropServices;
using OptiLorz.Models;

namespace OptiLorz.Infrastructure;

/// <summary>Lectures système légères : mémoire, batterie, écrans, corbeille.</summary>
public static partial class SystemNative
{
    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint Length, MemoryLoad;
        public ulong TotalPhys, AvailPhys, TotalPageFile, AvailPageFile, TotalVirtual, AvailVirtual, AvailExtendedVirtual;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SystemPowerStatus { public byte AcLine, BatteryFlag, BatteryPercent, SystemStatus; public int LifeTime, FullLifeTime; }

    [StructLayout(LayoutKind.Sequential)]
    private struct RecycleBinInfo { public int Size; public long Bytes; public long Items; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DisplayDevice
    {
        public int Size;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Description;
        public int Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Id;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Key;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DevMode
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
        public short SpecVersion, DriverVersion, Size, DriverExtra;
        public int Fields, PositionX, PositionY, Orientation, FixedOutput;
        public short Color, Duplex, YResolution, TTOption, Collate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string FormName;
        public short LogPixels;
        public int BitsPerPel, Width, Height, DisplayFlags, Frequency;
        public int IcmMethod, IcmIntent, MediaType, DitherType, Reserved1, Reserved2, PanningWidth, PanningHeight;
    }

    public static (ulong Total, ulong Available) Memory()
    {
        var status = new MemoryStatusEx { Length = (uint)Marshal.SizeOf<MemoryStatusEx>() };
        return GlobalMemoryStatusEx(ref status) ? (status.TotalPhys, status.AvailPhys) : (0, 0);
    }

    public static bool HasBattery() => GetSystemPowerStatus(out var s) && s.BatteryFlag != 255 && (s.BatteryFlag & 128) == 0;

    public static IReadOnlyList<DisplayInfo> Displays()
    {
        const int attached = 1, primary = 4, currentSettings = -1;
        var result = new List<DisplayInfo>();
        var device = new DisplayDevice { Size = Marshal.SizeOf<DisplayDevice>() };
        for (uint i = 0; EnumDisplayDevices(null, i, ref device, 0); i++)
        {
            if ((device.Flags & attached) != 0)
            {
                var mode = new DevMode { Size = (short)Marshal.SizeOf<DevMode>() };
                if (EnumDisplaySettings(device.Name, currentSettings, ref mode))
                {
                    var (width, height, hz, bits) = (mode.Width, mode.Height, mode.Frequency, mode.BitsPerPel);
                    var max = hz;
                    var candidate = new DevMode { Size = (short)Marshal.SizeOf<DevMode>() };
                    for (var m = 0; EnumDisplaySettings(device.Name, m, ref candidate); m++)
                        if (candidate.Width == width && candidate.Height == height && candidate.BitsPerPel == bits) max = Math.Max(max, candidate.Frequency);
                    var monitor = new DisplayDevice { Size = Marshal.SizeOf<DisplayDevice>() };
                    var label = EnumDisplayDevices(device.Name, 0, ref monitor, 0) && monitor.Description.Length > 0 ? monitor.Description : L.Tf($"Écran {result.Count + 1}");
                    result.Add(new(label, width, height, hz, max, (device.Flags & primary) != 0));
                }
            }
            device.Size = Marshal.SizeOf<DisplayDevice>();
        }
        return result;
    }

    /// <summary>Nom Windows de l'écran principal, par exemple \\.\DISPLAY1.</summary>
    public static string? PrimaryDisplayName()
    {
        var device = new DisplayDevice { Size = Marshal.SizeOf<DisplayDevice>() };
        for (uint i = 0; EnumDisplayDevices(null, i, ref device, 0); i++)
        {
            if ((device.Flags & 5) == 5) return device.Name;
            device.Size = Marshal.SizeOf<DisplayDevice>();
        }
        return null;
    }

    public static (long Bytes, long Items) QueryRecycleBin()
    {
        var info = new RecycleBinInfo { Size = Marshal.SizeOf<RecycleBinInfo>() };
        return SHQueryRecycleBin(null, ref info) == 0 ? (info.Bytes, info.Items) : (0, 0);
    }

    /// <summary>Vide la corbeille de l'utilisateur. La confirmation est demandée en amont par l'interface.</summary>
    public static bool EmptyRecycleBin()
    {
        const uint noConfirmation = 1, noProgress = 2, noSound = 4;
        return SHEmptyRecycleBin(0, null, noConfirmation | noProgress | noSound) == 0;
    }

    [LibraryImport("kernel32.dll")][return: MarshalAs(UnmanagedType.Bool)] private static partial bool GlobalMemoryStatusEx(ref MemoryStatusEx status);
    [LibraryImport("kernel32.dll")][return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetSystemPowerStatus(out SystemPowerStatus status);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool EnumDisplayDevices(string? device, uint index, ref DisplayDevice info, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool EnumDisplaySettings(string device, int mode, ref DevMode info);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHQueryRecycleBinW")] private static extern int SHQueryRecycleBin(string? root, ref RecycleBinInfo info);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHEmptyRecycleBinW")] private static extern int SHEmptyRecycleBin(nint hwnd, string? root, uint flags);
}
