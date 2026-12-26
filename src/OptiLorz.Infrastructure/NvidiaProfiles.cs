using System.Runtime.InteropServices;
using OptiLorz.Core;
using OptiLorz.Models;

namespace OptiLorz.Infrastructure;

/// <summary>
/// Quatre réglages du pilote NVIDIA, pour un jeu à la fois, tous présents dans le Panneau de configuration NVIDIA : voir <see cref="NvidiaSettings"/>.
/// Interface officielle NvAPI (nvapi64.dll). Aucune fréquence ni tension n'est lue ou modifiée ici.
/// </summary>
public sealed unsafe class NvidiaProfiles : INvidiaProfiles
{
    private const int Ok = 0, SettingNotFound = -160, ExecutableNotFound = -166, Chars = 2048;

    [StructLayout(LayoutKind.Sequential)]
    private struct Application { public uint Version, IsPredefined; public fixed char Name[Chars]; public fixed char FriendlyName[Chars]; public fixed char Launcher[Chars]; }

    [StructLayout(LayoutKind.Sequential)]
    private struct Profile { public uint Version; public fixed char Name[Chars]; public uint GpuSupport, IsPredefined, Applications, Settings; }

    [StructLayout(LayoutKind.Sequential)]
    private struct Setting
    {
        public uint Version;
        public fixed char Name[Chars];
        public uint Id, Type, Location, IsCurrentPredefined, IsPredefinedValid;
        public uint Predefined; public fixed byte PredefinedRest[4096];
        public uint Current; public fixed byte CurrentRest[4096];
    }

    private static uint VersionOf<T>() where T : unmanaged => (uint)sizeof(T) | 1 << 16;

    public bool IsAvailable => Load() is not null;

    public NvidiaProfileState? Find(string executable) => InSession<NvidiaProfileState?>(executable, (api, session, profile) =>
    {
        var info = new Profile { Version = VersionOf<Profile>() };
        Check(((delegate* unmanaged[Cdecl]<nint, nint, Profile*, int>)api.Get(0x61CD6FD6))(session, profile, &info), L.T("Lecture du profil"));
        return new(new string(info.Name), NvidiaSettings.All.ToDictionary(id => id, id => Read(api, session, profile, id) is not { } s ? new NvidiaValue(null, null)
            : new(s is { Location: 0, IsCurrentPredefined: 0 } ? s.Current : null, s.Current)));
    }, null);

    public void Write(string executable, IReadOnlyDictionary<uint, uint?> values) => InSession(executable, (api, session, profile) =>
    {
        if (values.Keys.Any(id => !NvidiaSettings.All.Contains(id))) throw new IOException(L.T("Ce réglage NVIDIA n'est pas connu d'OptiLorz."));
        foreach (var (id, value) in values) Put(api, session, profile, id, value);
        // Tout est enregistré d'un coup : une erreur avant cette ligne ne laisse aucun réglage à moitié écrit.
        Check(((delegate* unmanaged[Cdecl]<nint, int>)api.Get(0xFCBC7E14))(session), L.T("Enregistrement"));
        return true;
    }, false);

    private static void Put(Api api, nint session, nint profile, uint id, uint? value)
    {
        if (value is { } wanted)
        {
            var setting = new Setting { Version = VersionOf<Setting>(), Id = id, Type = 0, Current = wanted };
            Check(((delegate* unmanaged[Cdecl]<nint, nint, Setting*, int>)api.Get(0x577DD202))(session, profile, &setting), L.T("Écriture du réglage"));
        }
        else if (Read(api, session, profile, id) is { Location: 0 } current)
        {
            var code = current.IsPredefinedValid != 0
                ? ((delegate* unmanaged[Cdecl]<nint, nint, uint, int>)api.Get(0x53F0381E))(session, profile, id)
                : ((delegate* unmanaged[Cdecl]<nint, nint, uint, int>)api.Get(0xE4A26362))(session, profile, id);
            Check(code, L.T("Retour à la valeur NVIDIA"));
        }
    }

