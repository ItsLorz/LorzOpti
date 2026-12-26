using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Management;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;
using OptiLorz.Core;
using OptiLorz.Models;

namespace OptiLorz.Infrastructure;

/// <summary>
/// Côté application : lance une seconde instance d'OptiLorz avec l'invite UAC, lui transmet une requête,
/// attend la réponse, puis cette instance se ferme. Aucun privilège n'est conservé.
/// </summary>
public sealed class ElevationBroker(IAppLog log) : IElevationBroker
{
    public const string Argument = "--operation-elevee";
    private const int ErrorCancelled = 1223;

    public static bool IsProcessElevated()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }

    public async Task<BrokerResponse> ExecuteAsync(BrokerRequest request, CancellationToken ct = default)
    {
        var exe = Environment.ProcessPath;
        if (exe is null) return new(false, false, L.T("Chemin de l'application introuvable.")) { Problem = ProblemKind.Unexpected };
        var pipeName = "OptiLorz-" + Guid.NewGuid().ToString("N");
        var payload = Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(request, JsonStore.Options));
        using var pipe = new NamedPipeServerStream(pipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        try
        {
            // L'invite UAC bloque l'appel : hors du fil de l'interface, et sans entamer le délai de réponse.
            using var process = await Task.Run(() => Process.Start(new ProcessStartInfo(exe, $"{Argument} {pipeName} {payload}") { UseShellExecute = true, Verb = "runas" }), ct);
            if (process is null) return new(false, false, L.T("Le processus administrateur n'a pas démarré.")) { Problem = ProblemKind.AdminSilent };
            timeout.CancelAfter(TimeSpan.FromMinutes(5));

            var connected = pipe.WaitForConnectionAsync(timeout.Token);
            var exited = process.WaitForExitAsync(timeout.Token);
            if (await Task.WhenAny(connected, exited) == exited && !pipe.IsConnected)
                return new(false, false, L.T("Le processus administrateur s'est arrêté sans répondre.")) { Problem = ProblemKind.AdminSilent };
            await connected;

            using var reader = new StreamReader(pipe, Encoding.UTF8);
            var json = await reader.ReadToEndAsync(timeout.Token);
            return JsonSerializer.Deserialize<BrokerResponse>(json, JsonStore.Options) ?? new(false, false, L.T("Réponse illisible du processus administrateur.")) { Problem = ProblemKind.AdminSilent };
        }
        catch (Win32Exception e) when (e.NativeErrorCode == ErrorCancelled)
        {
            return new(false, false, L.T("Autorisation administrateur refusée. Rien n'a été modifié.")) { Problem = ProblemKind.AdminRefused };
        }
        catch (OperationCanceledException)
        {
            return new(false, false, L.T("Le processus administrateur n'a pas répondu à temps.")) { Problem = ProblemKind.AdminSilent };
        }
        catch (Exception e) when (e is Win32Exception or IOException or JsonException or InvalidOperationException)
        {
            log.Error("Échec de l'opération administrateur", e);
            return BrokerResponse.From(ProblemGuide.Fail(L.T("L'opération administrateur a échoué"), e));
        }
    }
}

/// <summary>Côté élevé : valide chaque écriture, crée le point de restauration, applique, puis rend compte.</summary>
public static class BrokerHost
{
    public static int Run(string[] args)
    {
        if (args.Length != 3 || !args[1].StartsWith("OptiLorz-", StringComparison.Ordinal)) return 2;
        try
        {
            // Connexion d'abord : si l'application n'attend plus de réponse, rien n'est modifié.
            using var pipe = new NamedPipeClientStream(".", args[1], PipeDirection.Out);
            pipe.Connect(10_000);
            BrokerResponse response;
            try
            {
                var request = JsonSerializer.Deserialize<BrokerRequest>(Convert.FromBase64String(args[2]), JsonStore.Options);
                response = request is null ? new(false, false, L.T("Requête vide.")) : Execute(request, new RegistryStore(), pipe);
            }
            catch (Exception e)
            {
                response = BrokerResponse.From(ProblemGuide.Fail(L.T("L'opération administrateur a échoué"), e));
            }
            pipe.Write(JsonSerializer.SerializeToUtf8Bytes(response, JsonStore.Options));
            pipe.Flush();
            return response.Success ? 0 : 1;
        }
        catch (Exception e) when (e is IOException or TimeoutException or UnauthorizedAccessException)
        {
            return 3;
        }
    }

