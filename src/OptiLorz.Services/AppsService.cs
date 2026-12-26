using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using Microsoft.Win32;
using OptiLorz.Core;
using OptiLorz.Models;
using Windows.ApplicationModel;
using Windows.Management.Deployment;

namespace OptiLorz.Services;

public sealed class AppsService(StartupService startup, JournalService journal, IAppLog log)
{
    private const string UninstallPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";

    public async Task<IReadOnlyList<InstalledApp>> ListAsync()
    {
        var entries = await startup.ListAsync();
        return await Task.Run<IReadOnlyList<InstalledApp>>(() =>
        {
            var apps = new Dictionary<string, InstalledApp>(StringComparer.OrdinalIgnoreCase);
            foreach (var (hive, view) in new[] { (RegistryHive.LocalMachine, RegistryView.Registry64), (RegistryHive.LocalMachine, RegistryView.Registry32), (RegistryHive.CurrentUser, RegistryView.Registry64) })
                foreach (var app in ReadClassic(hive, view, entries)) apps.TryAdd($"{app.Name}|{app.Version}", app);
            var result = apps.Values.ToList();
            try { result.AddRange(ReadStore(entries)); }
            catch (Exception e) { log.Error("Applications du Store illisibles", e); }
            return result.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        });
    }

    private List<InstalledApp> ReadClassic(RegistryHive hive, RegistryView view, IReadOnlyList<StartupEntry> entries)
    {
        var result = new List<InstalledApp>();
        using var root = RegistryKey.OpenBaseKey(hive, view);
        using var list = root.OpenSubKey(UninstallPath);
        foreach (var id in list?.GetSubKeyNames() ?? [])
        {
            try
            {
                using var key = list!.OpenSubKey(id);
                var name = (key?.GetValue("DisplayName") as string)?.Trim();
                // Même filtre que Windows : composants système, correctifs et sous-éléments restent masqués.
                if (string.IsNullOrEmpty(name) || key!.GetValue("SystemComponent") is 1 || key.GetValue("ParentKeyName") is not null || key.GetValue("ReleaseType") is "Update" or "Hotfix" or "Security Update") continue;

                var command = key.GetValue("UninstallString") as string;
                var icon = key.GetValue("DisplayIcon") as string;
                var location = AppFolders.Resolve(key.GetValue("InstallLocation") as string, icon, command);
                var reason = AppPolicy.GetProtectionReason(name);
                if (reason is null && key.GetValue("NoRemove") is 1) reason = L.T("L'éditeur interdit la désinstallation depuis Windows.");
                if (reason is null && AppPolicy.ParseUninstallCommand(command) is null) reason = L.T("Aucun désinstalleur officiel exploitable n'est déclaré.");
                DateTime? date = DateTime.TryParseExact(key.GetValue("InstallDate") as string, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;

                result.Add(new()
                {
                    Id = $"{hive}/{view}/{id}", Name = name, Publisher = (key.GetValue("Publisher") as string)?.Trim() ?? "",
                    Version = key.GetValue("DisplayVersion") as string ?? "", Kind = AppKind.Classic, InstallDate = date,
                    SizeBytes = key.GetValue("EstimatedSize") is int kb && kb > 0 ? kb * 1024L : null,
                    UninstallCommand = command, IconSource = icon, InstallLocation = location,
                    RunsAtStartup = entries.Any(e => e.IsEnabled && MatchesStartup(e, name, location)),
                    IsProtected = reason is not null, ProtectionReason = reason, UselessReason = AppPolicy.GetUselessReason(name)
                });
            }
            catch (Exception e) when (e is System.Security.SecurityException or IOException or UnauthorizedAccessException) { /* entrée inaccessible */ }
        }
        return result;
    }

    private static bool MatchesStartup(StartupEntry e, string name, string? location) =>
        location is { Length: > 8 } && e.Command.Contains(location, StringComparison.OrdinalIgnoreCase)
        || e.DisplayName.Equals(name, StringComparison.OrdinalIgnoreCase) || e.Name.Equals(name, StringComparison.OrdinalIgnoreCase);

    private static List<InstalledApp> ReadStore(IReadOnlyList<StartupEntry> entries)
    {
        var result = new List<InstalledApp>();
        foreach (var package in new PackageManager().FindPackagesForUser(""))
        {
            try
            {
                if (package.IsFramework || package.IsResourcePackage || package.IsBundle) continue;
                var name = SafeDisplayName(package);
                var identity = package.Id.Name;
                var system = package.SignatureKind == PackageSignatureKind.System;
                if (system && name == identity) continue; // composant interne sans nom public
                var reason = AppPolicy.GetProtectionReason(name, identity) ?? (system ? L.T("Composant intégré à Windows.") : null);
                string? logo = null;
                try { logo = package.Logo?.LocalPath; } catch (Exception) { /* logo facultatif */ }
                string? folder = null;
                try { folder = package.InstalledLocation?.Path; } catch (Exception) { /* paquet hors ligne */ }
                DateTime? date = null;
                try { date = package.InstalledDate.LocalDateTime is { Year: > 2000 } d ? d : null; } catch (Exception) { }
                var publisher = package.PublisherDisplayName ?? "";
                var v = package.Id.Version;
                result.Add(new()
                {
                    Id = package.Id.FullName, PackageFullName = package.Id.FullName, Name = name, Publisher = publisher, Version = $"{v.Major}.{v.Minor}.{v.Build}.{v.Revision}",
                    Kind = AppKind.Store, InstallDate = date, IconSource = logo, InstallLocation = folder,
                    IsWindowsApp = system || publisher.StartsWith("Microsoft", StringComparison.OrdinalIgnoreCase),
                    RunsAtStartup = entries.Any(e => e.IsEnabled && e.Origin == StartupOrigin.StoreTask && e.Name.StartsWith(package.Id.FamilyName + "/", StringComparison.OrdinalIgnoreCase)),
                    IsProtected = reason is not null, ProtectionReason = reason, UselessReason = AppPolicy.GetUselessReason(name, identity)
                });
            }
            catch (Exception e) when (e is System.Runtime.InteropServices.COMException or IOException or ArgumentException) { /* paquet en cours de mise à jour */ }
        }
        return result;
    }

    internal static string SafeDisplayName(Package package)
    {
        try
        {
            var name = package.DisplayName;
            return string.IsNullOrWhiteSpace(name) || name.StartsWith("ms-resource:", StringComparison.Ordinal) ? package.Id.Name : name;
        }
        catch (Exception) { return package.Id.Name; }
    }

    /// <summary>Ouvre le dossier d'installation dans l'Explorateur. Aucun programme de ce dossier n'est lancé.</summary>
    public OperationResult OpenFolder(InstalledApp app)
    {
        if (app.InstallLocation is not { } folder || !Directory.Exists(folder)) return OperationResult.Fail(L.T("Le dossier d'installation n'est pas déclaré par cette application."));
        try
        {
            var start = new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe")) { UseShellExecute = false };
            start.ArgumentList.Add(folder);
            Process.Start(start)?.Dispose();
            return OperationResult.Ok();
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException) { return ProblemGuide.Fail(L.T("Windows n'a pas pu ouvrir ce dossier"), e); }
    }

    /// <summary>Windows ne communique pas la taille des applications du Store : elle est calculée à partir de leur dossier.</summary>
    public Task<long?> MeasureAsync(InstalledApp app, CancellationToken ct = default) => Task.Run<long?>(() =>
    {
        if (app.SizeBytes is { } known) return known;
        if (app.Kind != AppKind.Store || app.InstallLocation is not { } folder || !Directory.Exists(folder)) return null;
        long total = 0;
        try
        {
            foreach (var file in new DirectoryInfo(folder).EnumerateFiles("*", Infrastructure.TempScanner.Walk))
            {
                ct.ThrowIfCancellationRequested();
                total += file.Length;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
        return total > 0 ? total : null;
    }, ct);

    /// <summary>Lance le désinstalleur officiel. La confirmation a déjà été donnée dans l'interface.</summary>
    public async Task<OperationResult> UninstallAsync(InstalledApp app)
    {
        // Contrôle répété ici : l'interface n'est pas la seule barrière.
        if (app.IsProtected || AppPolicy.GetProtectionReason(app.Name) is not null) return OperationResult.Fail(L.T("Cette application est protégée."));
        var result = app.Kind == AppKind.Store ? await RemovePackageAsync(app) : await RunUninstallerAsync(app);
        log.Info($"Désinstallation de {app.Name} : {result.Message}");
        if (result.Success)
        {
            try { journal.Add([new() { SourceId = app.Id, Title = L.Tf($"Désinstallation de {app.Name}"), Group = "Applications", Kind = ChangeKind.Uninstall, Status = RecordStatus.Applied, Note = app.Kind == AppKind.Store ? L.T("Réinstallable depuis le Microsoft Store.") : L.T("Réinstallable depuis le site de l'éditeur.") }]); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { log.Error("Historique non mis à jour", e); }
        }
        return result;
    }

    private static async Task<OperationResult> RemovePackageAsync(InstalledApp app)
    {
        try
        {
            var result = await new PackageManager().RemovePackageAsync(app.PackageFullName).AsTask();
            return string.IsNullOrEmpty(result.ErrorText) ? OperationResult.Ok(L.Tf($"{app.Name} a été désinstallée.")) : OperationResult.Fail(result.ErrorText);
        }
        catch (Exception e) { return ProblemGuide.Fail(L.T("Windows a refusé la désinstallation"), e); }
    }

    private async Task<OperationResult> RunUninstallerAsync(InstalledApp app)
    {
        if (AppPolicy.ParseUninstallCommand(app.UninstallCommand) is not { } command) return OperationResult.Fail(L.T("Le désinstalleur officiel est introuvable."));
        if (!File.Exists(command.File)) return OperationResult.Fail(L.T("Le désinstalleur officiel n'existe plus sur le disque."));
        try
        {
            using var process = Process.Start(new ProcessStartInfo(command.File, command.Arguments) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(command.File)! });
            if (process is not null) await process.WaitForExitAsync();
            // De nombreux désinstalleurs passent la main à un autre processus : seule la liste de Windows fait foi.
            for (var i = 0; i < 10 && IsStillListed(app); i++) await Task.Delay(1000);
            return IsStillListed(app)
                ? OperationResult.Fail(L.T("Le désinstalleur est encore ouvert ou a été annulé. Actualisez la liste lorsqu'il a terminé."))
                : OperationResult.Ok(L.Tf($"{app.Name} a été désinstallée."));
        }
        catch (Win32Exception e) when (e.NativeErrorCode == 1223) { return OperationResult.Fail(L.T("Désinstallation annulée.")); }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException) { return ProblemGuide.Fail(L.T("Désinstallation impossible"), e); }
    }

    private static bool IsStillListed(InstalledApp app)
    {
        var parts = app.Id.Split('/', 3);
        using var root = RegistryKey.OpenBaseKey(Enum.Parse<RegistryHive>(parts[0]), Enum.Parse<RegistryView>(parts[1]));
        using var key = root.OpenSubKey($@"{UninstallPath}\{parts[2]}");
        return key?.GetValue("DisplayName") is not null;
    }
}
