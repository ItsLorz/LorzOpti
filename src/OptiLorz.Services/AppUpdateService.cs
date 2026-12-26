using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using OptiLorz.Core;
using OptiLorz.Models;

namespace OptiLorz.Services;

public sealed record AppUpdateCheck(OperationResult Result, IReadOnlyList<AppUpdate> Updates, int HiddenDrivers);

/// <summary>
/// Mises à jour des applications avec winget, l'outil officiel de Microsoft, déjà présent dans Windows.
/// Rien n'est cherché ni installé sans un clic. winget contrôle l'empreinte de chaque fichier.
/// </summary>
/// <param name="run">Remplacé pendant les tests.</param>
public sealed class AppUpdateService(JournalService journal, IAppLog log, Func<IReadOnlyList<string>, CancellationToken, Task<(int Code, string Output)>>? run = null)
{
    private readonly Func<IReadOnlyList<string>, CancellationToken, Task<(int Code, string Output)>> _run = run ?? RunAsync;

    private static string Tool => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\WindowsApps\winget.exe");
    public static string MissingText => L.T("L'outil de Microsoft (winget) est absent. Installez « Programme d'installation d'application » depuis le Microsoft Store.");

    public async Task<AppUpdateCheck> CheckAsync(CancellationToken ct = default)
    {
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(TimeSpan.FromSeconds(90));
            var (code, output) = await _run(["upgrade", "--source", "winget", "--disable-interactivity"], limit.Token);
            var all = AppUpdates.Parse(output).Where(u => AppUpdates.IsValidId(u.Id)).DistinctBy(u => u.Id).ToList();
            var kept = all.Where(u => !AppUpdates.IsDriver(u)).OrderBy(u => u.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            // Sans tableau, seul un code de réussite veut dire « tout est à jour ».
            if (all.Count == 0 && AppUpdates.Explain(code) is { } reason)
            {
                log.Warn($"Recherche des mises à jour : code 0x{code:X}.");
                return new(OperationResult.Fail(code == unchecked((int)0x8A150107) ? reason : L.T("La recherche n'a pas abouti. Vérifiez votre connexion à Internet, puis réessayez.")), [], 0);
            }
            log.Info($"Recherche des mises à jour : {kept.Count} application(s).");
            return new(OperationResult.Ok(), kept, all.Count - kept.Count);
        }
        catch (Win32Exception) { return new(OperationResult.Fail(MissingText), [], 0); }
        catch (OperationCanceledException) { return new(OperationResult.Fail(ct.IsCancellationRequested ? L.T("Recherche annulée.") : L.T("Les serveurs de Microsoft ne répondent pas. Réessayez plus tard.")), [], 0); }
    }

    /// <summary>Une seule application à la fois. L'installateur de l'éditeur demande lui-même l'autorisation administrateur s'il en a besoin.</summary>
    public async Task<OperationResult> UpdateAsync(AppUpdate update)
    {
        if (!AppUpdates.IsValidId(update.Id) || AppUpdates.IsDriver(update)) return OperationResult.Fail(L.T("Cette mise à jour n'est pas prise en charge."));
        try
        {
            var (code, _) = await _run(["upgrade", "--id", update.Id, "--exact", "--source", "winget", "--silent", "--disable-interactivity", "--accept-package-agreements"], CancellationToken.None);
            var reason = AppUpdates.Explain(code);
            log.Info($"Mise à jour de {update.Name} ({update.Current} -> {update.Available}) : code 0x{code:X}.");
            if (reason is not null) return OperationResult.Fail(reason);
            // Même nature qu'une désinstallation pour l'historique : une action sur une application, qu'OptiLorz ne peut pas annuler.
            try { journal.Add([new() { SourceId = "update:" + update.Id, Title = L.Tf($"Mise à jour de {update.Name}"), Group = "Applications", Kind = ChangeKind.Uninstall, Status = RecordStatus.Applied, Note = $"{update.Current} → {update.Available}" }]); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { log.Error("Historique non mis à jour", e); }
            return OperationResult.Ok(AppUpdates.NeedsRestart(code) ? L.T("Installée. Redémarrez pour terminer.") : L.T("À jour."));
        }
        catch (Win32Exception) { return OperationResult.Fail(MissingText); }
    }

    private static async Task<(int, string)> RunAsync(IReadOnlyList<string> arguments, CancellationToken ct)
    {
        var start = new ProcessStartInfo(Tool) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8 };
        foreach (var a in arguments) start.ArgumentList.Add(a);
        using var process = Process.Start(start) ?? throw new Win32Exception();
        try
        {
            var errors = process.StandardError.ReadToEndAsync(ct);
            var output = await process.StandardOutput.ReadToEndAsync(ct);
            _ = await errors;
            await process.WaitForExitAsync(ct);
            return (process.ExitCode, output);
        }
        catch (OperationCanceledException)
        {
            // La recherche ne modifie rien : l'arrêter est sans conséquence. Une installation n'est jamais interrompue.
            try { process.Kill(); } catch (Exception e) when (e is InvalidOperationException or Win32Exception) { }
            throw;
        }
    }
}