    private static BrokerResponse Execute(BrokerRequest request, IRegistryStore registry, Stream caller)
    {
        foreach (var write in request.Writes)
            if (!BrokerPolicy.IsAllowed(write, StartupEntryExists, out var reason)) return new(false, false, L.T("Opération refusée. ") + reason);
        foreach (var task in request.Tasks)
        {
            // Auteur et action sont relus dans Windows, jamais repris de la requête.
            if (ScheduledTasks.Read(task.Path) is not { } state) return new(false, false, L.T("Opération refusée. Tâche planifiée introuvable."));
            if (AppPolicy.GetTaskProtectionReason(state.Path, state.Author, state.Action) is { } refusal) return new(false, false, L.T("Opération refusée. ") + refusal);
        }
        if (request.Cleanup?.Categories.Any(c => !MachineCleanup.Ids.Contains(c)) == true) return new(false, false, L.T("Opération refusée. Emplacement de nettoyage inconnu."));

        var pointReady = false;
        if (request.CreateRestorePoint)
        {
            var point = RestorePoints.Ensure(request.RestorePointName);
            if (!point.Success) return BrokerResponse.From(point);
            pointReady = true;
        }

        // Un espace avant le JSON est sans effet, mais l'écriture échoue si l'application s'est arrêtée entre-temps.
        caller.WriteByte((byte)' ');

        // Tout ou rien : en cas d'échec, les valeurs déjà écrites reprennent leur état précédent.
        var done = new Stack<(RegistryTarget Target, RegistryValue? Before)>();
        var tasks = new Stack<BrokerTaskWrite>();
        try
        {
            foreach (var write in request.Writes)
            {
                var before = registry.Read(write.Target);
                done.Push((write.Target, before));
                Put(registry, write.Target, write.Value);
            }
            foreach (var task in request.Tasks)
            {
                tasks.Push(new(task.Path, ScheduledTasks.Read(task.Path)?.Enabled ?? !task.Enabled));
                ScheduledTasks.SetEnabled(task.Path, task.Enabled);
            }
        }
        catch (Exception e)
        {
            while (tasks.TryPop(out var task))
            {
                try { ScheduledTasks.SetEnabled(task.Path, task.Enabled); }
                catch (Exception) { /* l'appelant relit l'état et signale tout écart */ }
            }
            while (done.TryPop(out var item))
            {
                try { Put(registry, item.Target, item.Before); }
                catch (Exception) { /* l'appelant relit les valeurs et signale tout écart */ }
            }
            return BrokerResponse.From(ProblemGuide.Fail(L.T("Écriture impossible"), e), pointReady);
        }

        // Opérations sans retour en arrière : elles ne modifient aucun réglage et passent en dernier.
        if (request.Cleanup is { } cleanup)
        {
            var machine = new MachineCleanup();
            return cleanup.Delete
                ? new(true, pointReady, "") { Cleaned = machine.Clean(cleanup.Categories, cleanup.OlderThanUtc) }
                : new(true, pointReady, "") { Categories = [.. machine.Scan(cleanup.OlderThanUtc)] };
        }
        if (request.TrimVolume is { } letter)
        {
            var trim = VolumeTools.Trim(letter);
            return new(trim.Success, pointReady, trim.Message);
        }
        return new(true, pointReady, "");
    }

    private static void Put(IRegistryStore registry, RegistryTarget target, RegistryValue? value)
    {
        if (value is null) registry.Delete(target);
        else registry.Write(target, value);
    }

    private static bool StartupEntryExists(RegistryTarget approval)
    {
        if (approval.Path.Equals(StartupApproval.Folder, StringComparison.OrdinalIgnoreCase))
            return approval.Name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0
                && File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup), approval.Name));
        var view = approval.Path.Equals(StartupApproval.Run32, StringComparison.OrdinalIgnoreCase) ? RegistryView.Registry32 : RegistryView.Registry64;
        using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
        using var key = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Run");
        return key?.GetValue(approval.Name) is not null;
    }
}

public static class RestorePoints
{
    private const string Scope = @"\\.\root\default";

    /// <summary>Indice lisible sans droits administrateur. null si l'information est absente.</summary>
    public static bool? IsProtectionEnabled()
    {
        using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var policy = root.OpenSubKey(@"SOFTWARE\Policies\Microsoft\Windows NT\SystemRestore");
        if (policy?.GetValue("DisableSR") is 1) return false;
        using var key = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\SystemRestore");
        return key?.GetValue("RPSessionInterval") is int i ? i != 0 : null;
    }

