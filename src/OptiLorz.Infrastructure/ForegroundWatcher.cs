using System.Runtime.InteropServices;

namespace OptiLorz.Infrastructure;

/// <summary>Windows prévient lorsque la fenêtre active change : aucune surveillance en boucle. Rien n'est injecté dans les autres programmes.</summary>
public sealed unsafe partial class ForegroundWatcher : IDisposable
{
    private const uint ForegroundEvent = 3, OutOfContext = 0, SkipOwnProcess = 2, Quit = 0x0012;

    [StructLayout(LayoutKind.Sequential)] private struct Message { public nint Window; public uint Id; public nint W, L; public uint Time; public int X, Y; public uint Private; }
    private delegate void EventProc(nint hook, uint type, nint window, int objectId, int childId, uint thread, uint time);

    private readonly Action<int> _changed;
    private readonly EventProc _callback;
    private readonly Thread _thread;
    private uint _threadId;

    /// <param name="changed">Reçoit le numéro du processus au premier plan, sur le fil de surveillance.</param>
    public ForegroundWatcher(Action<int> changed)
    {
        _changed = changed;
        // Le délégué est conservé dans un champ : Windows l'appelle tant que la surveillance dure.
        _callback = (_, _, window, _, _, _, _) => Report(window);
        using var ready = new ManualResetEventSlim();
        _thread = new Thread(() => Listen(ready)) { IsBackground = true, Name = "OptiLorz premier plan" };
        _thread.Start();
        ready.Wait();
    }

    private void Listen(ManualResetEventSlim ready)
    {
        _threadId = GetCurrentThreadId();
        // Crée la file de messages avant que Dispose puisse y écrire.
        PeekMessage(out _, 0, 0, 0, 0);
        var hook = SetWinEventHook(ForegroundEvent, ForegroundEvent, 0, Marshal.GetFunctionPointerForDelegate(_callback), 0, 0, OutOfContext | SkipOwnProcess);
        ready.Set();
        Report(GetForegroundWindow());
        while (GetMessage(out var message, 0, 0, 0) > 0) DispatchMessage(in message);
        if (hook != 0) UnhookWinEvent(hook);
    }

    private void Report(nint window)
    {
        if (window != 0 && GetWindowThreadProcessId(window, out var process) != 0 && process != 0) _changed((int)process);
    }

    public void Dispose()
    {
        PostThreadMessage(_threadId, Quit, 0, 0);
        if (Thread.CurrentThread != _thread) _thread.Join(TimeSpan.FromSeconds(2));
    }

    private const string Dll = "user32.dll";
    [LibraryImport(Dll)] private static partial nint SetWinEventHook(uint first, uint last, nint module, nint callback, uint process, uint thread, uint flags);
    [LibraryImport(Dll)][return: MarshalAs(UnmanagedType.Bool)] private static partial bool UnhookWinEvent(nint hook);
    [LibraryImport(Dll)] private static partial nint GetForegroundWindow();
    [LibraryImport(Dll)] private static partial uint GetWindowThreadProcessId(nint window, out uint process);
    [LibraryImport(Dll, EntryPoint = "GetMessageW")] private static partial int GetMessage(out Message message, nint window, uint min, uint max);
    [LibraryImport(Dll, EntryPoint = "PeekMessageW")] private static partial int PeekMessage(out Message message, nint window, uint min, uint max, uint remove);
    [LibraryImport(Dll, EntryPoint = "DispatchMessageW")] private static partial nint DispatchMessage(in Message message);
    [LibraryImport(Dll, EntryPoint = "PostThreadMessageW")] private static partial int PostThreadMessage(uint thread, uint message, nint w, nint l);
    [LibraryImport("kernel32.dll")] private static partial uint GetCurrentThreadId();
}
