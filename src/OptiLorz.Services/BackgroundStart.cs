using System.Diagnostics;
using OptiLorz.Core;
using OptiLorz.Infrastructure;
using OptiLorz.Models;

namespace OptiLorz.Services;

/// <summary>Processus sans fenêtre dont un seul exemplaire tourne à la fois, et qui s'arrête sur demande.</summary>
internal static class QuietProcess
{
    public static string StopName(string name) => name + ".Stop";

    public static bool IsRunning(string name)
    {
        if (!Mutex.TryOpenExisting(name, out var open)) return false;
        open.Dispose();
        return true;
    }

    public static void RequestStop(string name)
    {
        if (EventWaitHandle.TryOpenExisting(StopName(name), out var stop))
            using (stop) stop.Set();
    }

    /// <returns>Vrai si le processus est bien arrêté.</returns>
    public static async Task<bool> StopAsync(string name)
    {
        RequestStop(name);
        for (var i = 0; i < 50 && IsRunning(name); i++) await Task.Delay(100);
        return !IsRunning(name);
    }

    /// <summary>Ouvre la fenêtre d'OptiLorz, ou ramène celle qui est déjà ouverte.</summary>
    public static void OpenWindow(IAppLog log)
    {
        try { Process.Start(new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false })?.Dispose(); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { log.Error("Ouverture d'OptiLorz depuis son icône impossible", e); }
    }
}

/// <summary>
/// Lancement d'OptiLorz avec Windows, désactivé par défaut et limité au compte de l'utilisateur.
/// Il n'ouvre jamais la fenêtre : OptiLorz reste en arrière-plan, avec son icône près de l'horloge.
/// </summary>
public sealed class AutoStartService(IRegistryStore registry, IAppLog log)
{
    private const string EntryName = "OptiLorz";
    private static readonly RegistryTarget Target = new(RegistryRoot.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Run", EntryName);
    private static readonly RegistryTarget Approval = new(RegistryRoot.CurrentUser, StartupApproval.Run, EntryName);

    private static RegistryValue CommandFor(string exe) => RegistryValue.Text($"\"{exe}\" {BackgroundIcon.Argument}");

    /// <summary>Tient compte d'une désactivation faite depuis le Gestionnaire des tâches.</summary>
    public bool IsEnabled => registry.Read(Target) is not null && StartupApproval.IsEnabled(registry.Read(Approval));

    /// <summary>Si OptiLorz.exe a été déplacé, l'inscription suit son nouvel emplacement.</summary>
    public void RepairPath(string exe) => LogonEntry.Repair(registry, Target, CommandFor(exe), log);

    /// <summary>Jusqu'à la version 2.5.0, l'inscription ouvrait la fenêtre : elle est remplacée par un lancement en arrière-plan.</summary>
    /// <returns>Vrai si le démarrage de ce PC vient de changer, pour le dire à l'utilisateur.</returns>
    public bool StopOpeningWindow(string exe)
    {
        try
        {
            if (registry.Read(Target) is not { } value || AppPolicy.ParseUninstallCommand(value.Data) is not { Arguments.Length: 0 }) return false;
            registry.Write(Target, CommandFor(exe));
            log.Info("Démarrage avec Windows : OptiLorz se lance maintenant en arrière-plan, sans fenêtre.");
            return IsEnabled;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException or NotSupportedException)
        {
            log.Error("Passage au démarrage en arrière-plan impossible", e);
            return false;
        }
    }

    public void Set(bool enabled, string exe)
    {
        if (enabled)
        {
            registry.Write(Target, CommandFor(exe));
            if (!StartupApproval.IsEnabled(registry.Read(Approval))) registry.Write(Approval, StartupApproval.Build(true, DateTime.UtcNow));
        }
        else registry.Delete(Target);
        log.Info(enabled ? "Démarrage avec Windows activé, en arrière-plan." : "Démarrage avec Windows désactivé.");
    }
}

/// <summary>
/// Lancement avec Windows, sans fenêtre. Mode Jeu activé : c'est lui qui tourne. Sinon, seule l'icône près de l'horloge attend un clic.
/// </summary>
public static class BackgroundIcon
{
    public const string Argument = "--background";
    private const string InstanceName = @"Local\OptiLorz.Background";

    public static bool IsRunning => QuietProcess.IsRunning(InstanceName);
    public static void RequestStop() => QuietProcess.RequestStop(InstanceName);
    public static Task<bool> StopAsync() => QuietProcess.StopAsync(InstanceName);

    public static void Start(string exe, IAppLog log)
    {
        try { Process.Start(new ProcessStartInfo(exe, Argument) { UseShellExecute = false, CreateNoWindow = true })?.Dispose(); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { log.Error("Lancement en arrière-plan impossible", e); }
    }

    public static int Run(AppPaths paths, IAppLog log, bool isGameModeOn)
    {
        if (isGameModeOn) return GameBoosterHost.Run(paths, log);
        using var instance = new Mutex(true, InstanceName, out var isFirst);
        if (!isFirst || GameBoosterHost.IsRunning) return 0;
        using var stop = new EventWaitHandle(false, EventResetMode.ManualReset, QuietProcess.StopName(InstanceName));
        BackgroundMode.Enter();
        using var icon = new TrayIcon(() => L.T("OptiLorz : Mode Jeu désactivé"), () => TrayText.IdleMenu(() => QuietProcess.OpenWindow(log), () => stop.Set()), () => QuietProcess.OpenWindow(log));
        log.Info($"OptiLorz tourne en arrière-plan, Mode Jeu désactivé{(icon.IsShown ? "" : ", sans icône près de l'horloge")}.");
        _ = Task.Delay(TimeSpan.FromSeconds(4)).ContinueWith(_ => BackgroundMode.Rest(), TaskScheduler.Default);
        icon.WaitFor(stop);
        return 0;
    }
}