    /// <summary>
    /// Crée un point et vérifie qu'il existe réellement. Windows ignore en silence les demandes trop rapprochées
    /// (24 heures par défaut) : dans ce cas, le point récent déjà présent est accepté à la place.
    /// </summary>
    public static OperationResult Ensure(string name)
    {
        try
        {
            var latest = Latest();
            if (latest is not null && DateTime.Now - latest.Value.Created < MinimumInterval()) return OperationResult.Ok();
            using (var restore = new ManagementClass(new ManagementScope(Scope), new ManagementPath("SystemRestore"), null))
            using (var input = restore.GetMethodParameters("CreateRestorePoint"))
            {
                input["Description"] = name;
                input["RestorePointType"] = 12; // MODIFY_SETTINGS
                input["EventType"] = 100;       // BEGIN_SYSTEM_CHANGE
                using var output = restore.InvokeMethod("CreateRestorePoint", input, null);
                var code = Convert.ToInt32(output["ReturnValue"]);
                if (code != 0) return Refused(unchecked((uint)code));
            }
            // Windows n'ajoute le point à sa liste qu'après en avoir délimité le contenu, souvent 10 à 30 secondes plus tard.
            for (var wait = Stopwatch.StartNew(); wait.Elapsed < TimeSpan.FromSeconds(120); Thread.Sleep(1000))
                if (Latest() is { } after && (latest is null || after.Sequence > latest.Value.Sequence)) return OperationResult.Ok();
            return OperationResult.Fail(L.T("Le point de restauration n'apparaît pas dans la liste de Windows. Rien n'a été modifié."), ProblemKind.RestoreNotListed);
        }
        // Windows renvoie parfois un code sans aucun texte : la cause est alors cherchée dans ses réglages.
        catch (Exception e) { return Refused(e is ManagementException m ? (uint)m.ErrorCode : (uint)e.HResult); }
    }

    private static OperationResult Refused(uint code)
    {
        var kind = ProblemGuide.FindRestoreCause(ReadFacts(code));
        var message = kind switch
        {
            ProblemKind.RestoreOff => L.T("Point de restauration impossible : la protection du système est désactivée sur ce PC."),
            ProblemKind.RestorePolicy => L.T("Point de restauration impossible : une règle de Windows l'interdit."),
            ProblemKind.RestoreMissing => L.T("Point de restauration impossible : ce Windows n'a plus la restauration du système."),
            ProblemKind.RestoreService => L.T("Point de restauration impossible : un service nécessaire de Windows est désactivé."),
            ProblemKind.RestoreSpace => L.T("Point de restauration impossible : il manque de la place sur le disque de Windows."),
            ProblemKind.RestoreBusy => L.T("Point de restauration impossible : Windows en crée déjà un."),
            ProblemKind.RestoreSafeMode => L.T("Point de restauration impossible en mode sans échec."),
            _ => L.Tf($"Windows a refusé le point de restauration sans donner de raison (code {ProblemGuide.Code(code)}).")
        };
        return OperationResult.Fail(message, kind, ProblemGuide.Code(code));
    }

    /// <summary>Lecture seule. Une information illisible n'accuse personne : elle est simplement ignorée.</summary>
    internal static RestoreFacts ReadFacts(uint code)
    {
        using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        int? Number(string path, string name)
        {
            try
            {
                using var key = root.OpenSubKey(path);
                return key?.GetValue(name) as int?;
            }
            catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException) { return null; }
        }
        long? free = null;
        try { free = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory)!).AvailableFreeSpace; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        const string policy = @"SOFTWARE\Policies\Microsoft\Windows NT\SystemRestore", services = @"SYSTEM\CurrentControlSet\Services\";
        const int disabled = 4;
        return new(Number(policy, "DisableSR") == 1, Number(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\SystemRestore", "RPSessionInterval") is { } i ? i != 0 : null,
            Number(services + "VSS", "Start") == disabled || Number(services + "swprv", "Start") == disabled,
            Number(@"SYSTEM\CurrentControlSet\Control\SafeBoot\Option", "OptionValue") is > 0, free, code);
    }

    /// <summary>Délai pendant lequel Windows refuse un nouveau point, plafonné à 24 heures.</summary>
    private static TimeSpan MinimumInterval()
    {
        using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var key = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\SystemRestore");
        return TimeSpan.FromMinutes(key?.GetValue("SystemRestorePointCreationFrequency") is int minutes ? Math.Clamp(minutes, 0, 1440) : 1440);
    }

    private static (uint Sequence, DateTime Created)? Latest()
    {
        (uint, DateTime)? best = null;
        using var searcher = new ManagementObjectSearcher(Scope, "SELECT SequenceNumber, CreationTime FROM SystemRestore");
        foreach (var item in searcher.Get())
        {
            using (item)
            {
                var sequence = Convert.ToUInt32(item["SequenceNumber"]);
                // CreationTime est exprimé en UTC, malgré un décalage nul dans la chaîne.
                var created = DateTime.SpecifyKind(DateTime.ParseExact(((string)item["CreationTime"])[..14], "yyyyMMddHHmmss", null), DateTimeKind.Utc).ToLocalTime();
                if (best is null || sequence > best.Value.Item1) best = (sequence, created);
            }
        }
        return best;
    }
}
