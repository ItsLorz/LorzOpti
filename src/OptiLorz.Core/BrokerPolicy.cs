using OptiLorz.Models;

namespace OptiLorz.Core;

/// <summary>
/// Liste blanche du processus élevé. Tout ce qui n'est pas explicitement permis ici est refusé :
/// un programme qui lancerait OptiLorz avec une requête forgée ne peut donc pas écrire ailleurs.
/// </summary>
public static class BrokerPolicy
{
    public static bool IsAllowed(BrokerWrite write, Func<RegistryTarget, bool> startupEntryExists, out string reason)
    {
        reason = "";
        if (write.Target.Root != RegistryRoot.LocalMachine)
        {
            reason = L.T("Seules les valeurs HKLM passent par le processus élevé.");
            return false;
        }

        var catalog = OptimizationCatalog.All.SelectMany(o => o.Writes).FirstOrDefault(w => Same(w.Target, write.Target));
        if (catalog is not null)
        {
            if (write.Value is null) return true;
            if (write.Value.AsInt() is { } v && catalog.AdminAllowed?.Contains(v) == true) return true;
            reason = L.Tf($"Valeur refusée pour {write.Target.Display}.");
            return false;
        }

        if (StartupApproval.IsApprovalPath(write.Target.Path) && !string.IsNullOrWhiteSpace(write.Target.Name))
        {
            if (!startupEntryExists(write.Target))
            {
                reason = L.T("Aucun programme de démarrage ne correspond à cette valeur.");
                return false;
            }
            if (write.Value is null || write.Value.AsBytes() is { Length: 12 }) return true;
            reason = L.T("Format de valeur de démarrage invalide.");
            return false;
        }

        reason = L.Tf($"Emplacement non autorisé : {write.Target.Display}.");
        return false;
    }

    private static bool Same(RegistryTarget a, RegistryTarget b) =>
        a.Root == b.Root && a.Path.Equals(b.Path, StringComparison.OrdinalIgnoreCase) && a.Name.Equals(b.Name, StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// Format StartupApproved, celui du Gestionnaire des tâches : 12 octets, premier octet pair = activé,
/// impair = désactivé, suivi de la date de désactivation.
/// </summary>
public static class StartupApproval
{
    private const string Base = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";
    public const string Run = Base + "Run";
    public const string Run32 = Base + "Run32";
    public const string Folder = Base + "StartupFolder";

    public static bool IsApprovalPath(string path) =>
        new[] { Run, Run32, Folder }.Contains(path, StringComparer.OrdinalIgnoreCase);

    public static bool IsEnabled(RegistryValue? value)
    {
        var bytes = value?.AsBytes();
        return bytes is not { Length: > 0 } || (bytes[0] & 1) == 0;
    }

    public static RegistryValue Build(bool enabled, DateTime utcNow)
    {
        var data = new byte[12];
        data[0] = (byte)(enabled ? 2 : 3);
        if (!enabled) BitConverter.GetBytes(utcNow.ToFileTimeUtc()).CopyTo(data, 4);
        return RegistryValue.Bytes(data);
    }
}