    public bool? HasVariableRefresh()
    {
        if (Load() is not { } api || SystemNative.PrimaryDisplayName() is not { } name) return null;
        try
        {
            uint display = 0;
            var ascii = System.Text.Encoding.ASCII.GetBytes(name + '\0');
            fixed (byte* text = ascii)
                if (((delegate* unmanaged[Cdecl]<byte*, uint*, int>)api.Get(0xAE457190))(text, &display) != Ok) return null;
            var info = new VariableRefresh { Version = VersionOf<VariableRefresh>() };
            if (((delegate* unmanaged[Cdecl]<uint, VariableRefresh*, int>)api.Get(0xDF8FDA57))(display, &info) != Ok) return null;
            // Possible mais non demandé : on ne sait pas si un jeu l'activera, donc rien n'est proposé.
            return (info.Flags & (1 | 4 | 16)) != 0 ? true : (info.Flags & 2) == 0 ? false : null;
        }
        catch (IOException) { return null; }
    }

    /// <summary>Bits : 0 actif, 1 possible, 2 demandé, 3 indicateur, 4 écran en mode variable.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct VariableRefresh { public uint Version, Flags; public fixed uint Reserved[4]; }

    private static Setting? Read(Api api, nint session, nint profile, uint id)
    {
        var setting = new Setting { Version = VersionOf<Setting>() };
        var code = ((delegate* unmanaged[Cdecl]<nint, nint, uint, Setting*, int>)api.Get(0x73BF8338))(session, profile, id, &setting);
        if (code == SettingNotFound) return null;
        Check(code, L.T("Lecture du réglage"));
        return setting;
    }

    private static T InSession<T>(string executable, Func<Api, nint, nint, T> use, T missing)
    {
        if (Load() is not { } api) return missing;
        nint session = 0, profile = 0;
        Check(((delegate* unmanaged[Cdecl]<nint*, int>)api.Get(0x0694D52E))(&session), L.T("Ouverture des profils"));
        try
        {
            Check(((delegate* unmanaged[Cdecl]<nint, int>)api.Get(0x375DBD6B))(session), L.T("Chargement des profils"));
            var name = stackalloc char[Chars];
            new Span<char>(name, Chars).Clear();
            Path.GetFileName(executable).ToLowerInvariant().AsSpan(0, Math.Min(Path.GetFileName(executable).Length, Chars - 1)).CopyTo(new Span<char>(name, Chars));
            var application = new Application { Version = VersionOf<Application>() };
            var code = ((delegate* unmanaged[Cdecl]<nint, char*, nint*, Application*, int>)api.Get(0xEEE566B2))(session, name, &profile, &application);
            if (code == ExecutableNotFound) return missing;
            Check(code, L.T("Recherche du jeu"));
            return use(api, session, profile);
        }
        finally { _ = ((delegate* unmanaged[Cdecl]<nint, int>)api.Get(0xDAD9CFF8))(session); }
    }

    private static void Check(int code, string operation)
    {
        if (code != Ok) throw new IOException(L.Tf($"{operation} : le pilote NVIDIA a répondu {code}{(code == -137 ? L.T(" (droits administrateur requis)") : "")}."));
    }

    private sealed class Api(nint query)
    {
        public nint Get(uint id)
        {
            var address = ((delegate* unmanaged[Cdecl]<uint, nint>)query)(id);
            return address != 0 ? address : throw new IOException(L.T("Cette version du pilote NVIDIA ne propose pas ce réglage."));
        }
    }

    private static readonly Lazy<Api?> Loaded = new(() =>
    {
        if (!NativeLibrary.TryLoad(Path.Combine(Environment.SystemDirectory, "nvapi64.dll"), out var library) || !NativeLibrary.TryGetExport(library, "nvapi_QueryInterface", out var query)) return null;
        var api = new Api(query);
        try { return ((delegate* unmanaged[Cdecl]<int>)api.Get(0x0150E828))() == Ok ? api : null; }
        catch (IOException) { return null; }
    });

    private static Api? Load() => Loaded.Value;
}
