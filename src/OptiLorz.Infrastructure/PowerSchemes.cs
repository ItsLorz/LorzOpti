using System.ComponentModel;
using System.Runtime.InteropServices;
using OptiLorz.Models;

namespace OptiLorz.Infrastructure;

/// <summary>API d'alimentation officielle (powrprof.dll), indépendante de la langue de Windows.</summary>
public static unsafe partial class PowerSchemes
{
    private const uint AccessScheme = 16;
    private const uint MoreData = 234;

    public static IReadOnlyList<PowerSchemeInfo> List()
    {
        var active = GetActive();
        var result = new List<PowerSchemeInfo>();
        for (uint i = 0; ; i++)
        {
            Guid id;
            uint size = (uint)sizeof(Guid);
            if (PowerEnumerate(0, null, null, AccessScheme, i, (byte*)&id, ref size) != 0) break;
            result.Add(new(id, ReadName(id), id == active));
        }
        return result;
    }

    public static Guid GetActive()
    {
        Check(PowerGetActiveScheme(0, out var ptr), L.T("Lecture du profil actif"));
        try { return *ptr; }
        finally { LocalFree((nint)ptr); }
    }

    public static void SetActive(Guid scheme) => Check(PowerSetActiveScheme(0, &scheme), L.T("Activation du profil"));

    public static void Duplicate(Guid source, Guid destination)
    {
        var pointer = &destination;
        Check(PowerDuplicateScheme(0, &source, &pointer), L.T("Création du profil"));
    }

    public static void Delete(Guid scheme) => Check(PowerDeleteScheme(0, &scheme), L.T("Suppression du profil"));

    public static void Rename(Guid scheme, string name, string description)
    {
        fixed (char* n = name) Check(PowerWriteFriendlyName(0, &scheme, null, null, (byte*)n, (uint)(name.Length + 1) * 2), L.T("Nom du profil"));
        fixed (char* d = description) Check(PowerWriteDescription(0, &scheme, null, null, (byte*)d, (uint)(description.Length + 1) * 2), L.T("Description du profil"));
    }

    public static string ReadName(Guid scheme)
    {
        uint size = 0;
        var code = PowerReadFriendlyName(0, &scheme, null, null, null, ref size);
        if (code is not (0 or MoreData) || size < 2) return scheme.ToString();
        var buffer = new char[size / 2];
        fixed (char* p = buffer)
            if (PowerReadFriendlyName(0, &scheme, null, null, (byte*)p, ref size) != 0) return scheme.ToString();
        return new string(buffer).TrimEnd('\0');
    }

    /// <summary>null si le réglage n'existe pas sur ce PC.</summary>
    public static uint? Read(Guid scheme, Guid subgroup, Guid setting, bool ac) =>
        (ac ? PowerReadACValueIndex(0, &scheme, &subgroup, &setting, out var v) : PowerReadDCValueIndex(0, &scheme, &subgroup, &setting, out v)) == 0 ? v : null;

    /// <summary>Vérifie que le réglage existe et que la valeur est dans les bornes annoncées par Windows.</summary>
    public static bool Supports(Guid subgroup, Guid setting, uint value)
    {
        if (PowerIsSettingRangeDefined(&subgroup, &setting))
        {
            return PowerReadValueMin(0, &subgroup, &setting, out var min) == 0
                && PowerReadValueMax(0, &subgroup, &setting, out var max) == 0
                && value >= min && value <= max;
        }
        uint size = 0;
        return PowerReadPossibleFriendlyName(0, &subgroup, &setting, value, null, ref size) is 0 or MoreData;
    }

    public static void Write(Guid scheme, Guid subgroup, Guid setting, bool ac, uint value) =>
        Check(ac ? PowerWriteACValueIndex(0, &scheme, &subgroup, &setting, value) : PowerWriteDCValueIndex(0, &scheme, &subgroup, &setting, value), L.T("Écriture d'un réglage"));

    private static void Check(uint code, string operation)
    {
        if (code != 0) throw new Win32Exception((int)code, L.Tf($"{operation} : {new Win32Exception((int)code).Message}"));
    }

    private const string Dll = "powrprof.dll";
    [LibraryImport(Dll)] private static partial uint PowerEnumerate(nint root, Guid* scheme, Guid* subgroup, uint access, uint index, byte* buffer, ref uint size);
    [LibraryImport(Dll)] private static partial uint PowerGetActiveScheme(nint root, out Guid* scheme);
    [LibraryImport(Dll)] private static partial uint PowerSetActiveScheme(nint root, Guid* scheme);
    [LibraryImport(Dll)] private static partial uint PowerDuplicateScheme(nint root, Guid* source, Guid** destination);
    [LibraryImport(Dll)] private static partial uint PowerDeleteScheme(nint root, Guid* scheme);
    [LibraryImport(Dll)] private static partial uint PowerReadFriendlyName(nint root, Guid* scheme, Guid* subgroup, Guid* setting, byte* buffer, ref uint size);
    [LibraryImport(Dll)] private static partial uint PowerWriteFriendlyName(nint root, Guid* scheme, Guid* subgroup, Guid* setting, byte* buffer, uint size);
    [LibraryImport(Dll)] private static partial uint PowerWriteDescription(nint root, Guid* scheme, Guid* subgroup, Guid* setting, byte* buffer, uint size);
    [LibraryImport(Dll)] private static partial uint PowerReadACValueIndex(nint root, Guid* scheme, Guid* subgroup, Guid* setting, out uint value);
    [LibraryImport(Dll)] private static partial uint PowerReadDCValueIndex(nint root, Guid* scheme, Guid* subgroup, Guid* setting, out uint value);
    [LibraryImport(Dll)] private static partial uint PowerWriteACValueIndex(nint root, Guid* scheme, Guid* subgroup, Guid* setting, uint value);
    [LibraryImport(Dll)] private static partial uint PowerWriteDCValueIndex(nint root, Guid* scheme, Guid* subgroup, Guid* setting, uint value);
    [LibraryImport(Dll)] private static partial uint PowerReadValueMin(nint root, Guid* subgroup, Guid* setting, out uint value);
    [LibraryImport(Dll)] private static partial uint PowerReadValueMax(nint root, Guid* subgroup, Guid* setting, out uint value);
    [LibraryImport(Dll)] private static partial uint PowerReadPossibleFriendlyName(nint root, Guid* subgroup, Guid* setting, uint index, byte* buffer, ref uint size);
    [LibraryImport(Dll)][return: MarshalAs(UnmanagedType.U1)] private static partial bool PowerIsSettingRangeDefined(Guid* subgroup, Guid* setting);
    [LibraryImport("kernel32.dll")] private static partial nint LocalFree(nint memory);
}
