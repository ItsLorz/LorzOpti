using OptiLorz.Core;
using OptiLorz.Infrastructure;
using OptiLorz.Models;

namespace OptiLorz.Services;

/// <summary>
/// Retient les températures de la dernière partie, sur ce PC seulement. Un seul fichier, remplacé à chaque partie.
/// Le jeu n'est ni ouvert ni lu : seule la carte graphique est interrogée, par Windows.
/// </summary>
public sealed class GameHeatRecorder(string file, Func<(double? Cpu, double? Gpu)> read, IAppLog log, Func<DateTimeOffset>? clock = null)
{
    private static readonly TimeSpan Shortest = TimeSpan.FromMinutes(2);
    private readonly Func<DateTimeOffset> _now = clock ?? (() => DateTimeOffset.Now);
    private string? _name;
    private DateTimeOffset _start;
    private double? _cpuMax, _gpuMax;
    private double _gpuSum;
    private int _gpuCount;

    public void Begin(string name) => (_name, _start, _cpuMax, _gpuMax, _gpuSum, _gpuCount) = (name, _now(), null, null, 0, 0);

    public void Sample()
    {
        if (_name is null) return;
        var (cpu, gpu) = read();
        if (cpu is { } c) _cpuMax = Math.Max(_cpuMax ?? c, c);
        if (gpu is not { } g) return;
        _gpuMax = Math.Max(_gpuMax ?? g, g);
        _gpuSum += g;
        _gpuCount++;
    }

    public void Finish()
    {
        if (_name is not { } name) return;
        _name = null;
        var length = _now() - _start;
        // Un lancement raté ou un simple passage par le menu n'est pas une partie.
        if (length < Shortest || _gpuMax is null && _cpuMax is null) return;
        try
        {
            JsonStore.Save(file, new LastGame(name, _start, length, _gpuMax, _gpuCount > 0 ? _gpuSum / _gpuCount : null, _cpuMax));
            // Aucun historique : la partie d'avant ne reste pas en copie de secours.
            File.Delete(file + ".bak");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { log.Warn("Températures de la partie non enregistrées : " + e.Message); }
    }
}

public static class LastGameStore
{
    /// <summary>null si aucune partie n'a été relevée, ou si le fichier est illisible : ce n'est qu'une information.</summary>
    public static LastGame? Read(string file)
    {
        try { return File.Exists(file) ? System.Text.Json.JsonSerializer.Deserialize<LastGame>(File.ReadAllText(file), JsonStore.Options) : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException) { return null; }
    }
}
