using System.Runtime.InteropServices;
using OptiLorz.Models;

namespace OptiLorz.Infrastructure;

/// <summary>Répartition des cœurs et des caches, par l'API officielle GetLogicalProcessorInformationEx.</summary>
public static partial class CpuTopologyReader
{
    private const int RelationCore = 0, RelationCache = 2, RelationAll = 0xFFFF;

    public static CpuTopology Read()
    {
        uint length = 0;
        GetLogicalProcessorInformationEx(RelationAll, null, ref length);
        if (length == 0) return CpuTopology.Unknown;
        var buffer = new byte[length];
        return GetLogicalProcessorInformationEx(RelationAll, buffer, ref length) ? Parse(buffer.AsSpan(0, (int)length)) : CpuTopology.Unknown;
    }

    /// <summary>Entrées de taille variable : relation (0), taille (4), puis données à partir de l'octet 8.</summary>
    public static CpuTopology Parse(ReadOnlySpan<byte> data)
    {
        var classes = new List<byte>();
        var caches = new List<long>();
        while (data.Length >= 8)
        {
            var relation = BitConverter.ToInt32(data);
            var size = BitConverter.ToInt32(data[4..]);
            if (size < 8 || size > data.Length) break;
            var body = data[8..size];
            if (relation == RelationCore && body.Length >= 2) classes.Add(body[1]);
            else if (relation == RelationCache && body.Length >= 8 && body[0] == 3) caches.Add(BitConverter.ToUInt32(body[4..]));
            data = data[size..];
        }
        if (classes.Count == 0) return CpuTopology.Unknown;
        // La classe la plus élevée désigne les cœurs les plus rapides.
        var fastest = classes.Max();
        var fast = classes.Count(c => c == fastest);
        return new(fast, classes.Count - fast, caches);
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetLogicalProcessorInformationEx(int relation, [Out] byte[]? buffer, ref uint length);
}
