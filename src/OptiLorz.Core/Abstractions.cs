using OptiLorz.Models;

namespace OptiLorz.Core;

/// <summary>Accès au registre. Read renvoie null si la valeur n'existe pas et lève une exception si elle n'est pas sauvegardable.</summary>
public interface IRegistryStore
{
    RegistryValue? Read(RegistryTarget target);
    void Write(RegistryTarget target, RegistryValue value);
    void Delete(RegistryTarget target);
}

/// <summary>Exécute, dans un processus élevé temporaire, les seules opérations autorisées par <see cref="BrokerPolicy"/>.</summary>
public interface IElevationBroker
{
    Task<BrokerResponse> ExecuteAsync(BrokerRequest request, CancellationToken ct = default);
}

public interface IAppLog
{
    void Info(string message);
    void Warn(string message);
    void Error(string message, Exception? exception = null);
}

public sealed record SystemContext(int Build, ulong RamBytes, bool HasBattery, bool OnlyIntegratedGpu)
{
    public bool IsWindows11 => Build >= 22000;
}

/// <summary>Lecture seule : l'activation d'une tâche passe par le processus administrateur.</summary>
public interface ITaskStore
{
    ScheduledTaskState? Read(string path);
}

/// <param name="Values">Les réglages de <see cref="NvidiaSettings.All"/> pour ce jeu.</param>
public sealed record NvidiaProfileState(string Name, IReadOnlyDictionary<uint, NvidiaValue> Values)
{
    public uint? Own(uint setting) => Values.GetValueOrDefault(setting)?.Own;
    public uint? Effective(uint setting) => Values.GetValueOrDefault(setting)?.Effective;
}

public interface INvidiaProfiles
{
    bool IsAvailable { get; }
    /// <summary>null si le pilote ne connaît pas ce jeu.</summary>
    NvidiaProfileState? Find(string executable);
    /// <summary>null rend la valeur prévue par NVIDIA. Seuls les réglages connus d'OptiLorz sont acceptés.</summary>
    void Write(string executable, IReadOnlyDictionary<uint, uint?> values);
    /// <summary>G-Sync actif sur l'écran principal. null si le pilote ne le dit pas.</summary>
    bool? HasVariableRefresh();
}

public interface IRadeonDriver
{
    /// <summary>null sans carte Radeon ou sans pilote compatible.</summary>
    RadeonState? Read(int? gpu = null);
    void Write(int gpu, RadeonSetting setting, RadeonValue value);
}
