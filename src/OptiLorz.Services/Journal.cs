using OptiLorz.Core;
using OptiLorz.Infrastructure;
using OptiLorz.Models;

namespace OptiLorz.Services;

public sealed class SettingsService
{
    private readonly string _path;
    private readonly IAppLog _log;

    public SettingsService(AppPaths paths, IAppLog log)
    {
        _path = paths.SettingsFile;
        _log = log;
        Current = JsonStore.Load<AppSettings>(_path, out var damaged) ?? new();
        Current.Language ??= L.Language;
        if (damaged) log.Warn("Paramètres illisibles : valeurs par défaut utilisées.");
    }

    public AppSettings Current { get; }

    /// <summary>
    /// À appeler avant d'afficher le moindre texte. Une installation déjà en service reste en français, la seule langue des versions
    /// précédentes ; une nouvelle suit la langue de Windows.
    /// </summary>
    public static void UseLanguage(string? file = null)
    {
        file ??= Path.Combine(AppPaths.DefaultRoot, AppPaths.SettingsName);
        try { L.Start(File.Exists(file) ? JsonStore.Load<AppSettings>(file, out _)?.Language ?? L.French : null); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { L.Start(null); }
    }

    public void Save()
    {
        try { JsonStore.Save(_path, Current); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _log.Error(L.T("Enregistrement des paramètres impossible"), e); }
    }

    public bool HasRecentRestorePoint => Current.LastRestorePoint is { } d && DateTimeOffset.Now - d < TimeSpan.FromHours(24);
}

/// <summary>Journal persistant des modifications. C'est la sauvegarde qui permet chaque retour en arrière.</summary>
public sealed class JournalService
{
    private readonly string _path;
    private readonly Lock _gate = new();
    private readonly List<ChangeRecord> _records;

    public JournalService(AppPaths paths, IAppLog log)
    {
        _path = paths.JournalFile;
        // Première ouverture de la version 2 : les sauvegardes des versions 1.x sont reprises, l'ancien fichier reste en place.
        var migrate = !File.Exists(_path) && !File.Exists(_path + ".bak") && File.Exists(paths.LegacyJournalFile);
        var source = migrate ? paths.LegacyJournalFile : _path;
        var loaded = JsonStore.Load<List<ChangeRecord>>(source, out var damaged);
        if (damaged)
        {
            // Le fichier abîmé est mis de côté, jamais écrasé : il contient peut-être encore des valeurs d'origine.
            var aside = $"{source}.illisible-{DateTime.Now:yyyyMMdd-HHmmss}";
            try { File.Copy(source, aside, overwrite: false); } catch (IOException) { }
            log.Error($"Journal illisible, copie conservée : {aside}");
            WasDamaged = true;
        }
        _records = loaded ?? [];
        if (migrate && loaded is not null)
        {
            JsonStore.Save(_path, _records);
            log.Info($"Sauvegardes de la version précédente reprises : {_records.Count} entrées.");
        }
    }

    public bool WasDamaged { get; }
    public event Action? Changed;

    public IReadOnlyList<ChangeRecord> All
    {
        get { lock (_gate) return _records.OrderByDescending(r => r.Date).ToList(); }
    }

    /// <summary>Modifications actives, la plus récente en premier.</summary>
    public IReadOnlyList<ChangeRecord> Active => All.Where(r => r.IsReversible && r.Status is RecordStatus.Applied or RecordStatus.Pending).ToList();

    /// <summary>Enregistre puis relit le fichier. Lève une exception si la sauvegarde n'est pas garantie.</summary>
    public void Add(IEnumerable<ChangeRecord> records)
    {
        var added = records.ToList();
        lock (_gate)
        {
            _records.AddRange(added);
            try
            {
                JsonStore.Save(_path, _records);
                var check = JsonStore.Load<List<ChangeRecord>>(_path, out _);
                if (check is null || !added.All(a => check.Any(c => c.Id == a.Id && c.Registry.SequenceEqual(a.Registry, SameItem) && c.Task == a.Task && c.Nvidia == a.Nvidia && c.Radeon == a.Radeon)))
                    throw new IOException(L.T("La sauvegarde relue ne correspond pas aux valeurs enregistrées."));
            }
            catch
            {
                _records.RemoveAll(added.Contains);
                throw;
            }
        }
        Changed?.Invoke();
    }

    private static readonly IEqualityComparer<RegistryChangeItem> SameItem = EqualityComparer<RegistryChangeItem>.Create(
        (x, y) => x?.Target == y?.Target && x?.Before == y?.Before && x?.After == y?.After, i => i.Target.GetHashCode());

    public void Update()
    {
        lock (_gate) JsonStore.Save(_path, _records);
        Changed?.Invoke();
    }
}
