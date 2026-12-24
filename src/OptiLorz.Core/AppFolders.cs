using OptiLorz.Models;

namespace OptiLorz.Core;

public enum AppSort { Name, Size, Date }

/// <summary>Tri de la liste et recherche du dossier d'installation.</summary>
public static class AppFolders
{
    public static IReadOnlyList<InstalledApp> Sort(IEnumerable<InstalledApp> apps, AppSort sort) => sort switch
    {
        AppSort.Size => [.. apps.OrderByDescending(a => a.SizeBytes ?? -1).ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)],
        AppSort.Date => [.. apps.OrderByDescending(a => a.InstallDate ?? DateTime.MinValue).ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)],
        _ => [.. apps.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)]
    };

    /// <summary>Dossier déclaré par l'éditeur, sinon celui de l'icône ou du désinstalleur. null si aucun n'est fiable.</summary>
    public static string? Resolve(string? location, string? icon, string? uninstallCommand)
    {
        var iconFile = icon?.Trim('"', ' ');
        if (iconFile is not null && iconFile.LastIndexOf(',') is > 2 and var comma && int.TryParse(iconFile[(comma + 1)..], out _)) iconFile = iconFile[..comma].Trim('"');
        foreach (var candidate in new[] { location?.Trim('"', ' '), Parent(iconFile), Parent(AppPolicy.ParseUninstallCommand(uninstallCommand)?.File) })
            if (IsUsable(candidate)) return Path.TrimEndingDirectorySeparator(Path.GetFullPath(candidate!));
        return null;
    }

    private static string? Parent(string? file)
    {
        try { return file is not null && Path.IsPathFullyQualified(file) ? Path.GetDirectoryName(file) : null; }
        catch (ArgumentException) { return null; }
    }

    /// <summary>Écarte les dossiers partagés : le cache de Windows Installer ou System32 ne sont pas le dossier d'une application.</summary>
    private static bool IsUsable(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path) || path.StartsWith(@"\\", StringComparison.Ordinal) || !Directory.Exists(path)) return false;
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        if (Path.GetPathRoot(full)!.TrimEnd('\\').Equals(full.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) return false;
        bool Is(Environment.SpecialFolder f) => full.Equals(Environment.GetFolderPath(f), StringComparison.OrdinalIgnoreCase);
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var shared = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Package Cache");
        return !(full + "\\").StartsWith(windows + "\\", StringComparison.OrdinalIgnoreCase) && !full.StartsWith(shared, StringComparison.OrdinalIgnoreCase)
            && !Is(Environment.SpecialFolder.ProgramFiles) && !Is(Environment.SpecialFolder.ProgramFilesX86);
    }
}
