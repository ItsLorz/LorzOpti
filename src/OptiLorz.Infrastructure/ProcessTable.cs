using System.Runtime.InteropServices;

namespace OptiLorz.Infrastructure;

/// <param name="CpuTicks">Temps processeur cumulé, en unités de 100 nanosecondes.</param>
public readonly record struct ProcessRow(int Id, int Parent, int Session, long StartTime, long CpuTicks, string Name);

public interface IProcessTable
{
    IReadOnlyList<ProcessRow> Read();
}

/// <summary>
/// Liste des processus en un seul appel, celui du Gestionnaire des tâches. Aucun processus n'est ouvert :
/// ni le jeu ni son anti-triche ne sont approchés.
/// </summary>
public sealed unsafe partial class ProcessTable : IProcessTable
{
    private const int SystemProcessInformation = 5;
    private const uint LengthMismatch = 0xC0000004;
    private byte[] _buffer = new byte[512 * 1024];

    [StructLayout(LayoutKind.Explicit, Size = 104)]
    private struct Entry
    {
        [FieldOffset(0)] public uint Next;
        [FieldOffset(32)] public long Created;
        [FieldOffset(40)] public long User;
        [FieldOffset(48)] public long Kernel;
        [FieldOffset(56)] public ushort NameBytes;
        [FieldOffset(64)] public char* Name;
        [FieldOffset(80)] public nint Id;
        [FieldOffset(88)] public nint Parent;
        [FieldOffset(100)] public uint Session;
    }

    public IReadOnlyList<ProcessRow> Read()
    {
        for (var attempt = 0; attempt < 6; attempt++)
        {
            fixed (byte* start = _buffer)
            {
                var status = NtQuerySystemInformation(SystemProcessInformation, start, (uint)_buffer.Length, out var needed);
                if (status == 0) return Parse(start);
                if (status != LengthMismatch) return [];
                // La liste peut grandir entre deux appels : une marge évite de recommencer.
                _buffer = new byte[Math.Max(needed, (uint)_buffer.Length) + 128 * 1024];
            }
        }
        return [];
    }

    private static List<ProcessRow> Parse(byte* at)
    {
        var rows = new List<ProcessRow>(400);
        while (true)
        {
            var e = (Entry*)at;
            // 0 et 4 : inactivité et noyau.
            if (e->Id > 4) rows.Add(new((int)e->Id, (int)e->Parent, (int)e->Session, e->Created, e->User + e->Kernel, e->Name is null ? "" : new string(e->Name, 0, e->NameBytes / 2)));
            if (e->Next == 0) return rows;
            at += e->Next;
        }
    }

    [LibraryImport("ntdll.dll")] private static partial uint NtQuerySystemInformation(int kind, byte* buffer, uint length, out uint needed);
}
