using System.Text.Json.Serialization;

namespace OptiLorz.Models;

public enum RegistryRoot { CurrentUser, LocalMachine }

public enum RegistryDataType { DWord, String, ExpandString, Binary }

public sealed record RegistryTarget(RegistryRoot Root, string Path, string Name)
{
    [JsonIgnore]
    public string Display => $"{(Root == RegistryRoot.CurrentUser ? "HKCU" : "HKLM")}\\{Path}\\{Name}";
}

/// <summary>Valeur sérialisable : DWord en décimal, Binary en Base64, texte brut sinon.</summary>
public sealed record RegistryValue(RegistryDataType Type, string Data)
{
    public static RegistryValue DWord(int value) => new(RegistryDataType.DWord, value.ToString(System.Globalization.CultureInfo.InvariantCulture));
    public static RegistryValue Text(string value) => new(RegistryDataType.String, value);
    public static RegistryValue Bytes(byte[] value) => new(RegistryDataType.Binary, Convert.ToBase64String(value));

    public int? AsInt() => Type == RegistryDataType.DWord && int.TryParse(Data, out var i) ? i : null;
    public byte[]? AsBytes() => Type == RegistryDataType.Binary ? Convert.FromBase64String(Data) : null;

    public override string ToString() => Type switch
    {
        RegistryDataType.Binary => BitConverter.ToString(Convert.FromBase64String(Data)).Replace('-', ' '),
        _ => Data
    };
}

public enum RiskLevel { Safe, Advanced, NotRecommended }

public enum OptimizationState { NotApplied, Applied, Unsupported, Unknown }

public enum RestartNeed { None, SignOut, Reboot }

public enum ChangeKind { Registry, PowerActivation, PowerSchemeCreation, Cleanup, Uninstall, ScheduledTask, NvidiaProfile, RadeonSetting }

public enum RecordStatus { Pending, Applied, Restored, Failed }

public sealed class RegistryChangeItem
{
    public required RegistryTarget Target { get; init; }
    public required string Label { get; init; }
    /// <summary>null : la valeur n'existait pas avant la modification.</summary>
    public RegistryValue? Before { get; init; }
    public required RegistryValue After { get; init; }
}

public sealed class PowerChangeItem
{
    public Guid SchemeId { get; init; }
    public string SchemeName { get; init; } = "";
    public Guid PreviousSchemeId { get; init; }
    public string PreviousSchemeName { get; init; } = "";
}

/// <summary>État d'une tâche planifiée avant modification.</summary>
public sealed record TaskChangeItem(string Path, bool WasEnabled, bool Enabled);

/// <summary>Réglage d'un profil de jeu NVIDIA. Previous = null : le profil suivait la valeur par défaut du pilote.</summary>
/// <param name="Setting">Identifiant NVIDIA. Les sauvegardes antérieures à la 2.5 ne concernaient que l'alimentation.</param>
public sealed record NvidiaChangeItem(string Executable, string ProfileName, uint? Previous, uint Value, uint Setting = 0x1057EB71);

/// <summary>Réglage d'une carte Radeon, valable pour tous les jeux.</summary>
public sealed record RadeonChangeItem(int Gpu, string GpuName, string Setting, bool PreviousOn, int PreviousLevel, bool On, int Level);

/// <summary>Une entrée du journal des modifications, suffisante à elle seule pour annuler l'opération.</summary>
public sealed class ChangeRecord
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public required string SourceId { get; init; }
    public required string Title { get; init; }
    public string Group { get; init; } = "";
    public ChangeKind Kind { get; init; }
    public DateTimeOffset Date { get; init; } = DateTimeOffset.Now;
    public DateTimeOffset? RestoredAt { get; set; }
    public RecordStatus Status { get; set; } = RecordStatus.Pending;
    public string? Note { get; set; }
    public List<RegistryChangeItem> Registry { get; init; } = [];
    public PowerChangeItem? Power { get; init; }
    public TaskChangeItem? Task { get; init; }
    public NvidiaChangeItem? Nvidia { get; init; }
    public RadeonChangeItem? Radeon { get; init; }

    [JsonIgnore]
    public bool IsReversible => Kind is not (ChangeKind.Cleanup or ChangeKind.Uninstall);
}

/// <summary>Modification prête à être confirmée par l'utilisateur, puis appliquée.</summary>
public sealed record PlannedChange(string SourceId, string Title, string Group, RiskLevel Risk, IReadOnlyList<PlannedRegistryWrite> Writes);

public sealed record PlannedRegistryWrite(RegistryTarget Target, string Label, RegistryValue? Current, RegistryValue Desired, string CurrentText, string DesiredText);

/// <summary>Cause d'un échec, lorsqu'elle est connue. Sert à l'expliquer et à proposer une solution.</summary>
public enum ProblemKind
{
    None,
    RestoreOff, RestorePolicy, RestoreMissing, RestoreService, RestoreSpace, RestoreBusy, RestoreSafeMode, RestoreNotListed, RestoreUnknown,
    AdminRefused, AdminSilent, AccessDenied, DiskFull, FileBusy, NoNetwork, TimedOut, Blocked, Changed, NotKept, Unexpected
}

public sealed record OperationResult(bool Success, string Message)
{
    public ProblemKind Problem { get; init; }
    public string? Code { get; init; }
    public static OperationResult Ok(string message = "") => new(true, message);
    public static OperationResult Fail(string message, ProblemKind problem = ProblemKind.None, string? code = null) => new(false, message) { Problem = problem, Code = code };
}

// --- Échanges avec le processus élevé -------------------------------------------------

/// <summary>Value = null demande la suppression de la valeur (retour à un état où elle n'existait pas).</summary>
public sealed record BrokerWrite(RegistryTarget Target, RegistryValue? Value);

public sealed record BrokerTaskWrite(string Path, bool Enabled);

/// <summary>Analyse (Delete = false) ou nettoyage des seuls dossiers communs au PC connus d'OptiLorz, désignés par leur identifiant.</summary>
public sealed record BrokerCleanup(bool Delete, List<string> Categories, DateTime OlderThanUtc);

public sealed record BrokerRequest(bool CreateRestorePoint, string RestorePointName, List<BrokerWrite> Writes)
{
    public List<BrokerTaskWrite> Tasks { get; init; } = [];
    public BrokerCleanup? Cleanup { get; init; }
    /// <summary>Lettre du volume SSD à optimiser (TRIM), sans défragmentation.</summary>
    public char? TrimVolume { get; init; }
}

public sealed record BrokerResponse(bool Success, bool RestorePointReady, string Message)
{
    public ProblemKind Problem { get; init; }
    public string? Code { get; init; }
    public OperationResult ToFailure() => OperationResult.Fail(Message, Problem, Code);
    public static BrokerResponse From(OperationResult r, bool pointReady = false) => new(r.Success, pointReady, r.Message) { Problem = r.Problem, Code = r.Code };
    public List<CleanupCategory> Categories { get; init; } = [];
    public CleanupResult? Cleaned { get; init; }
}
