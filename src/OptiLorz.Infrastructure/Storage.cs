using System.Runtime.InteropServices;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Win32;
using OptiLorz.Core;
using OptiLorz.Models;

// Les DLL système ne sont jamais cherchées dans le dossier de l'exécutable.
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace OptiLorz.Infrastructure;

public sealed class AppPaths
{
    public const string SettingsName = "parametres.json";
    public static string DefaultRoot => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OptiLorz");

    public AppPaths(string? root = null)
    {
        Root = root ?? DefaultRoot;
        Logs = Path.Combine(Root, "Logs");
        Backups = Path.Combine(Root, "Backups");
        Directory.CreateDirectory(Logs);
        Directory.CreateDirectory(Backups);
    }

    public string Root { get; }
    public string Logs { get; }
    public string Backups { get; }
    /// <summary>Valeurs d'origine de chaque réglage modifié : c'est ce fichier qui permet toutes les restaurations.</summary>
    public string JournalFile => Path.Combine(Backups, "backup_state.json");
    /// <summary>Journal des versions 1.x, repris au premier lancement puis laissé intact.</summary>
    public string LegacyJournalFile => Path.Combine(Backups, "modifications.json");
    public string BoosterStateFile => Path.Combine(Root, "game_booster_state.json");
    public string LastGameFile => Path.Combine(Root, "derniere-partie.json");
    public string Updates => Path.Combine(Root, "Updates");
    public string SettingsFile => Path.Combine(Root, SettingsName);
}

public sealed class FileLog : IAppLog
{
    private readonly Lock _gate = new();
    private readonly string _directory;

    public FileLog(string directory)
    {
        _directory = directory;
        try
        {
            foreach (var old in new DirectoryInfo(directory).GetFiles("optilorz-*.log").OrderByDescending(f => f.Name).Skip(14)) old.Delete();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* la rotation n'est pas critique */ }
    }

    public void Info(string message) => Append("INFO", message);
    public void Warn(string message) => Append("ATTENTION", message);
    public void Error(string message, Exception? exception = null) => Append("ERREUR", exception is null ? message : $"{message} | {exception.GetType().Name}: {exception.Message}");

    public string ReadAll()
    {
        lock (_gate)
        {
            var sb = new StringBuilder();
            foreach (var file in Directory.GetFiles(_directory, "optilorz-*.log").Order()) sb.Append(File.ReadAllText(file));
            return sb.ToString();
        }
    }

    private void Append(string level, string message)
    {
        lock (_gate)
        {
            try
            {
                File.AppendAllText(Path.Combine(_directory, $"optilorz-{DateTime.Now:yyyy-MM-dd}.log"),
                    $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [{level}] {message.ReplaceLineEndings(" ")}{Environment.NewLine}", Encoding.UTF8);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* un journal indisponible ne doit pas bloquer l'application */ }
        }
    }
}

/// <summary>Écriture atomique : fichier temporaire vidé sur disque, puis remplacement avec conservation de la version précédente.</summary>
public static class JsonStore
{
    public static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() }
    };

    public static void Save<T>(string path, T value) => Save(path, value, Thread.Sleep);

    internal static void Save<T>(string path, T value, Action<int> wait)
    {
        var temp = path + ".tmp";
        using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(stream, value, Options);
            stream.Flush(flushToDisk: true);
        }
        // Un antivirus, l'indexation ou un autre processus OptiLorz peut lire le fichier à cet instant : on réessaie environ 0,6 s.
        for (var delay = 10; ; delay *= 2)
        {
            try
            {
                if (File.Exists(path)) File.Replace(temp, path, path + ".bak", ignoreMetadataErrors: true);
                else File.Move(temp, path);
                return;
            }
            catch (Exception e) when (delay <= 320 && (e is IOException or UnauthorizedAccessException)) { wait(delay); }
        }
    }

    /// <summary>Lecture qui n'empêche pas un autre processus OptiLorz de remplacer le fichier.</summary>
    private static string Read(string path)
    {
        using var reader = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
        return reader.ReadToEnd();
    }

    /// <summary>Charge le fichier, ou sa copie de secours s'il est illisible. damaged vaut true si aucun des deux n'est exploitable.</summary>
    public static T? Load<T>(string path, out bool damaged) where T : class
    {
        damaged = false;
        foreach (var candidate in new[] { path, path + ".bak" })
        {
            if (!File.Exists(candidate)) continue;
            try
            {
                if (JsonSerializer.Deserialize<T>(Read(candidate), Options) is { } value)
                {
                    damaged = false;
                    return value;
                }
                damaged = true;
            }
            catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
            {
                damaged = true;
            }
        }
        return null;
    }
}

public sealed class RegistryStore : IRegistryStore
{
    public RegistryValue? Read(RegistryTarget target)
    {
        using var root = Open(target.Root);
        using var key = root.OpenSubKey(target.Path, writable: false);
        var value = key?.GetValue(target.Name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        if (value is null) return null;
        return key!.GetValueKind(target.Name) switch
        {
            RegistryValueKind.DWord => RegistryValue.DWord((int)value),
            RegistryValueKind.String => RegistryValue.Text((string)value),
            RegistryValueKind.ExpandString => new(RegistryDataType.ExpandString, (string)value),
            RegistryValueKind.Binary => RegistryValue.Bytes((byte[])value),
            var kind => throw new NotSupportedException(L.Tf($"Le type {kind} de {target.Display} ne peut pas être sauvegardé."))
        };
    }

    public void Write(RegistryTarget target, RegistryValue value)
    {
        using var root = Open(target.Root);
        using var key = root.CreateSubKey(target.Path, writable: true) ?? throw new IOException(L.Tf($"Impossible d'ouvrir {target.Display}."));
        switch (value.Type)
        {
            case RegistryDataType.DWord: key.SetValue(target.Name, int.Parse(value.Data, System.Globalization.CultureInfo.InvariantCulture), RegistryValueKind.DWord); break;
            case RegistryDataType.String: key.SetValue(target.Name, value.Data, RegistryValueKind.String); break;
            case RegistryDataType.ExpandString: key.SetValue(target.Name, value.Data, RegistryValueKind.ExpandString); break;
            case RegistryDataType.Binary: key.SetValue(target.Name, value.AsBytes()!, RegistryValueKind.Binary); break;
        }
    }

    public void Delete(RegistryTarget target)
    {
        using var root = Open(target.Root);
        using var key = root.OpenSubKey(target.Path, writable: true);
        key?.DeleteValue(target.Name, throwOnMissingValue: false);
    }

    private static RegistryKey Open(RegistryRoot root) =>
        RegistryKey.OpenBaseKey(root == RegistryRoot.CurrentUser ? RegistryHive.CurrentUser : RegistryHive.LocalMachine, RegistryView.Registry64);
}
