using System.Diagnostics;
using System.Runtime.InteropServices;

namespace OptiLorz.Infrastructure;

public interface IAppWindows
{
    /// <summary>Programmes ayant au moins une fenêtre à l'écran ou dans la barre des tâches.</summary>
    IReadOnlyList<string> List();
    /// <summary>Demande une fermeture normale, comme un clic sur la croix. Jamais d'arrêt forcé.</summary>
    void RequestClose(string path);
    bool Reopen(string path);
}

public sealed unsafe partial class AppWindows(IProcessControl processes) : IAppWindows
{
    private const uint Close = 0x0010, Owner = 4, Cloaked = 14;
    private const int ExtendedStyle = -20;
    private const long ToolWindow = 0x80;

    public IReadOnlyList<string> List() => Windows().Select(w => w.Path).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    public void RequestClose(string path)
    {
        foreach (var w in Windows().Where(w => w.Path.Equals(path, StringComparison.OrdinalIgnoreCase))) PostMessage(w.Handle, Close, 0, 0);
    }

    public bool Reopen(string path)
    {
        try
        {
            using var started = Process.Start(new ProcessStartInfo(path) { UseShellExecute = true, WindowStyle = ProcessWindowStyle.Minimized, WorkingDirectory = Path.GetDirectoryName(path) });
            return true;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or FileNotFoundException) { return false; }
    }

    private List<(nint Handle, string Path)> Windows()
    {
        var handles = new List<nint>();
        var list = GCHandle.Alloc(handles);
        try { EnumWindows(&Collect, GCHandle.ToIntPtr(list)); }
        finally { list.Free(); }
        var paths = new Dictionary<int, string?>();
        var result = new List<(nint, string)>();
        foreach (var handle in handles)
        {
            if (GetWindowThreadProcessId(handle, out var id) == 0) continue;
            if (!paths.TryGetValue((int)id, out var path)) paths[(int)id] = path = processes.Describe((int)id)?.Path;
            if (path is not null) result.Add((handle, path));
        }
        return result;
    }

    [UnmanagedCallersOnly]
    private static int Collect(nint window, nint list)
    {
        if (IsWindowVisible(window) && GetWindow(window, Owner) == 0 && GetWindowTextLength(window) > 0 && (GetWindowLongPtr(window, ExtendedStyle) & ToolWindow) == 0
            && (DwmGetWindowAttribute(window, Cloaked, out var cloaked, sizeof(int)) != 0 || cloaked == 0))
            ((List<nint>)GCHandle.FromIntPtr(list).Target!).Add(window);
        return 1;
    }

    private const string Dll = "user32.dll";
    [LibraryImport(Dll)] private static partial int EnumWindows(delegate* unmanaged<nint, nint, int> callback, nint state);
    [LibraryImport(Dll)][return: MarshalAs(UnmanagedType.Bool)] private static partial bool IsWindowVisible(nint window);
    [LibraryImport(Dll)] private static partial nint GetWindow(nint window, uint relation);
    [LibraryImport(Dll, EntryPoint = "GetWindowTextLengthW")] private static partial int GetWindowTextLength(nint window);
    [LibraryImport(Dll, EntryPoint = "GetWindowLongPtrW")] private static partial nint GetWindowLongPtr(nint window, int index);
    [LibraryImport(Dll)] private static partial uint GetWindowThreadProcessId(nint window, out uint process);
    [LibraryImport(Dll, EntryPoint = "PostMessageW")][return: MarshalAs(UnmanagedType.Bool)] private static partial bool PostMessage(nint window, uint message, nint w, nint l);
    [LibraryImport("dwmapi.dll")] private static partial int DwmGetWindowAttribute(nint window, uint attribute, out int value, int size);
}
