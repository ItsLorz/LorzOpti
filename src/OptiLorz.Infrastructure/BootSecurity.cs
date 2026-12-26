using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace OptiLorz.Infrastructure;

/// <summary>Démarrage sécurisé et puce TPM, en lecture seule et sans droits administrateur. OptiLorz ne modifie jamais le BIOS.</summary>
public static partial class BootSecurity
{
    [StructLayout(LayoutKind.Sequential)] private struct TpmInfo { public uint StructVersion, TpmVersion, InterfaceType, Revision; }

    /// <summary>null : Windows ne le dit pas, par exemple sur un PC à l'ancien BIOS.</summary>
    public static bool? SecureBoot()
    {
        using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var key = root.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\SecureBoot\State");
        return key?.GetValue("UEFISecureBootEnabled") is int value ? value != 0 : null;
    }

    /// <summary>Vrai si une puce TPM 2.0 est active.</summary>
    public static bool? Tpm20()
    {
        try { return Tbsi_GetDeviceInfo((uint)Marshal.SizeOf<TpmInfo>(), out var info) == 0 ? info.TpmVersion == 2 : false; }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { return null; }
    }

    [LibraryImport("tbs.dll")] private static partial uint Tbsi_GetDeviceInfo(uint size, out TpmInfo info);
}
