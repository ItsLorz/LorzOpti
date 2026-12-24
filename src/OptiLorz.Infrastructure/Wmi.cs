using System.Management;
using System.Runtime.InteropServices;

namespace OptiLorz.Infrastructure;

public static class Wmi
{
    public const string Cimv2 = @"\\.\root\cimv2";
    public const string Storage = @"\\.\root\Microsoft\Windows\Storage";
    public const string SecurityCenter = @"\\.\root\SecurityCenter2";
    public const string Defender = @"\\.\root\Microsoft\Windows\Defender";

    /// <summary>Renvoie une liste vide si la classe n'existe pas ou si l'accès est refusé.</summary>
    public static List<Dictionary<string, object?>> Query(string scope, string query)
    {
        var rows = new List<Dictionary<string, object?>>();
        try
        {
            using var searcher = new ManagementObjectSearcher(new ManagementScope(scope), new ObjectQuery(query),
                new System.Management.EnumerationOptions { Timeout = TimeSpan.FromSeconds(12), ReturnImmediately = true, Rewindable = false });
            foreach (var item in searcher.Get())
            {
                using (item)
                    rows.Add(item.Properties.Cast<PropertyData>().ToDictionary(p => p.Name, p => (object?)p.Value, StringComparer.OrdinalIgnoreCase));
            }
        }
        catch (Exception e) when (e is ManagementException or COMException or UnauthorizedAccessException) { /* information non disponible */ }
        return rows;
    }

    public static string Text(this Dictionary<string, object?> row, string name) => row.GetValueOrDefault(name)?.ToString()?.Trim() ?? "";

    public static long? Number(this Dictionary<string, object?> row, string name)
    {
        try { return row.GetValueOrDefault(name) is { } v ? Convert.ToInt64(v) : null; }
        catch (Exception e) when (e is FormatException or OverflowException or InvalidCastException) { return null; }
    }
}
