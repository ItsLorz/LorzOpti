using System.Diagnostics;
using OptiLorz.Core;
using OptiLorz.Infrastructure;
using OptiLorz.Models;

namespace OptiLorz.Services;

/// <summary>Analyse puis suppression de fichiers temporaires clairement identifiés. Seuls les fichiers listés à l'écran sont supprimés.</summary>
public sealed class CleanupService(CleanupGuard guard, JournalService journal, IElevationBroker broker, IAppLog log)
{
    private static string ShaderWarning => L.T("À vider seulement en cas de problème d'affichage : les jeux saccadent le temps de recréer ce cache.");

    private static readonly EnumerationOptions Walk = TempScanner.Walk;
    private static readonly EnumerationOptions TopOnly = TempScanner.TopOnly;

    /// <summary>Date retenue par la dernière analyse des dossiers communs : le nettoyage ne peut pas viser plus que ce qui a été affiché.</summary>
    private DateTime _machineLimit = DateTime.UtcNow - TempScanner.MinimumAge;

    public Task<IReadOnlyList<CleanupCategory>> ScanAsync(CancellationToken ct = default) => Task.Run<IReadOnlyList<CleanupCategory>>(() =>
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var low = Path.Combine(Path.GetDirectoryName(local)!, "LocalLow");
        _machineLimit = DateTime.UtcNow - TempScanner.MinimumAge;
        var machine = new MachineCleanup().Scan(_machineLimit).ToDictionary(c => c.Id);
        var result = new List<CleanupCategory>
        {
            machine[MachineCleanup.WindowsTemp],
            machine[MachineCleanup.ErrorReports],
            machine[MachineCleanup.DeliveryCache],
            ScanTemp(TempRoot(), ct),
            ScanRecycleBin(),
            ScanFolders("reports", L.T("Rapports d'erreurs et journaux"), L.T("Rapports de plantage déjà enregistrés et journaux d'utilisation .NET."), true, null,
                [Path.Combine(local, "CrashDumps"), Path.Combine(local, @"Microsoft\Windows\WER\ReportArchive"), Path.Combine(local, @"Microsoft\Windows\WER\ReportQueue"), Path.Combine(local, @"Microsoft\CLR_v4.0\UsageLogs")], ct),
            ScanBrowser("Google Chrome", "chrome", ChromiumCaches(Path.Combine(local, @"Google\Chrome\User Data")), ct),
            ScanBrowser("Microsoft Edge", "msedge", ChromiumCaches(Path.Combine(local, @"Microsoft\Edge\User Data")), ct),
            ScanBrowser("Brave", "brave", ChromiumCaches(Path.Combine(local, @"BraveSoftware\Brave-Browser\User Data")), ct),
            ScanBrowser("Opera GX", "opera", OperaCaches(local, roaming, "Opera GX Stable"), ct, "gx"),
            ScanBrowser("Opera", "opera", OperaCaches(local, roaming, "Opera Stable"), ct),
            ScanBrowser("Mozilla Firefox", "firefox", Subfolders(Path.Combine(local, @"Mozilla\Firefox\Profiles"), "cache2"), ct),
            ScanBrowser("Discord", "discord", [Path.Combine(roaming, @"discord\Cache"), Path.Combine(roaming, @"discord\Code Cache"), Path.Combine(roaming, @"discord\GPUCache")], ct),
            // Le dossier Storage de Spotify contient les titres téléchargés hors ligne : il n'est jamais proposé.
            ScanBrowser("Spotify", "Spotify", [Path.Combine(local, @"Spotify\Data"), .. BrowserCaches(Path.Combine(local, @"Spotify\Browser"))], ct),
            ScanBrowser("Steam", "steamwebhelper", [.. BrowserCaches(Path.Combine(local, @"Steam\htmlcache")), .. BrowserCaches(Path.Combine(local, @"Steam\htmlcache\Default"))], ct),
            ScanBrowser("Epic Games", "EpicGamesLauncher", EpicCaches(Path.Combine(local, @"EpicGamesLauncher\Saved")), ct),
            ScanBrowser("Battle.net", "Battle.net", [Path.Combine(local, @"Battle.net\Cache"), .. BrowserCaches(Path.Combine(local, @"Battle.net\BrowserCaches\common"))], ct),
            ScanFolders("shaders", L.T("Cache de shaders DirectX"), L.T("Shaders déjà préparés par Windows pour vos jeux."), false,
                ShaderWarning, [Path.Combine(local, "D3DSCache")], ct),
            ScanFolders("shaders-nvidia", L.T("Cache de shaders NVIDIA"), L.T("Shaders préparés par le pilote NVIDIA."), false, ShaderWarning,
                [Path.Combine(local, @"NVIDIA\DXCache"), Path.Combine(local, @"NVIDIA\GLCache"), Path.Combine(low, @"NVIDIA\PerDriverVersion\DXCache")], ct),
            ScanFolders("shaders-amd", L.T("Cache de shaders AMD"), L.T("Shaders préparés par le pilote AMD."), false, ShaderWarning,
                [.. new[] { "DxCache", "DxcCache", "Dx9Cache", "VkCache", "GLCache", "OglpCache" }.SelectMany(n => new[] { Path.Combine(local, "AMD", n), Path.Combine(low, "AMD", n) })], ct)
        };
        return result.Where(c => c.ItemCount > 0 || c.BlockedReason is not null || c.NeedsElevatedScan).ToList();
    }, ct);

    public Task<long> EstimateTempAsync() => Task.Run(() => ScanTemp(TempRoot(), default).TotalBytes);

    private static string TempRoot() => Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath()));

    internal CleanupCategory ScanTemp(string root, CancellationToken ct)
    {
        var category = new CleanupCategory
        {
            Id = "temp", Name = L.T("Fichiers temporaires"), SelectedByDefault = true, Roots = [root],
            Description = L.T("Éléments de votre dossier temporaire restés inchangés depuis plus de 24 heures.")
        };
        if (!guard.IsRootAllowed(root) || !Directory.Exists(root))
        {
            category.BlockedReason = L.T("Le dossier temporaire a un emplacement inhabituel : OptiLorz n'y touche pas.");
            return category;
        }
        category.Files.AddRange(TempScanner.Scan(root, DateTime.UtcNow - TempScanner.MinimumAge, ct));
        return Total(category);
    }

    /// <summary>Relit avec l'accord de l'utilisateur les dossiers de Windows que ses droits habituels ne permettent pas de lister.</summary>
    public async Task<(OperationResult Result, IReadOnlyList<CleanupCategory> Categories)> ScanMachineAsync()
    {
        var limit = DateTime.UtcNow - TempScanner.MinimumAge;
        var response = await broker.ExecuteAsync(new(false, "", []) { Cleanup = new(false, [], limit) });
        if (!response.Success) return (response.ToFailure(), []);
        _machineLimit = limit;
        return (OperationResult.Ok(), response.Categories);
    }

    /// <summary>TRIM d'un SSD, avec l'accord de l'utilisateur. Refusé sur un disque dur.</summary>
    public async Task<OperationResult> TrimAsync(VolumeInfo volume)
    {
        if (volume.Kind is not (DiskKind.Ssd or DiskKind.Nvme)) return OperationResult.Fail(L.T("L'optimisation TRIM ne concerne que les SSD."));
        var response = await broker.ExecuteAsync(new(false, "", []) { TrimVolume = volume.Letter[0] });
        log.Info($"TRIM {volume.Letter} : {response.Message}");
        return response.Success ? OperationResult.Ok(response.Message) : response.ToFailure();
    }

    private static CleanupCategory ScanRecycleBin()
    {
        var (bytes, items) = SystemNative.QueryRecycleBin();
        return new()
        {
            Id = "recycle", Name = L.T("Corbeille"), Description = L.T("Fichiers que vous avez déjà supprimés, sur tous les disques."), IsRecycleBin = true,
            Warning = L.T("Vérifiez son contenu : il ne pourra plus être récupéré."), TotalBytes = bytes, ItemCount = (int)Math.Min(items, int.MaxValue)
        };
    }

    private CleanupCategory ScanBrowser(string name, string process, IEnumerable<string> folders, CancellationToken ct, string suffix = "")
    {
        var category = ScanFolders("cache-" + process.ToLowerInvariant() + suffix, L.T("Cache de ") + name, L.T("Copies temporaires de pages et d'images. Mots de passe, historique et sessions sont conservés."), false, null, folders, ct);
        if (category.ItemCount > 0 && IsRunning(process)) category.BlockedReason = L.Tf($"Fermez {name} pour pouvoir vider son cache.");
        return category;
    }

    private static bool IsRunning(string name)
    {
        var processes = Process.GetProcessesByName(name);
        foreach (var p in processes) p.Dispose();
        return processes.Length > 0;
    }

    private CleanupCategory ScanFolders(string id, string name, string description, bool selected, string? warning, IEnumerable<string> folders, CancellationToken ct)
    {
        var category = new CleanupCategory { Id = id, Name = name, Description = description, SelectedByDefault = selected, Warning = warning };
        foreach (var folder in folders.Where(f => Directory.Exists(f) && guard.IsRootAllowed(f)))
        {
            ct.ThrowIfCancellationRequested();
            category.Roots.Add(folder);
            category.Files.AddRange(new DirectoryInfo(folder).EnumerateFiles("*", Walk).Select(f => new CleanupFile(f.FullName, f.Length)));
        }
        return Total(category);
    }

    private static CleanupCategory Total(CleanupCategory c)
    {
        c.ItemCount = c.Files.Count;
        c.TotalBytes = c.Files.Sum(f => f.SizeBytes);
        return c;
    }

    private static IEnumerable<string> ChromiumCaches(string userData)
    {
        if (!Directory.Exists(userData)) return [];
        return Directory.EnumerateDirectories(userData, "*", TopOnly)
            .Where(d => Path.GetFileName(d) is var n && (n == "Default" || n.StartsWith("Profile ", StringComparison.Ordinal)))
            .SelectMany(BrowserCaches);
    }

    /// <summary>Sous-dossiers de cache d'un profil Chromium. Le profil lui-même, qui contient sessions et cookies, n'est jamais visé.</summary>
    private static string[] BrowserCaches(string profile) => [Path.Combine(profile, @"Cache\Cache_Data"), Path.Combine(profile, "Code Cache"), Path.Combine(profile, "GPUCache")];

    private static IEnumerable<string> OperaCaches(string local, string roaming, string edition) =>
        new[] { local, roaming }.Select(r => Path.Combine(r, "Opera Software", edition)).SelectMany(p => BrowserCaches(p).Concat(BrowserCaches(Path.Combine(p, "Default"))));

    private static IEnumerable<string> EpicCaches(string saved) =>
        Directory.Exists(saved) ? Directory.EnumerateDirectories(saved, "webcache*", TopOnly).SelectMany(d => BrowserCaches(d).Concat(BrowserCaches(Path.Combine(d, "Default")))) : [];

    private static IEnumerable<string> Subfolders(string root, string name) =>
        Directory.Exists(root) ? Directory.EnumerateDirectories(root, "*", TopOnly).Select(d => Path.Combine(d, name)) : [];

    public Task<CleanupResult> CleanAsync(IReadOnlyList<CleanupCategory> categories, IProgress<double>? progress = null) => Task.Run(async () =>
    {
        int deleted = 0, skipped = 0, seen = 0;
        long freed = 0;
        var total = Math.Max(1, categories.Sum(c => c.Files.Count));
        foreach (var category in categories.Where(c => c.BlockedReason is null && !c.RequiresAdmin))
        {
            if (category.IsRecycleBin)
            {
                var before = SystemNative.QueryRecycleBin();
                if (before.Items > 0 && SystemNative.EmptyRecycleBin()) { deleted += (int)before.Items; freed += before.Bytes; }
                else skipped += (int)before.Items;
                continue;
            }
            var folders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var file in category.Files)
            {
                if (++seen % 50 == 0) progress?.Report(seen * 100.0 / total);
                var root = category.Roots.FirstOrDefault(r => guard.CanDelete(file.Path, r));
                if (root is null) { skipped++; continue; }
                try
                {
                    var info = new FileInfo(file.Path);
                    // Le fichier a servi depuis l'analyse : il n'est plus considéré comme abandonné.
                    if (category.Id == "temp" && !TempScanner.IsOld(info, DateTime.UtcNow - TempScanner.MinimumAge)) { skipped++; continue; }
                    if (info.IsReadOnly) info.IsReadOnly = false;
                    var length = info.Length;
                    info.Delete();
                    deleted++;
                    freed += length;
                    for (var d = Path.GetDirectoryName(file.Path); d is not null && !d.Equals(root, StringComparison.OrdinalIgnoreCase) && d.Length > root.Length; d = Path.GetDirectoryName(d)) folders.Add(d);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { skipped++; }
            }
            // Seuls les dossiers devenus vides disparaissent.
            foreach (var folder in folders.OrderByDescending(f => f.Length))
            {
                try { if (!Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder, recursive: false); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
        }
        string? warning = null;
        // Une catégorie dont la taille n'a pas pu être montrée n'est jamais nettoyée.
        var machine = categories.Where(c => c.RequiresAdmin && !c.NeedsElevatedScan && c.ItemCount > 0 && c.BlockedReason is null).Select(c => c.Id).ToList();
        if (machine.Count > 0)
        {
            var response = await broker.ExecuteAsync(new(false, "", []) { Cleanup = new(true, machine, _machineLimit) });
            if (response.Cleaned is { } r) { deleted += r.Deleted; skipped += r.Skipped; freed += r.FreedBytes; }
            else warning = L.T("Dossiers de Windows non nettoyés : ") + response.Message;
        }
        progress?.Report(100);
        log.Info($"Nettoyage : {deleted} éléments supprimés, {skipped} ignorés, {freed} octets libérés ({string.Join(", ", categories.Select(c => c.Name))}).");
        if (deleted > 0)
        {
            try
            {
                journal.Add([new() { SourceId = "cleanup", Title = L.T("Nettoyage de fichiers temporaires"), Group = "Nettoyage", Kind = ChangeKind.Cleanup, Status = RecordStatus.Applied,
                    Note = L.Tf($"{deleted} éléments supprimés : {string.Join(", ", categories.Select(c => c.Name.ToLowerInvariant()))}.") }]);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { log.Error("Historique non mis à jour", e); }
        }
        return new CleanupResult(deleted, skipped, freed) { Warning = warning };
    });
}
