using Microsoft.Win32;
using OptiLorz.Core;
using OptiLorz.Infrastructure;

namespace OptiLorz.Services;

/// <summary>Processeur de ce PC, lu une seule fois : il ne change pas pendant l'exécution.</summary>
public static class CpuDetector
{
    private static readonly Lazy<CpuProfile> Detected = new(() =>
    {
        using var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
        var vendor = key?.GetValue("VendorIdentifier") as string ?? "";
        return CpuProfile.Detect(vendor.Replace("AuthenticAMD", "AMD"), key?.GetValue("ProcessorNameString") as string ?? "", CpuTopologyReader.Read());
    });

    public static CpuProfile Current => Detected.Value;
}
