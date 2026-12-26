using System.Diagnostics;
using OptiLorz.Models;

namespace OptiLorz.Infrastructure;

/// <summary>TRIM d'un SSD par l'outil de Windows. La défragmentation n'est jamais demandée.</summary>
public static class VolumeTools
{
    public static DiskKind KindOf(char letter)
    {
        letter = char.ToUpperInvariant(letter);
        var partition = Wmi.Query(Wmi.Storage, "SELECT DiskNumber, DriveLetter FROM MSFT_Partition").FirstOrDefault(r => r.GetValueOrDefault("DriveLetter") is char l && char.ToUpperInvariant(l) == letter);
        if (partition is null) return DiskKind.Unknown;
        var disk = Wmi.Query(Wmi.Storage, "SELECT DeviceId, MediaType, BusType FROM MSFT_PhysicalDisk").FirstOrDefault(r => r.Text("DeviceId") == partition.Text("DiskNumber"));
        return disk is null ? DiskKind.Unknown : disk.Number("BusType") == 17 ? DiskKind.Nvme : disk.Number("MediaType") switch { 3 => DiskKind.Hdd, 4 => DiskKind.Ssd, _ => DiskKind.Unknown };
    }

    /// <summary>Exécuté par le processus administrateur, qui vérifie lui-même qu'il s'agit d'un SSD.</summary>
    public static OperationResult Trim(char letter)
    {
        if (!char.IsAsciiLetter(letter)) return OperationResult.Fail(L.T("Volume invalide."));
        if (KindOf(letter) is not (DiskKind.Ssd or DiskKind.Nvme)) return OperationResult.Fail(L.T("Ce volume n'est pas reconnu comme un SSD : aucune action."));
        // /L : optimisation TRIM uniquement.
        using var process = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "defrag.exe"), $"{letter}: /L") { CreateNoWindow = true, UseShellExecute = false });
        if (process is null) return OperationResult.Fail(L.T("L'outil de Windows n'a pas démarré."));
        // En cas de dépassement, Windows termine son travail seul : l'interrompre n'apporterait rien.
        if (!process.WaitForExit(TimeSpan.FromMinutes(4))) return OperationResult.Ok(L.Tf($"Optimisation du SSD {letter}: en cours dans Windows."));
        return process.ExitCode == 0 ? OperationResult.Ok(L.Tf($"SSD {letter}: optimisé.")) : OperationResult.Fail(L.Tf($"Windows n'a pas pu optimiser ce SSD (code {process.ExitCode})."));
    }
}
