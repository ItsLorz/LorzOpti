using OptiLorz.Models;

namespace OptiLorz.Infrastructure;

/// <summary>Repère les éléments abandonnés d'un dossier temporaire. Un dossier n'est retenu que si tout son contenu est ancien.</summary>
public static class TempScanner
{
    /// <summary>Un élément modifié plus récemment peut encore servir à un programme ouvert.</summary>
    public static readonly TimeSpan MinimumAge = TimeSpan.FromHours(24);

    public static readonly EnumerationOptions Walk = new() { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
    public static readonly EnumerationOptions TopOnly = new() { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };

    public static List<CleanupFile> Scan(string root, DateTime limitUtc, CancellationToken ct = default)
    {
        var result = new List<CleanupFile>();
        foreach (var entry in new DirectoryInfo(root).EnumerateFileSystemInfos("*", TopOnly))
        {
            ct.ThrowIfCancellationRequested();
            // Dossier d'extraction des applications .NET autonomes, dont OptiLorz lui-même.
            if (entry.Name.Equals(".net", StringComparison.OrdinalIgnoreCase)) continue;
            if (entry is FileInfo file)
            {
                if (IsOld(file, limitUtc)) result.Add(new(file.FullName, file.Length));
            }
            else if (entry is DirectoryInfo directory)
            {
                // Un programme ouvert n'est jamais amputé d'une partie de ses fichiers.
                var files = directory.EnumerateFiles("*", Walk).ToList();
                if (files.Count > 0 && files.All(f => IsOld(f, limitUtc))) result.AddRange(files.Select(f => new CleanupFile(f.FullName, f.Length)));
            }
        }
        return result;
    }

    public static bool IsOld(FileInfo f, DateTime limitUtc)
    {
        try { return f.LastWriteTimeUtc < limitUtc && f.CreationTimeUtc < limitUtc; }
        catch (IOException) { return false; }
    }
}
