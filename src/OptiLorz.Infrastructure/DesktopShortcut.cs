using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;

namespace OptiLorz.Infrastructure;

/// <summary>Raccourci « OptiLorz » sur le Bureau de l'utilisateur. Un fichier du même nom créé par quelqu'un d'autre n'est jamais remplacé.</summary>
public sealed class DesktopShortcut(string? folder = null)
{
    private readonly string _folder = folder ?? Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
    private string File => Path.Combine(_folder, "OptiLorz.lnk");

    public bool Exists => IsOurs(Target());
    public event Action? Changed;

    /// <summary>Le programme est déjà sur le Bureau : un raccourci ferait doublon.</summary>
    public bool IsUseless(string exe) => string.Equals(Path.GetDirectoryName(Path.GetFullPath(exe)), Path.GetFullPath(_folder).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

    public void Create(string exe)
    {
        if (_folder.Length == 0 || !Directory.Exists(_folder)) throw new IOException(L.T("Le dossier du Bureau est introuvable."));
        if (System.IO.File.Exists(File) && !Exists) throw new IOException(L.T("Un autre fichier « OptiLorz » se trouve déjà sur le Bureau."));
        var link = (IShellLink)new ShellLink();
        try
        {
            link.SetPath(exe);
            link.SetWorkingDirectory(Path.GetDirectoryName(exe)!);
            link.SetIconLocation(exe, 0);
            link.SetDescription(L.T("Optimiser et surveiller votre PC de jeu"));
            ((IPersistFile)link).Save(File, true);
        }
        catch (COMException e) { throw new IOException(string.IsNullOrWhiteSpace(e.Message) ? L.T("Windows a refusé le raccourci.") : e.Message, e.HResult); }
        finally { Marshal.FinalReleaseComObject(link); }
        Changed?.Invoke();
    }

    /// <summary>Supprime le raccourci seulement. Le programme reste en place.</summary>
    public void Remove()
    {
        if (Exists) System.IO.File.Delete(File);
        Changed?.Invoke();
    }

    /// <summary>Après un déplacement ou une version plus récente, le raccourci existant suit le programme. Il n'est jamais recréé.</summary>
    public bool Repair(string exe)
    {
        if (Target() is not { } target || !IsOurs(target) || target.Equals(exe, StringComparison.OrdinalIgnoreCase)) return false;
        if (System.IO.File.Exists(target) && Version(target) >= Version(exe)) return false;
        Create(exe);
        return true;
    }

    private static Version Version(string file) => System.Version.TryParse(FileVersionInfo.GetVersionInfo(file).FileVersion, out var v) ? v : new();
    private static bool IsOurs(string? target) => target is not null && Path.GetFileName(target).StartsWith("OptiLorz", StringComparison.OrdinalIgnoreCase) && target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);

    public string? Target()
    {
        if (!System.IO.File.Exists(File)) return null;
        var link = (IShellLink)new ShellLink();
        try
        {
            ((IPersistFile)link).Load(File, 0);
            var path = new StringBuilder(1024);
            link.GetPath(path, path.Capacity, 0, 4); // chemin brut, sans recherche du fichier
            return path.Length == 0 ? null : Environment.ExpandEnvironmentVariables(path.ToString());
        }
        catch (Exception e) when (e is COMException or IOException or UnauthorizedAccessException) { return null; }
        finally { Marshal.FinalReleaseComObject(link); }
    }

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")] private class ShellLink;

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
    private interface IShellLink
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int length, nint data, uint flags);
        void GetIDList(out nint list);
        void SetIDList(nint list);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder name, int length);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string name);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder folder, int length);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string folder);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder arguments, int length);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string arguments);
        void GetHotkey(out short key);
        void SetHotkey(short key);
        void GetShowCmd(out int command);
        void SetShowCmd(int command);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder icon, int length, out int index);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string icon, int index);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, uint reserved);
        void Resolve(nint window, uint flags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
    }
}
