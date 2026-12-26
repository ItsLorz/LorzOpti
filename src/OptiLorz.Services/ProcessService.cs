using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using OptiLorz.Core;
using OptiLorz.Models;

namespace OptiLorz.Services;

/// <summary>Processus gourmands et tâches planifiées tierces. Aucune fermeture forcée n'est jamais effectuée.</summary>
public sealed class ProcessService(IAppLog log)
{
    private static readonly Dictionary<string, (string Category, string? Advice)> Known = new(StringComparer.OrdinalIgnoreCase)
    {
        ["chrome"] = (L.T("Navigateur"), L.T("Fermez les onglets inutiles avant de jouer : chacun garde de la mémoire.")),
        ["msedge"] = (L.T("Navigateur"), L.T("Fermez les onglets inutiles avant de jouer : chacun garde de la mémoire.")),
        ["firefox"] = (L.T("Navigateur"), L.T("Fermez les onglets inutiles avant de jouer : chacun garde de la mémoire.")),
        ["opera"] = (L.T("Navigateur"), L.T("Fermez les onglets inutiles avant de jouer : chacun garde de la mémoire.")),
        ["brave"] = (L.T("Navigateur"), L.T("Fermez les onglets inutiles avant de jouer : chacun garde de la mémoire.")),
        ["discord"] = ("Communication", L.T("Désactivez la superposition en jeu dans Discord si vous ne l'utilisez pas.")),
        ["teams"] = ("Communication", L.T("À fermer pendant le jeu si vous n'attendez pas d'appel.")),
        ["ms-teams"] = ("Communication", L.T("À fermer pendant le jeu si vous n'attendez pas d'appel.")),
        ["spotify"] = (L.T("Multimédia"), L.T("Léger, sauf avec l'accélération matérielle sur un GPU déjà saturé.")),
        ["obs64"] = ("Capture", L.T("L'enregistrement utilise l'encodeur vidéo. À fermer si vous ne filmez pas.")),
        ["steam"] = (L.T("Lanceur de jeux"), L.T("Suspendez les téléchargements pendant une partie.")),
        ["steamwebhelper"] = (L.T("Lanceur de jeux"), L.T("Interface de Steam. Le mode « petite fenêtre » la rend plus légère.")),
        ["epicgameslauncher"] = (L.T("Lanceur de jeux"), L.T("Peut être fermé une fois le jeu lancé.")),
        ["wallpaper32"] = (L.T("Personnalisation"), L.T("Réglez Wallpaper Engine sur « Pause » lorsqu'un jeu est en plein écran.")),
        ["wallpaper64"] = (L.T("Personnalisation"), L.T("Réglez Wallpaper Engine sur « Pause » lorsqu'un jeu est en plein écran.")),
        ["onedrive"] = (L.T("Synchronisation"), L.T("La synchronisation peut être suspendue depuis l'icône OneDrive.")),
        ["qbittorrent"] = (L.T("Téléchargement"), L.T("Un téléchargement actif augmente la latence réseau.")),
        ["msmpeng"] = (L.T("Sécurité"), L.T("Antivirus de Windows : à conserver. Une analyse en cours explique une charge passagère.")),
        ["searchindexer"] = ("Windows", L.T("Indexation de la recherche : la charge retombe d'elle-même.")),
        ["tiworker"] = ("Windows", L.T("Installation de mises à jour : laissez-la se terminer.")),
        ["dwm"] = ("Windows", L.T("Affichage du bureau : indispensable.")),
        ["explorer"] = ("Windows", L.T("Bureau et barre des tâches : indispensable."))
    };

