namespace OptiLorz.Models;

public enum AppKind { Classic, Store }

public sealed record InstalledApp
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public string Publisher { get; init; } = "";
    public string Version { get; init; } = "";
    public long? SizeBytes { get; init; }
    public DateTime? InstallDate { get; init; }
    public AppKind Kind { get; init; }
    public string? UninstallCommand { get; init; }
    public string? PackageFullName { get; init; }
    public string? IconSource { get; init; }
    public string? InstallLocation { get; init; }
    public bool IsWindowsApp { get; init; }
    public bool RunsAtStartup { get; init; }
    public bool IsProtected { get; init; }
    public string? ProtectionReason { get; init; }
    /// <summary>Explication fournie lorsque l'application est jugée potentiellement inutile.</summary>
    public string? UselessReason { get; init; }
}

public enum StartupOrigin { UserRun, MachineRun, MachineRun32, UserFolder, MachineFolder, StoreTask }

public sealed record StartupEntry
{
    public required string Name { get; init; }
    public required string DisplayName { get; init; }
    public string Publisher { get; init; } = "";
    public string Command { get; init; } = "";
    public StartupOrigin Origin { get; init; }
    public bool IsEnabled { get; init; }
    public bool IsProtected { get; init; }
    public string? ProtectionReason { get; init; }
    public required RegistryTarget ApprovalTarget { get; init; }
    public bool RequiresAdmin => ApprovalTarget.Root == RegistryRoot.LocalMachine;
}

public sealed record ScheduledTaskInfo(string Name, string Path, string Author, bool Enabled, string Trigger, string Action)
{
    public string? ProtectionReason { get; init; }
    public bool IsProtected => ProtectionReason is not null;
}

public sealed record CleanupFile(string Path, long SizeBytes);

public sealed class CleanupCategory
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Description { get; init; }
    public bool SelectedByDefault { get; init; }
    public string? Warning { get; init; }
    public string? BlockedReason { get; set; }
    /// <summary>Racines canoniques dans lesquelles la suppression est permise.</summary>
    public List<string> Roots { get; init; } = [];
    public List<CleanupFile> Files { get; init; } = [];
    public bool IsRecycleBin { get; init; }
    /// <summary>Emplacement commun au PC : son nettoyage passe par le processus administrateur.</summary>
    public bool RequiresAdmin { get; init; }
    /// <summary>Windows refuse la lecture sans autorisation : la taille est encore inconnue.</summary>
    public bool NeedsElevatedScan { get; set; }
    public long TotalBytes { get; set; }
    public int ItemCount { get; set; }
}

public sealed record CleanupResult(int Deleted, int Skipped, long FreedBytes)
{
    /// <summary>Renseigné si une partie du nettoyage n'a pas pu être lancée, par exemple une autorisation refusée.</summary>
    public string? Warning { get; init; }
}

public sealed record ScoreCriterion(string Name, string Measure, double Points, double MaxPoints, string Explanation, bool IsMeasured)
{
    public double Ratio => MaxPoints > 0 ? Points / MaxPoints : 0;
}

public sealed record ScoreReport(int? Score, IReadOnlyList<ScoreCriterion> Criteria);

public sealed record PowerSettingDifference(string Name, string Explanation, string BaseAc, string NewAc, string BaseDc, string NewDc, bool Supported)
{
    public bool SameAc => BaseAc == NewAc;
    public bool SameDc => BaseDc == NewDc;
}

public sealed class AppSettings
{
    /// <summary>« fr » ou « en ». null : pas encore choisie.</summary>
    public string? Language { get; set; }
    public string Accent { get; set; } = L.T("Violet");
    public bool Animations { get; set; } = true;
    public bool Notifications { get; set; } = true;
    public bool Sounds { get; set; } = true;
    public double BackgroundDim { get; set; } = 0.45;
    /// <summary>Copie de l'image choisie par l'utilisateur, dans le dossier de données. null : image OptiLorz.</summary>
    public string? CustomBackground { get; set; }
    /// <summary>Jeux ajoutés à la main : chemin complet ou nom de l'exécutable.</summary>
    public List<string> BoosterGames { get; set; } = [];
    /// <summary>Jeux de la liste intégrée que l'utilisateur a retirés.</summary>
    public List<string> BoosterExcluded { get; set; } = [];
    public bool BoosterRaisePriority { get; set; } = true;
    public bool BoosterSwitchPower { get; set; } = true;
    /// <summary>Freine les programmes gourmands pendant une partie.</summary>
    public bool BoosterCalmBackground { get; set; } = true;
    /// <summary>Programmes à fermer pendant une partie, choisis par l'utilisateur. Vide au départ.</summary>
    public List<string> BoosterCloseApps { get; set; } = [];
    public Guid? OptiLorzSchemeId { get; set; }
    public DateTimeOffset? LastRestorePoint { get; set; }
    /// <summary>Le raccourci du Bureau a déjà été proposé : s'il a été supprimé, il n'est jamais recréé.</summary>
    public bool ShortcutOffered { get; set; }
}

/// <summary>Températures relevées pendant la dernière partie, gardées sur ce PC seulement.</summary>
public sealed record LastGame(string Name, DateTimeOffset Start, TimeSpan Length, double? GpuMax, double? GpuAverage, double? CpuMax);

public sealed record ScheduledTaskState(string Path, string Author, string Action, bool Enabled);
