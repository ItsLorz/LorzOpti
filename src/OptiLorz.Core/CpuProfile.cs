using OptiLorz.Models;

namespace OptiLorz.Core;

public enum CpuFamily { Unknown, IntelClassic, IntelHybrid, Ryzen, RyzenHybrid, RyzenX3D, RyzenX3DDual }

/// <summary>Famille du processeur, déduite de son nom et de la répartition réelle de ses cœurs lue dans Windows.</summary>
public sealed record CpuProfile(CpuFamily Family, bool IsHybrid)
{
    public bool LeavesParkingToWindows => Family == CpuFamily.RyzenX3DDual;

    public string Label => Family switch
    {
        CpuFamily.IntelHybrid => L.T("Intel hybride (cœurs P et E)"),
        CpuFamily.IntelClassic => "Intel",
        CpuFamily.RyzenX3DDual => L.T("AMD Ryzen X3D à deux blocs de cœurs"),
        CpuFamily.RyzenX3D => "AMD Ryzen X3D",
        CpuFamily.RyzenHybrid => L.T("AMD Ryzen hybride"),
        CpuFamily.Ryzen => "AMD Ryzen",
        _ => L.T("Processeur générique")
    };

    public string Strategy => Family switch
    {
        CpuFamily.IntelHybrid or CpuFamily.RyzenHybrid => L.T("Réactivité maximale sur les deux types de cœurs. Windows garde la répartition des programmes."),
        CpuFamily.RyzenX3DDual => L.T("Réactivité maximale, sans toucher à la mise en sommeil des cœurs : Windows et AMD dirigent les jeux vers le bloc au grand cache."),
        _ => L.T("Cœurs éveillés et réactivité maximale sur secteur.")
    };

    public static CpuProfile Detect(string manufacturer, string name, CpuTopology topology)
    {
        var hybrid = topology.IsHybrid;
        if (manufacturer.Contains("Intel", StringComparison.OrdinalIgnoreCase)) return new(hybrid ? CpuFamily.IntelHybrid : CpuFamily.IntelClassic, hybrid);
        if (!manufacturer.Contains("AMD", StringComparison.OrdinalIgnoreCase)) return new(CpuFamily.Unknown, hybrid);
        if (name.Contains("X3D", StringComparison.OrdinalIgnoreCase))
        {
            // Topologie illisible : le nombre de blocs est inconnu, la règle la plus prudente s'applique.
            return new(topology.L3Bytes.Count == 1 ? CpuFamily.RyzenX3D : CpuFamily.RyzenX3DDual, hybrid);
        }
        return new(hybrid ? CpuFamily.RyzenHybrid : CpuFamily.Ryzen, hybrid);
    }
}