    private static readonly HashSet<string> NeverClose = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer", "dwm", "csrss", "winlogon", "wininit", "services", "lsass", "smss", "svchost", "system", "registry", "fontdrvhost", "sihost",
        "ctfmon", "taskhostw", "msmpeng", "securityhealthsystray", "securityhealthservice", "shellexperiencehost", "startmenuexperiencehost",
        "searchhost", "textinputhost", "applicationframehost", "systemsettings", "taskmgr", "optilorz"
    };

    public async Task<IReadOnlyList<ProcessUsage>> SampleAsync(int take = 12)
    {
        var first = await Task.Run(ReadTimes);
        var watch = Stopwatch.StartNew();
        await Task.Delay(1000);
        return await Task.Run<IReadOnlyList<ProcessUsage>>(() =>
        {
            var elapsed = watch.Elapsed.TotalMilliseconds * Environment.ProcessorCount;
            var session = Environment.ProcessId is var pid ? SessionOf(pid) : 0;
            var rows = new List<ProcessUsage>();
            foreach (var group in Process.GetProcesses().GroupBy(p => p.ProcessName, StringComparer.OrdinalIgnoreCase))
            {
                double? cpu = null;
                long memory = 0;
                if (group.Key.Equals("OptiLorz", StringComparison.OrdinalIgnoreCase)) continue;
                var count = 0;
                var hasWindow = false;
                string? description = null;
                foreach (var process in group)
                {
                    using (process)
                    {
                        if (process.Id is 0 or 4) continue;
                        try
                        {
                            memory += process.WorkingSet64;
                            count++;
                            hasWindow |= process.SessionId == session && process.MainWindowHandle != 0;
                            if (first.TryGetValue(process.Id, out var before)) cpu = (cpu ?? 0) + Math.Max(0, (process.TotalProcessorTime - before).TotalMilliseconds) / elapsed * 100;
                            description ??= process.MainModule?.FileVersionInfo.FileDescription;
                        }
                        catch (Exception e) when (e is Win32Exception or InvalidOperationException or NotSupportedException or FileNotFoundException) { /* processus protégé ou terminé */ }
                    }
                }
                if (count == 0) continue;
                var (category, advice) = Known.TryGetValue(group.Key, out var k) ? k : (NeverClose.Contains(group.Key) ? "Windows" : L.T("Autre"), null);
                rows.Add(new(group.Key, string.IsNullOrWhiteSpace(description) ? group.Key : description.Trim(), count, cpu is { } c ? Math.Min(c, 100) : null, memory, category, advice,
                    hasWindow && !NeverClose.Contains(group.Key)));
            }
            // Le classement mêle processeur et mémoire pour faire remonter les deux types de charge.
            var total = Math.Max(1, rows.Sum(r => r.WorkingSetBytes));
            return rows.OrderByDescending(r => (r.CpuPercent ?? 0) * 2 + r.WorkingSetBytes * 100.0 / total).Take(take).ToList();
        });
    }

    /// <summary>Demande une fermeture normale, comme un clic sur la croix : le programme peut proposer d'enregistrer.</summary>
    public async Task<OperationResult> RequestCloseAsync(string name)
    {
        if (NeverClose.Contains(name)) return OperationResult.Fail(L.T("Ce processus est nécessaire à Windows."));
        var asked = 0;
        foreach (var process in Process.GetProcessesByName(name))
        {
            using (process)
            {
                try { if (process.MainWindowHandle != 0 && process.CloseMainWindow()) asked++; }
                catch (Exception e) when (e is Win32Exception or InvalidOperationException) { }
            }
        }
        log.Info($"Fermeture demandée : {name} ({asked} fenêtre(s))");
        if (asked == 0) return OperationResult.Fail(L.T("Ce programme n'a pas de fenêtre à fermer."));
        await Task.Delay(1500);
        return OperationResult.Ok(L.T("Fermeture demandée. Le programme peut vous demander d'enregistrer votre travail."));
    }

    private static Dictionary<int, TimeSpan> ReadTimes()
    {
        var times = new Dictionary<int, TimeSpan>();
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try { times[process.Id] = process.TotalProcessorTime; }
                catch (Exception e) when (e is Win32Exception or InvalidOperationException or NotSupportedException) { }
            }
        }
        return times;
    }

    private static int SessionOf(int pid)
    {
        using var p = Process.GetProcessById(pid);
        return p.SessionId;
    }

    /// <summary>Tâches planifiées hors Microsoft.</summary>
    public Task<IReadOnlyList<ScheduledTaskInfo>> ListThirdPartyTasksAsync() => Task.Run<IReadOnlyList<ScheduledTaskInfo>>(() =>
    {
        var result = new List<ScheduledTaskInfo>();
        try
        {
            if (Type.GetTypeFromProgID("Schedule.Service") is not { } type || Activator.CreateInstance(type) is not { } instance) return result;
            dynamic service = instance;
            service.Connect();
            Visit(service.GetFolder("\\"), result);
            Marshal.FinalReleaseComObject(instance);
        }
        catch (Exception e) { log.Error("Lecture des tâches planifiées incomplète", e); }
        return result.OrderBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    });

    private static void Visit(dynamic folder, List<ScheduledTaskInfo> result)
    {
        foreach (dynamic task in folder.GetTasks(0))
        {
            try
            {
                var triggers = new List<string>();
                foreach (dynamic trigger in task.Definition.Triggers)
                    triggers.Add((int)trigger.Type switch { 1 => L.T("À une date"), 2 => L.T("Chaque jour"), 3 => L.T("Chaque semaine"), 4 or 5 => L.T("Chaque mois"), 6 => L.T("PC inactif"), 8 => L.T("Au démarrage"), 9 => L.T("À l'ouverture de session"), _ => L.T("Sur événement") });
                string action = "";
                foreach (dynamic a in task.Definition.Actions)
                    if ((int)a.Type == 0) { action = (string)a.Path; break; }
                string author = task.Definition.RegistrationInfo.Author ?? "";
                result.Add(new((string)task.Name, (string)task.Path, author, (bool)task.Enabled,
                    triggers.Count == 0 ? L.T("Manuel") : string.Join(", ", triggers.Distinct()), action)
                {
                    ProtectionReason = AppPolicy.GetTaskProtectionReason((string)task.Path, author, action)
                });
            }
            catch (Exception) { /* tâche illisible sans droits administrateur */ }
        }
        foreach (dynamic sub in folder.GetFolders(0))
            if (!((string)sub.Path).StartsWith(@"\Microsoft", StringComparison.OrdinalIgnoreCase)) Visit(sub, result);
    }
}
