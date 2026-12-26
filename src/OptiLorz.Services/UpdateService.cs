using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using OptiLorz.Core;
using OptiLorz.Infrastructure;
using OptiLorz.Models;

namespace OptiLorz.Services;

public sealed record UpdateRelease(Version Version, string Changelog, string PageUrl, Uri Executable, Uri Checksum, long Size, string? Digest);

/// <param name="Release">Renseigné si une version plus récente est installable.</param>
/// <param name="PageUrl">Page à ouvrir si la nouvelle version ne peut pas être installée automatiquement.</param>
public sealed record UpdateCheck(string Message, UpdateRelease? Release = null, string? PageUrl = null);

/// <summary>
/// Mises à jour publiées dans le dépôt officiel, et uniquement là. Aucune requête sans clic de l'utilisateur.
/// Un fichier n'est accepté que si son empreinte SHA-256 est celle publiée avec la version.
/// </summary>
public sealed partial class UpdateService(AppPaths paths, IAppLog log, HttpMessageHandler? handler = null)
{
    public const string Repository = "ItsLorz/LorzOpti";
    private const string ExeName = "OptiLorz.exe", ChecksumName = ExeName + ".sha256";
    private const long MaxBytes = 400L << 20;

    private HttpClient Client(Version current, TimeSpan timeout)
    {
        var http = handler is null ? new HttpClient() : new HttpClient(handler, disposeHandler: false);
        http.Timeout = timeout;
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("OptiLorz", current.ToString(3)));
        return http;
    }

    public async Task<UpdateCheck> CheckAsync(Version current)
    {
        try
        {
            using var http = Client(current, TimeSpan.FromSeconds(15));
            using var response = await http.GetAsync($"https://api.github.com/repos/{Repository}/releases/latest");
            if (response.StatusCode == HttpStatusCode.NotFound) return new(L.T("Aucune version n'est publiée pour le moment."));
            if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests) return new(L.T("GitHub limite les vérifications pour le moment. Réessayez dans une heure."));
            response.EnsureSuccessStatusCode();
            return Read(await response.Content.ReadAsStringAsync(), current);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or KeyNotFoundException or InvalidOperationException)
        {
            log.Warn("Vérification des mises à jour impossible : " + e.Message);
            return new(L.T("Vérification impossible. Contrôlez votre connexion, puis réessayez."));
        }
    }

    internal static UpdateCheck Read(string json, Version current)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        var tag = root.GetProperty("tag_name").GetString() ?? "";
        if (!Version.TryParse(tag.TrimStart('v', 'V'), out var latest)) return new(L.Tf($"Version publiée illisible : {tag}."));
        // Comparaison sur trois nombres : l'application porte aussi un numéro de révision.
        if (latest <= new Version(current.Major, current.Minor, Math.Max(0, current.Build))) return new(L.T("OptiLorz est à jour."));

        var page = $"https://github.com/{Repository}/releases/tag/{Uri.EscapeDataString(tag)}";
        var assets = root.GetProperty("assets").EnumerateArray().ToList();
        JsonElement? Asset(string name) => assets.Where(a => a.GetProperty("name").GetString() == name).Select(a => (JsonElement?)a).FirstOrDefault();
        if (Asset(ExeName) is not { } exe || Asset(ChecksumName) is not { } checksum || Link(exe) is not { } exeUri || Link(checksum) is not { } checksumUri)
            return new(L.Tf($"La version {latest} est disponible, mais sans empreinte de contrôle : téléchargez-la depuis GitHub."), PageUrl: page);
        var changelog = root.TryGetProperty("body", out var body) ? body.GetString() ?? "" : "";
        var digest = exe.TryGetProperty("digest", out var d) && d.GetString() is { } text && text.StartsWith("sha256:", StringComparison.Ordinal) ? text[7..] : null;
        return new(L.Tf($"La version {latest} est disponible."), new(latest, changelog, page, exeUri, checksumUri, exe.GetProperty("size").GetInt64(), digest), page);
    }

    private static Uri? Link(JsonElement asset) =>
        Uri.TryCreate(asset.GetProperty("browser_download_url").GetString(), UriKind.Absolute, out var uri)
        && uri.AbsoluteUri.StartsWith($"https://github.com/{Repository}/releases/download/", StringComparison.OrdinalIgnoreCase) ? uri : null;

    /// <summary>Télécharge et contrôle la nouvelle version. Le programme en place n'est pas encore touché.</summary>
    public async Task<(OperationResult Result, string? File)> DownloadAsync(UpdateRelease release, Version current, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        if (release.Size is <= 0 or > MaxBytes) return (OperationResult.Fail(L.T("Taille de fichier inattendue : mise à jour refusée.")), null);
        Directory.CreateDirectory(paths.Updates);
        var file = Path.Combine(paths.Updates, $"OptiLorz-{release.Version}.exe");
        var part = file + ".part";
        try
        {
            using var http = Client(current, TimeSpan.FromMinutes(20));
            var expected = HashRegex().Match(await http.GetStringAsync(release.Checksum, ct)).Value.ToLowerInvariant();
            if (expected.Length != 64 || release.Digest is { } digest && !digest.Equals(expected, StringComparison.OrdinalIgnoreCase))
                return (OperationResult.Fail(L.T("Les empreintes publiées ne concordent pas : mise à jour refusée.")), null);

            using (var response = await http.GetAsync(release.Executable, HttpCompletionOption.ResponseHeadersRead, ct))
            {
                response.EnsureSuccessStatusCode();
                await using var input = await response.Content.ReadAsStreamAsync(ct);
                await using var output = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None);
                var buffer = new byte[128 * 1024];
                long total = 0;
                for (int read; (read = await input.ReadAsync(buffer, ct)) > 0;)
                {
                    total += read;
                    if (total > release.Size) return (OperationResult.Fail(L.T("Le fichier reçu est plus grand que prévu : mise à jour refusée.")), null);
                    await output.WriteAsync(buffer.AsMemory(0, read), ct);
                    progress?.Report(total * 100.0 / release.Size);
                }
            }
            if (Hash(part) != expected)
            {
                log.Error("Mise à jour refusée : empreinte SHA-256 différente.");
                return (OperationResult.Fail(L.T("Le fichier téléchargé ne correspond pas à l'empreinte publiée : il a été supprimé.")), null);
            }
            File.Move(part, file, overwrite: true);
            log.Info($"Version {release.Version} téléchargée, empreinte vérifiée.");
            return (OperationResult.Ok(L.T("Téléchargement vérifié.")), file);
        }
        catch (OperationCanceledException) { return (OperationResult.Fail(ct.IsCancellationRequested ? L.T("Téléchargement annulé.") : L.T("Le téléchargement a pris trop de temps.")), null); }
        catch (Exception e) when (e is HttpRequestException or IOException or UnauthorizedAccessException)
        {
            log.Error("Téléchargement de la mise à jour impossible", e);
            return (ProblemGuide.Fail(L.T("Téléchargement impossible"), e), null);
        }
        finally
        {
            try { File.Delete(part); } catch (IOException) { }
        }
    }

    /// <summary>Vérifie avant tout téléchargement que le programme pourra être remplacé sans droits supplémentaires.</summary>
    public static bool CanReplace(string exe)
    {
        try
        {
            using var probe = new FileStream(exe + ".essai", FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>Lance la nouvelle version, qui prendra la place de l'ancienne dès que l'application sera fermée.</summary>
    public OperationResult StartInstall(string file, string target)
    {
        try
        {
            var start = new ProcessStartInfo(file) { UseShellExecute = false };
            foreach (var a in new[] { UpdateInstaller.Argument, target, Environment.ProcessId.ToString() }) start.ArgumentList.Add(a);
            using var process = Process.Start(start);
            return process is null ? OperationResult.Fail(L.T("La mise à jour n'a pas pu démarrer.")) : OperationResult.Ok(L.T("OptiLorz va se fermer, puis se rouvrir à jour."));
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { return ProblemGuide.Fail(L.T("La mise à jour n'a pas pu démarrer"), e); }
    }

    internal static string Hash(string file)
    {
        using var stream = File.OpenRead(file);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }

    [GeneratedRegex(@"\b[0-9a-fA-F]{64}\b")]
    private static partial Regex HashRegex();
}

/// <summary>
/// Remplacement du programme, exécuté par la nouvelle version depuis le dossier de données. L'ancienne version est gardée en secours
/// et reste en place tant que l'échange n'est pas complet.
/// </summary>
public static class UpdateInstaller
{
    public const string Argument = "--installer-mise-a-jour";

    public static async Task<int> RunAsync(string[] args, AppPaths paths, IAppLog log)
    {
        if (args.Length != 3 || !int.TryParse(args[2], out var caller) || Environment.ProcessPath is not { } self) return 2;
        var target = args[1];
        if (!IsOptiLorz(target) || Path.GetFullPath(target).Equals(Path.GetFullPath(self), StringComparison.OrdinalIgnoreCase)) return 2;
        try
        {
            using var process = Process.GetProcessById(caller);
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30));
        }
        catch (ArgumentException) { /* déjà fermé */ }
        catch (TimeoutException)
        {
            log.Error("Mise à jour abandonnée : OptiLorz ne s'est pas fermé.");
            return 3;
        }
        // Le Game Booster utilise le même fichier : il remet tout en place puis libère l'EXE.
        var (boosterWasRunning, iconWasRunning) = (GameBoosterHost.IsRunning, BackgroundIcon.IsRunning);
        await Task.WhenAll(GameBoosterHost.StopAsync(), BackgroundIcon.StopAsync());
        var result = await ReplaceAsync(self, target, Path.Combine(paths.Updates, "OptiLorz-precedente.exe"), log);
        if (boosterWasRunning) TryStart(target, GameBoosterHost.Argument, log);
        else if (iconWasRunning) TryStart(target, BackgroundIcon.Argument, log);
        TryStart(target, null, log);
        return result.Success ? 0 : 1;
    }

    private static bool IsOptiLorz(string file) =>
        Path.IsPathFullyQualified(file) && File.Exists(file) && FileVersionInfo.GetVersionInfo(file).ProductName == "OptiLorz";

    private static void TryStart(string exe, string? argument, IAppLog log)
    {
        try { Process.Start(new ProcessStartInfo(exe, argument ?? "") { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe)! })?.Dispose(); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { log.Error("Relance d'OptiLorz impossible", e); }
    }

    /// <summary>Copie à côté de l'ancien fichier, contrôle, puis échange. L'ancien fichier n'est jamais supprimé avant que le nouveau soit en place.</summary>
    internal static async Task<OperationResult> ReplaceAsync(string source, string target, string backup, IAppLog log, int attempts = 30)
    {
        var fresh = target + ".nouveau";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(backup)!);
            File.Copy(target, backup, overwrite: true);
            File.Copy(source, fresh, overwrite: true);
            if (UpdateService.Hash(source) != UpdateService.Hash(fresh)) throw new IOException(L.T("la copie est incomplète"));
            for (var i = 1; ; i++)
            {
                try
                {
                    // Échange en une opération : le programme n'est jamais absent du dossier.
                    File.Move(fresh, target, overwrite: true);
                    break;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException && i < attempts) { await Task.Delay(1000); }
            }
            log.Info("Mise à jour installée. L'ancienne version est conservée dans le dossier Updates.");
            return OperationResult.Ok();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            log.Error("Mise à jour non installée, l'ancienne version reste en place", e);
            return ProblemGuide.Fail(L.T("Mise à jour non installée"), e);
        }
        finally
        {
            try { File.Delete(fresh); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }
}
