using System.Runtime.InteropServices;
using OptiLorz.Core;
using OptiLorz.Models;

namespace OptiLorz.Infrastructure;

/// <summary>Planificateur de tâches, par son interface COM officielle. Une tâche peut être activée ou désactivée, jamais supprimée.</summary>
public static class ScheduledTasks
{
    public static ScheduledTaskState? Read(string path) => With(path, task =>
    {
        var action = "";
        foreach (dynamic a in task.Definition.Actions)
            if ((int)a.Type == 0) { action = (string)a.Path; break; }
        return new ScheduledTaskState((string)task.Path, (string?)task.Definition.RegistrationInfo.Author ?? "", action, (bool)task.Enabled);
    });

    public static void SetEnabled(string path, bool enabled)
    {
        _ = With(path, task =>
        {
            task.Enabled = enabled;
            return "";
        }) ?? throw new IOException(L.T("Cette tâche planifiée n'existe plus."));
    }

    private static T? With<T>(string path, Func<dynamic, T> use) where T : class
    {
        if (Type.GetTypeFromProgID("Schedule.Service") is not { } type || Activator.CreateInstance(type) is not { } instance) return null;
        try
        {
            dynamic service = instance;
            service.Connect();
            var cut = path.LastIndexOf('\\');
            if (cut < 0) return null;
            return use(service.GetFolder(cut == 0 ? "\\" : path[..cut]).GetTask(path[(cut + 1)..]));
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return null; }
        finally { Marshal.FinalReleaseComObject(instance); }
    }
}

public sealed class TaskStore : ITaskStore
{
    public ScheduledTaskState? Read(string path) => ScheduledTasks.Read(path);
}
