using System.Management;
using OptiLorz.Models;

namespace OptiLorz.Infrastructure;

/// <summary>
/// Emplacements temporaires communs au PC. L'appelant ne fournit jamais de chemin, seulement un identifiant de cette liste :
/// une requête forgée ne peut donc pas viser un autre dossier.
/// </summary>
public sealed class MachineCleanup
{
    public const string WindowsTemp = "windows-temp", ErrorReports = "windows-reports", DeliveryCache = "delivery-cache";
    private const string DeliveryScope = @"\\.\root\Microsoft\Windows\DeliveryOptimization";
    private const int MaxListed = 4000;

    private readonly Dictionary<string, string[]> _roots;

    public MachineCleanup(string? windows = null, string? programData = null)
    {
        var wer = Path.Combine(programData ?? Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"Microsoft\Windows\WER");
        _roots = new()
        {
            [WindowsTemp] = [Path.Combine(windows ?? Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Temp")],
            [ErrorReports] = [Path.Combine(wer, "ReportArchive"), Path.Combine(wer, "ReportQueue")]
        };
    }

    public static IReadOnlyList<string> Ids { get; } = [WindowsTemp, ErrorReports, DeliveryCache];

    private static CleanupCategory Create(string id) => new()
    {
        Id = id, RequiresAdmin = true, SelectedByDefault = true,
        Name = id switch { WindowsTemp => L.T("Fichiers temporaires de Windows"), ErrorReports => L.T("Rapports d'erreurs de Windows"), _ => L.T("Mises à jour gardées pour le partage") },
        Description = id switch
        {
            WindowsTemp => L.T("Éléments du dossier Temp de Windows inchangés depuis plus de 24 heures."),
            ErrorReports => L.T("Rapports de plantage communs à tous les comptes du PC."),
            _ => L.T("Copies de mises à jour déjà téléchargées (optimisation de la distribution). Windows Update n'est pas modifié.")
        }
    };

    public IReadOnlyList<CleanupCategory> Scan(DateTime olderThanUtc) => Ids.Select(id => Scan(id, Limit(olderThanUtc))).ToList();

    private CleanupCategory Scan(string id, DateTime limit)
    {
        var category = Create(id);
        if (id == DeliveryCache)
        {
            var usage = Wmi.Query(DeliveryScope, "SELECT * FROM MSFT_DOUsage").FirstOrDefault();
            category.TotalBytes = Math.Max(0, usage?.Number("CacheSizeBytes") ?? 0);
            category.ItemCount = category.TotalBytes > 0 ? (int)Math.Max(1, usage?.Number("Files") ?? 1) : 0;
            return category;
        }
        foreach (var root in _roots[id])
        {
            if (!Directory.Exists(root)) continue;
            category.Roots.Add(root);
            try
            {
                // IgnoreInaccessible masquerait un refus sur la racine : il est testé d'abord.
                using (var probe = Directory.EnumerateFileSystemEntries(root).GetEnumerator()) probe.MoveNext();
                foreach (var file in TempScanner.Scan(root, limit))
                {
                    category.ItemCount++;
                    category.TotalBytes += file.SizeBytes;
                    if (category.Files.Count < MaxListed) category.Files.Add(file);
                }
            }
            catch (UnauthorizedAccessException) { category.NeedsElevatedScan = true; }
            catch (IOException) { /* dossier retiré pendant l'analyse */ }
        }
        return category;
    }

    public CleanupResult Clean(IEnumerable<string> ids, DateTime olderThanUtc)
    {
        int deleted = 0, skipped = 0;
        long freed = 0;
        var limit = Limit(olderThanUtc);
        foreach (var id in ids.Distinct())
        {
            if (id == DeliveryCache)
            {
                var before = Scan(id, limit);
                if (before.ItemCount == 0) continue;
                EmptyDeliveryCache();
                freed += Math.Max(0, before.TotalBytes - Scan(id, limit).TotalBytes);
                deleted += before.ItemCount;
                continue;
            }
            foreach (var root in _roots[id].Where(Directory.Exists))
            {
                var folders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var file in TempScanner.Scan(root, limit))
                {
                    if (SafeDelete.Delete(file.Path, root, limit) is { } size) { deleted++; freed += size; }
                    else { skipped++; continue; }
                    for (var d = Path.GetDirectoryName(file.Path); d is not null && d.Length > root.Length; d = Path.GetDirectoryName(d)) folders.Add(d);
                }
                foreach (var folder in folders.OrderByDescending(f => f.Length)) SafeDelete.Delete(folder, root, null);
            }
        }
        return new(deleted, skipped, freed);
    }

    /// <summary>La règle des 24 heures s'applique toujours, quelle que soit la date demandée.</summary>
    private static DateTime Limit(DateTime requested)
    {
        var latest = DateTime.UtcNow - TempScanner.MinimumAge;
        var utc = requested.ToUniversalTime();
        return utc < latest ? utc : latest;
    }

    /// <summary>Méthode officielle, celle de Delete-DeliveryOptimizationCache. Les fichiers épinglés sont conservés.</summary>
    private static void EmptyDeliveryCache()
    {
        using var files = new ManagementClass(new ManagementScope(DeliveryScope), new ManagementPath("MSFT_DeliveryOptimizationFile"), null);
        using var input = files.GetMethodParameters("Delete");
        input["deletePinned"] = false;
        using var output = files.InvokeMethod("Delete", input, null);
    }
}
