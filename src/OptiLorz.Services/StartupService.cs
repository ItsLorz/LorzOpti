using System.Diagnostics;
using Microsoft.Win32;
using OptiLorz.Core;
using OptiLorz.Models;
using Windows.Management.Deployment;

namespace OptiLorz.Services;

/// <summary>Programmes au démarrage, gérés comme le fait le Gestionnaire des tâches : rien n'est supprimé, seul l'état change.</summary>
public sealed class StartupService(IRegistryStore registry, IAppLog log)
{
    private const string RunPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
    private const string StoreTasks = @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\SystemAppData";

    public Task<IReadOnlyList<StartupEntry>> ListAsync() => Task.Run(List);

    private IReadOnlyList<StartupEntry> List()
    {
        var entries = new List<StartupEntry>();
        Collect(() => ReadRun(entries, RegistryHive.CurrentUser, RegistryView.Registry64, StartupOrigin.UserRun, RegistryRoot.CurrentUser, StartupApproval.Run));
        Collect(() => ReadRun(entries, RegistryHive.LocalMachine, RegistryView.Registry64, StartupOrigin.MachineRun, RegistryRoot.LocalMachine, StartupApproval.Run));
        Collect(() => ReadRun(entries, RegistryHive.LocalMachine, RegistryView.Registry32, StartupOrigin.MachineRun32, RegistryRoot.LocalMachine, StartupApproval.Run32));
        Collect(() => ReadFolder(entries, Environment.SpecialFolder.Startup, StartupOrigin.UserFolder, RegistryRoot.CurrentUser));
        Collect(() => ReadFolder(entries, Environment.SpecialFolder.CommonStartup, StartupOrigin.MachineFolder, RegistryRoot.LocalMachine));
        Collect(() => ReadStoreTasks(entries));
        return entries.OrderByDescending(e => e.IsEnabled).ThenBy(e => e.DisplayName, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    public PlannedChange PlanToggle(StartupEntry entry, bool enable)
    {
        var current = registry.Read(entry.ApprovalTarget);
        var desired = entry.Origin == StartupOrigin.StoreTask ? RegistryValue.DWord(enable ? 2 : 1) : StartupApproval.Build(enable, DateTime.UtcNow);
        return new("startup:" + entry.Name, L.Tf($"{(enable ? L.T("Activer") : L.T("Désactiver"))} {entry.DisplayName} au démarrage"), L.T("Démarrage"), RiskLevel.Safe,
            [new(entry.ApprovalTarget, L.T("Lancement au démarrage"), current, desired, entry.IsEnabled ? L.T("Activé") : L.T("Désactivé"), enable ? L.T("Activé") : L.T("Désactivé"))]);
    }

    private void Collect(Action read)
    {
        try { read(); }
        catch (Exception e) { log.Error("Lecture partielle des programmes au démarrage", e); }
    }

    private void ReadRun(List<StartupEntry> entries, RegistryHive hive, RegistryView view, StartupOrigin origin, RegistryRoot root, string approvalPath)
    {
        using var baseKey = RegistryKey.OpenBaseKey(hive, view);
        using var key = baseKey.OpenSubKey(RunPath);
        foreach (var name in key?.GetValueNames() ?? [])
        {
            if (name.Length == 0 || key!.GetValue(name) is not string command || string.IsNullOrWhiteSpace(command)) continue;
            Add(entries, name, command, origin, new(root, approvalPath, name));
        }
    }

    private void ReadFolder(List<StartupEntry> entries, Environment.SpecialFolder folder, StartupOrigin origin, RegistryRoot root)
    {
        var path = Environment.GetFolderPath(folder);
        if (path.Length == 0 || !Directory.Exists(path)) return;
        foreach (var file in Directory.GetFiles(path).Where(f => !Path.GetFileName(f).Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)))
            Add(entries, Path.GetFileName(file), file, origin, new(root, StartupApproval.Folder, Path.GetFileName(file)));
    }

    private void Add(List<StartupEntry> entries, string name, string command, StartupOrigin origin, RegistryTarget approval)
    {
        var (description, company) = Describe(command);
        var display = origin is StartupOrigin.UserFolder or StartupOrigin.MachineFolder ? Path.GetFileNameWithoutExtension(name) : description ?? name;
        var reason = AppPolicy.GetStartupProtectionReason(name + " " + display, command);
        entries.Add(new()
        {
            Name = name, DisplayName = display, Publisher = company ?? "", Command = command, Origin = origin, ApprovalTarget = approval,
            IsEnabled = StartupApproval.IsEnabled(registry.Read(approval)), IsProtected = reason is not null, ProtectionReason = reason
        });
    }

    private static (string? Description, string? Company) Describe(string command)
    {
        try
        {
            if (AppPolicy.ParseUninstallCommand(command) is not { } parsed || !File.Exists(parsed.File)) return (null, null);
            var info = FileVersionInfo.GetVersionInfo(parsed.File);
            var description = string.IsNullOrWhiteSpace(info.FileDescription) ? info.ProductName : info.FileDescription;
            // Certains lanceurs portent un nom générique : le nom de l'entrée est alors plus parlant.
            var generic = description?.Trim().ToLowerInvariant() is null or "" or "optilorz" or "update" or "updater" or "launcher" or "electron";
            return (generic ? null : description!.Trim(), info.CompanyName?.Trim());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return (null, null); }
    }

    private void ReadStoreTasks(List<StartupEntry> entries)
    {
        using var root = Registry.CurrentUser.OpenSubKey(StoreTasks);
        if (root is null) return;
        var manager = new PackageManager();
        foreach (var family in root.GetSubKeyNames())
        {
            using var familyKey = root.OpenSubKey(family);
            foreach (var task in familyKey?.GetSubKeyNames() ?? [])
            {
                using var key = familyKey!.OpenSubKey(task);
                if (key?.GetValue("State") is not int state || key.GetValue("UserEnabledStartupOnce") is null && state == 0) continue;
                var package = manager.FindPackagesForUser("", family).FirstOrDefault();
                if (package is null) continue;
                var byPolicy = state is 3 or 4;
                entries.Add(new()
                {
                    Name = $"{family}/{task}", DisplayName = AppsService.SafeDisplayName(package), Publisher = package.PublisherDisplayName, Command = L.T("Application du Microsoft Store"),
                    Origin = StartupOrigin.StoreTask, IsEnabled = state is 2 or 4, IsProtected = byPolicy, ProtectionReason = byPolicy ? L.T("Géré par une stratégie de l'organisation.") : null,
                    ApprovalTarget = new(RegistryRoot.CurrentUser, $@"{StoreTasks}\{family}\{task}", "State")
                });
            }
        }
    }
}
