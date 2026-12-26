using System.Text.RegularExpressions;

namespace OptiLorz.Core;

public sealed record AppUpdate(string Name, string Id, string Current, string Available);

/// <summary>Lecture du tableau écrit par winget, l'outil officiel de Microsoft, quelle que soit la langue de Windows.</summary>
public static partial class AppUpdates
{
    /// <summary>Seul le premier tableau compte : les suivants listent des applications que winget refuse de mettre à jour d'office.</summary>
    public static IReadOnlyList<AppUpdate> Parse(string output)
    {
        var result = new List<AppUpdate>();
        var inTable = false;
        foreach (var raw in output.Split('\n'))
        {
            // La barre d'attente réécrit sa ligne : seul ce qui suit le dernier retour chariot est affiché.
            var line = raw.TrimEnd('\r', ' ');
            line = line[(line.LastIndexOf('\r') + 1)..];
            if (line.Length > 20 && line.All(c => c == '-'))
            {
                if (inTable) break;
                inTable = true;
                continue;
            }
            if (!inTable) continue;
            // Un nom coupé (« … ») dans l'identifiant ne désignerait pas l'application avec certitude.
            if (Row().Match(line) is not { Success: true } m || m.Groups["id"].Value.Contains('…')) { if (result.Count > 0 && !line.Contains("  ")) break; continue; }
            result.Add(new(m.Groups["name"].Value.Trim(), m.Groups["id"].Value, m.Groups["current"].Value, m.Groups["available"].Value));
        }
        return result;
    }

    /// <summary>OptiLorz ne remplace aucun pilote : ceux que winget connaît ne sont pas proposés.</summary>
    public static bool IsDriver(AppUpdate update) => Driver().IsMatch(update.Id) || Driver().IsMatch(update.Name);

    /// <summary>Identifiant tel que winget les définit. Toute autre forme est refusée avant d'atteindre la ligne de commande.</summary>
    public static bool IsValidId(string id) => id.Length <= 128 && Identifier().IsMatch(id);

    /// <summary>null si la mise à jour a réussi, sinon la raison en français simple.</summary>
    public static string? Explain(int code) => unchecked((uint)code) switch
    {
        0 or 0x8A15002B or 0x8A15010D => null,
        0x8A150109 => null,
        0x8A150011 => L.T("Le fichier reçu ne correspond pas à celui annoncé par l'éditeur. Par sécurité, il n'a pas été installé."),
        0x8A150101 or 0x8A150103 => L.T("L'application est ouverte. Fermez-la, puis réessayez."),
        0x8A150102 => L.T("Une autre installation est en cours. Attendez sa fin, puis réessayez."),
        0x8A150105 => L.T("Il n'y a plus assez de place sur le disque."),
        0x8A150107 => L.T("Internet n'est pas disponible."),
        0x8A15010A => L.T("Redémarrez votre PC, puis réessayez."),
        0x8A15010C or 0x800704C7 or 1602 or 1223 => L.T("Mise à jour annulée."),
        0x8A15010F => L.T("Une règle de ce PC empêche cette mise à jour."),
        3010 or 1641 => null,
        var other => L.Tf($"L'installateur de l'éditeur a échoué (code 0x{other:X}). Essayez depuis l'application elle-même.")
    };

    /// <summary>La mise à jour est installée, mais attend un redémarrage.</summary>
    public static bool NeedsRestart(int code) => unchecked((uint)code) is 0x8A150109 or 3010 or 1641;

    [GeneratedRegex(@"^(?<name>\S.*?)\s+(?<id>[^\s<>]\S*)\s+(?<current>(?:[<>] )?\S+)\s+(?<available>\S*\d\S*)$", RegexOptions.RightToLeft)] private static partial Regex Row();
    [GeneratedRegex(@"driver|pilote|chipset|firmware|\bbios\b|realtek|^nvidia\.|^amd\.|^intel\.", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)] private static partial Regex Driver();
    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._+\-]*$")] private static partial Regex Identifier();
}
