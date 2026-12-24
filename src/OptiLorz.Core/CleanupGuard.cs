namespace OptiLorz.Core;

/// <summary>Dernier rempart avant toute suppression. En cas de doute, la réponse est non.</summary>
public sealed class CleanupGuard
{
    private readonly string[] _forbidden;

    public CleanupGuard(IEnumerable<string>? forbiddenRoots = null)
    {
        _forbidden = (forbiddenRoots ?? DefaultForbiddenRoots())
            .Where(p => !string.IsNullOrWhiteSpace(p)).Select(Normalize)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private static IEnumerable<string> DefaultForbiddenRoots()
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        Environment.SpecialFolder[] known =
        [
            Environment.SpecialFolder.MyDocuments, Environment.SpecialFolder.MyPictures, Environment.SpecialFolder.MyVideos,
            Environment.SpecialFolder.MyMusic, Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.Windows,
            Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.CommonApplicationData
        ];
        return known.Select(Environment.GetFolderPath).Concat(
        [
            Path.Combine(profile, "Downloads"), Path.Combine(profile, "Saved Games"),
            Path.Combine(profile, "OneDrive"), Path.Combine(profile, "Documents")
        ]);
    }

    /// <summary>Une racine est refusée si elle est, contient ou se trouve dans un dossier protégé, ou si elle est trop proche de la racine du disque.</summary>
    public bool IsRootAllowed(string root)
    {
        if (string.IsNullOrWhiteSpace(root) || !Path.IsPathFullyQualified(root)) return false;
        var r = Normalize(root);
        if (r.StartsWith(@"\\", StringComparison.Ordinal)) return false;
        if (r.Split('\\', StringSplitOptions.RemoveEmptyEntries).Length < 4) return false;
        return !_forbidden.Any(f => IsInside(r, f) || IsInside(f, r));
    }

    /// <summary>Le chemin doit être strictement dans la racine, sans lien symbolique ni jonction en chemin.</summary>
    public bool CanDelete(string path, string root)
    {
        if (!IsRootAllowed(root) || string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path)) return false;
        var p = Normalize(path);
        var r = Normalize(root);
        if (p.Equals(r, StringComparison.OrdinalIgnoreCase) || !IsInside(p, r)) return false;

        for (var current = p; current is not null && current.Length >= r.Length; current = Path.GetDirectoryName(current))
        {
            try
            {
                if (File.GetAttributes(current).HasFlag(FileAttributes.ReparsePoint)) return false;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }
        return true;
    }

    private static string Normalize(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    private static bool IsInside(string path, string root) =>
        path.Equals(root, StringComparison.OrdinalIgnoreCase) ||
        path.StartsWith(root.EndsWith('\\') ? root : root + "\\", StringComparison.OrdinalIgnoreCase);
}
