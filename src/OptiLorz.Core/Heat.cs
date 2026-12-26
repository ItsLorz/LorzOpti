using System.Buffers.Binary;

namespace OptiLorz.Core;

public enum HeatPart { Cpu, Gpu, Disk }
public enum HeatLevel { Unknown, Normal, Warm, Hot }

/// <summary>Seuils volontairement prudents : ils servent à prévenir, pas à inquiéter.</summary>
public static class Heat
{
    /// <param name="warning">Limite annoncée par le SSD lui-même. Elle remplace le seuil général.</param>
    public static HeatLevel Judge(HeatPart part, double? celsius, double? warning = null)
    {
        if (celsius is not { } t) return HeatLevel.Unknown;
        var (warm, hot) = part switch
        {
            HeatPart.Cpu => (85.0, 95.0),
            HeatPart.Gpu => (80.0, 88.0),
            _ => warning is > 40 and < 120 ? (warning.Value - 10, warning.Value) : (60.0, 70.0)
        };
        return t >= hot ? HeatLevel.Hot : t >= warm ? HeatLevel.Warm : HeatLevel.Normal;
    }

    public static string Word(HeatLevel level) => level switch { HeatLevel.Normal => L.T("Normale"), HeatLevel.Warm => L.T("Élevée"), HeatLevel.Hot => L.T("Trop chaude"), _ => L.T("Non lisible") };

    public static string Advice(HeatPart part, HeatLevel level) => (part, level) switch
    {
        (_, HeatLevel.Normal) => L.T("Tout va bien."),
        (HeatPart.Cpu, HeatLevel.Warm) => L.T("Acceptable en plein jeu. Au repos, dépoussiérez le ventilateur et vérifiez que l'air circule."),
        (HeatPart.Cpu, HeatLevel.Hot) => L.T("Le processeur risque de ralentir pour se protéger. Dépoussiérez-le, et faites vérifier le ventilateur et la pâte thermique."),
        (HeatPart.Gpu, HeatLevel.Warm) => L.T("Acceptable en plein jeu. Limiter les images par seconde à la fréquence de l'écran fait baisser la chaleur."),
        (HeatPart.Gpu, HeatLevel.Hot) => L.T("La carte risque de ralentir pour se protéger. Dépoussiérez les ventilateurs et dégagez l'entrée d'air du boîtier."),
        (HeatPart.Disk, HeatLevel.Warm) => L.T("Habituel pendant une grosse copie. Le SSD ralentira s'il chauffe encore."),
        (HeatPart.Disk, HeatLevel.Hot) => L.T("Le SSD ralentit pour se protéger. Un petit dissipateur et un meilleur flux d'air suffisent en général."),
        _ => ""
    };
}

/// <summary>
/// Beaucoup de cartes mères annoncent une température figée et fausse. Un capteur n'est cru qu'après l'avoir vu bouger.
/// </summary>
public sealed class ZoneFilter
{
    private double? _first;
    private bool _alive;

    public double? Accept(double? celsius)
    {
        if (celsius is not (> 25 and < 115) || celsius is not { } t) return null;
        _first ??= t;
        _alive |= Math.Abs(t - _first.Value) >= 1;
        return _alive ? t : null;
    }
}

/// <summary>
/// Température du processeur publiée par un logiciel de surveillance que l'utilisateur a lui-même ouvert.
/// Le contenu vient d'un autre programme : chaque taille est vérifiée avant lecture.
/// </summary>
public static class SharedHeat
{
    /// <summary>Core Temp, d'après la structure publiée sur alcpu.com. Cœur le plus chaud, en °C.</summary>
    public static double? ParseCoreTemp(ReadOnlySpan<byte> data)
    {
        const int tjMax = 1024, coreCount = 1536, cpuCount = 1540, temperatures = 1544, fahrenheit = 2684, delta = 2685;
        if (data.Length <= delta) return null;
        uint cores = U32(data, coreCount), cpus = U32(data, cpuCount);
        if (cores is 0 or > 256 || cpus is 0 or > 128 || cores * cpus > 256) return null;
        double? best = null;
        for (var i = 0; i < cores * cpus; i++)
        {
            double t = F32(data, temperatures + i * 4);
            if (data[delta] != 0) t = U32(data, tjMax + (int)(i / cores) * 4) - t;
            if (data[fahrenheit] != 0) t = (t - 32) / 1.8;
            if (Plausible(t) && (best is null || t > best)) best = t;
        }
        return best;
    }

    /// <summary>MSI Afterburner. L'identifiant 0x80 désigne la température globale du processeur.</summary>
    public static double? ParseAfterburner(ReadOnlySpan<byte> data)
    {
        const uint signature = 0x4D41484D, cpuTemperature = 0x80;
        const int value = 1300, source = 1320;
        if (data.Length < 32 || U32(data, 0) != signature) return null;
        uint header = U32(data, 8), count = U32(data, 12), size = U32(data, 16);
        if (header is < 24 or > 4096 || size is < source + 4 or > 65536 || count > 4096) return null;
        for (long at = header, i = 0; i < count && at + size <= data.Length; i++, at += size)
        {
            var entry = data.Slice((int)at, (int)size);
            if (U32(entry, source) == cpuTemperature && F32(entry, value) is var t && Plausible(t)) return t;
        }
        return null;
    }

    private static bool Plausible(double t) => t is > 5 and < 130;
    private static uint U32(ReadOnlySpan<byte> d, int at) => BinaryPrimitives.ReadUInt32LittleEndian(d[at..]);
    private static float F32(ReadOnlySpan<byte> d, int at) => BinaryPrimitives.ReadSingleLittleEndian(d[at..]);
}
