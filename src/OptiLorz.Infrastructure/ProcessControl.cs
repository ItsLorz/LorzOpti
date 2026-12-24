using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using OptiLorz.Models;

namespace OptiLorz.Infrastructure;

/// <summary>Un processus est désigné par son numéro et son heure de démarrage : Windows réutilise les numéros.</summary>
public sealed record RunningProcess(int Id, long StartTime, string Path);

public interface IProcessControl
{
    RunningProcess? Describe(int id);
    /// <summary>null si le processus est protégé ou terminé.</summary>
    ProcessPriorityClass? GetPriority(RunningProcess process);
    bool SetPriority(RunningProcess process, ProcessPriorityClass priority);
    Task WaitForExitAsync(RunningProcess process, CancellationToken ct);
}

/// <summary>
/// Priorité d'un processus par les seules fonctions publiques de Windows. Les droits demandés se limitent aux informations de base
/// et à la priorité : jamais d'accès à la mémoire du jeu, jamais d'injection.
/// </summary>
public sealed partial class ProcessControl : IProcessControl
{
    private const uint QueryLimited = 0x1000, SetInformation = 0x0200, Synchronize = 0x00100000;

    public RunningProcess? Describe(int id)
    {
        using var handle = OpenProcess(QueryLimited, false, id);
        if (handle.IsInvalid || !GetProcessTimes(handle, out var created, out _, out _, out _)) return null;
        var buffer = new char[1024];
        var length = (uint)buffer.Length;
        return QueryFullProcessImageName(handle, 0, buffer, ref length) ? new(id, created, new string(buffer, 0, (int)length)) : null;
    }

    public ProcessPriorityClass? GetPriority(RunningProcess process)
    {
        using var handle = Open(process, QueryLimited);
        return handle is not null && GetPriorityClass(handle) is > 0 and var value ? (ProcessPriorityClass)value : null;
    }

    public bool SetPriority(RunningProcess process, ProcessPriorityClass priority)
    {
        // Temps réel peut figer Windows : jamais demandé, quel que soit l'appelant.
        if (priority == ProcessPriorityClass.RealTime) return false;
        using var handle = Open(process, QueryLimited | SetInformation);
        return handle is not null && SetPriorityClass(handle, (uint)priority) && GetPriorityClass(handle) == (uint)priority;
    }

    public async Task WaitForExitAsync(RunningProcess process, CancellationToken ct)
    {
        using var handle = Open(process, QueryLimited | Synchronize);
        if (handle is null)
        {
            // Jeu protégé : son existence est vérifiée de loin en loin.
            while (Describe(process.Id) is { } now && now.StartTime == process.StartTime) await Task.Delay(TimeSpan.FromSeconds(5), ct);
            return;
        }
        using var wait = new ManualResetEvent(false) { SafeWaitHandle = new SafeWaitHandle(handle.DangerousGetHandle(), ownsHandle: false) };
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var registration = ThreadPool.RegisterWaitForSingleObject(wait, (_, _) => done.TrySetResult(), null, Timeout.Infinite, executeOnlyOnce: true);
        await using var cancel = ct.Register(() => done.TrySetCanceled(ct));
        try { await done.Task; }
        finally { registration.Unregister(null); }
    }

    private static SafeProcessHandle? Open(RunningProcess process, uint access)
    {
        var handle = OpenProcess(access, false, process.Id);
        if (!handle.IsInvalid && GetProcessTimes(handle, out var created, out _, out _, out _) && created == process.StartTime) return handle;
        handle.Dispose();
        return null;
    }

    private const string Dll = "kernel32.dll";
    [LibraryImport(Dll, SetLastError = true)] private static partial SafeProcessHandle OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, int id);
    [LibraryImport(Dll)][return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetProcessTimes(SafeProcessHandle process, out long created, out long exited, out long kernel, out long user);
    [LibraryImport(Dll, EntryPoint = "QueryFullProcessImageNameW", StringMarshalling = StringMarshalling.Utf16)][return: MarshalAs(UnmanagedType.Bool)] private static partial bool QueryFullProcessImageName(SafeProcessHandle process, uint flags, [Out] char[] name, ref uint size);
    [LibraryImport(Dll)] private static partial uint GetPriorityClass(SafeProcessHandle process);
    [LibraryImport(Dll)][return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetPriorityClass(SafeProcessHandle process, uint priority);
}

public interface IPowerSwitch
{
    Guid GetActive();
    IReadOnlyList<PowerSchemeInfo> List();
    void SetActive(Guid scheme);
}

public sealed class PowerSwitch : IPowerSwitch
{
    public Guid GetActive() => PowerSchemes.GetActive();
    public IReadOnlyList<PowerSchemeInfo> List() => PowerSchemes.List();
    public void SetActive(Guid scheme) => PowerSchemes.SetActive(scheme);
}
