using System.Runtime.InteropServices;
using OptiLorz.Core;
using OptiLorz.Models;

namespace OptiLorz.Infrastructure;

/// <summary>
/// Trois réglages du pilote AMD, tous présents dans AMD Software : Radeon Anti-Lag, limite de FPS et synchronisation verticale.
/// Interface officielle ADLX (amdadlx64.dll, installée par le pilote). Les fonctions de fréquence, de tension et de ventilation ne sont jamais appelées.
/// </summary>
/// <remarks>Les numéros de fonctions suivent les en-têtes d'AMD, identiques pour ces interfaces de la version 1.0 à la 2.0.</remarks>
public sealed unsafe class RadeonDriver(string? library = null) : IRadeonDriver
{
    private const int Discrete = 2;
    private static readonly Lock Gate = new();
    private readonly string _library = library ?? Path.Combine(Environment.SystemDirectory, "amdadlx64.dll");

    /// <summary>Objet ADLX : Acquire, Release et QueryInterface occupent les trois premières places, sauf pour le système.</summary>
    private readonly ref struct Item(nint pointer)
    {
        public nint Pointer => pointer;
        public bool Exists => pointer != 0;
        public nint this[int index] => (*(nint**)pointer)[index];
        public void Dispose() { if (pointer != 0) ((delegate* unmanaged[Stdcall]<nint, int>)this[1])(pointer); }

        /// <summary>Fonctions du type « donne-moi cet objet ». Vide si AMD ne le propose pas.</summary>
        public Item Get(int index)
        {
            nint found = 0;
            return ((delegate* unmanaged[Stdcall]<nint, nint*, int>)this[index])(pointer, &found) == 0 ? new(found) : default;
        }
        public Item Get(int index, Item about)
        {
            nint found = 0;
            return ((delegate* unmanaged[Stdcall]<nint, nint, nint*, int>)this[index])(pointer, about.Pointer, &found) == 0 ? new(found) : default;
        }
        public Item At(uint position)
        {
            nint found = 0;
            return ((delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)this[11])(pointer, position, &found) == 0 ? new(found) : default;
        }
        public uint Count => ((delegate* unmanaged[Stdcall]<nint, uint>)this[3])(pointer);

        public bool? Flag(int index)
        {
            byte value = 0;
            return ((delegate* unmanaged[Stdcall]<nint, byte*, int>)this[index])(pointer, &value) == 0 ? value != 0 : null;
        }
        public int? Number(int index)
        {
            var value = 0;
            return ((delegate* unmanaged[Stdcall]<nint, int*, int>)this[index])(pointer, &value) == 0 ? value : null;
        }
        public bool IsSupported => Exists && Flag(3) == true;

        public void SetFlag(int index, bool value) => Check(((delegate* unmanaged[Stdcall]<nint, byte, int>)this[index])(pointer, value ? (byte)1 : (byte)0));
        public void SetNumber(int index, int value) => Check(((delegate* unmanaged[Stdcall]<nint, int, int>)this[index])(pointer, value));

        // 0 : fait. 1 : déjà actif.
        private static void Check(int code) { if (code is not (0 or 1)) throw new IOException(L.Tf($"Le pilote AMD a répondu {code}.")); }
    }

    private delegate T Use<T>(Item system);

    public RadeonState? Read(int? gpu = null) => InSession(system =>
    {
        using var list = system.Get(1);
        using var card = Pick(list, gpu);
        if (!card.Exists) return null;
        nint name = 0;
        _ = ((delegate* unmanaged[Stdcall]<nint, nint*, int>)card[7])(card.Pointer, &name);
        using var settings = system.Get(7);
        if (!settings.Exists) return null;

        var values = new Dictionary<RadeonSetting, RadeonValue>();
        using var antiLag = settings.Get(3, card);
        using var chill = settings.Get(4, card);
        using var enhancedSync = settings.Get(7, card);
        using var sync = settings.Get(8, card);
        using var cap = settings.Get(9, card);
        // Activer Anti-Lag couperait Radeon Chill : si l'utilisateur s'en sert, OptiLorz n'y touche pas.
        if (antiLag.IsSupported && antiLag.Flag(4) is { } lagOn && !(chill.IsSupported && chill.Flag(4) != false) && IsPlainAntiLag(antiLag)) values[RadeonSetting.AntiLag] = new(lagOn);
        // Même chose entre la synchronisation verticale et Enhanced Sync.
        if (sync.IsSupported && sync.Number(5) is { } mode && !(enhancedSync.IsSupported && enhancedSync.Flag(4) != false)) values[RadeonSetting.VerticalSync] = SyncValue(mode);
        var range = stackalloc int[3];
        if (cap.IsSupported && cap.Flag(4) is { } capOn && ((delegate* unmanaged[Stdcall]<nint, int*, int>)cap[5])(cap.Pointer, range) == 0)
            values[RadeonSetting.FrameCap] = new(capOn, cap.Number(6) ?? 0);
        return new RadeonState(IdOf(card) ?? 0, Marshal.PtrToStringUTF8(name) ?? "Radeon", values, FreeSync(system, card), range[0], range[1]);
    });

    public void Write(int gpu, RadeonSetting setting, RadeonValue value)
    {
        var done = InSession<object>(system =>
        {
            using var list = system.Get(1);
            using var card = Pick(list, gpu);
            using var settings = system.Get(7);
            if (!card.Exists || !settings.Exists) return null;
            using var target = settings.Get(setting switch { RadeonSetting.AntiLag => 3, RadeonSetting.VerticalSync => 8, _ => 9 }, card);
            if (!target.IsSupported) throw new IOException(L.T("Cette carte AMD ne propose pas ce réglage."));
            switch (setting)
            {
                case RadeonSetting.AntiLag: target.SetFlag(5, value.On); break;
                case RadeonSetting.VerticalSync: target.SetNumber(6, value.Level); break;
                default:
                    // AMD n'accepte un nombre que si la limite est active : elle est donc recoupée ensuite si besoin.
                    if (value.Level > 0) { target.SetFlag(7, true); target.SetNumber(8, value.Level); }
                    target.SetFlag(7, value.On);
                    break;
            }
            return new();
        });
        if (done is null) throw new IOException(L.T("La carte AMD n'a pas été retrouvée."));
    }

    private static RadeonValue SyncValue(int mode) => new(mode >= 2, mode);

    /// <summary>Certains pilotes ont un second niveau, « Next ». OptiLorz ne l'active jamais.</summary>
    private static bool IsPlainAntiLag(Item antiLag)
    {
        nint newer = 0;
        fixed (char* id = "IADLX3DAntiLag1")
            if (((delegate* unmanaged[Stdcall]<nint, char*, nint*, int>)antiLag[2])(antiLag.Pointer, id, &newer) != 0) return true;
        using var level = new Item(newer);
        return !level.Exists || level.Number(6) == 0;
    }

    private static int? IdOf(Item card) => card.Number(18);

    /// <summary>La carte demandée, sinon la première carte dédiée, sinon la seule présente.</summary>
    private static Item Pick(Item list, int? gpu)
    {
        if (!list.Exists) return default;
        var count = list.Count;
        for (var pass = 0; pass < 2; pass++)
            for (var i = 0u; i < count; i++)
            {
                var card = list.At(i);
                if (!card.Exists) continue;
                if (gpu is { } id ? IdOf(card) == id : pass == 1 || card.Number(5) == Discrete) return card;
                card.Dispose();
            }
        return default;
    }

    private static bool? FreeSync(Item system, Item card)
    {
        using var services = system.Get(3);
        if (!services.Exists) return null;
        using var displays = services.Get(4);
        if (!displays.Exists) return null;
        bool? common = null;
        for (uint i = 0, count = displays.Count; i < count; i++)
        {
            using var display = displays.At(i);
            if (!display.Exists) continue;
            using var owner = display.Get(12);
            if (!owner.Exists || IdOf(owner) != IdOf(card)) continue;
            using var freeSync = services.Get(9, display);
            var on = freeSync.IsSupported ? freeSync.Flag(4) : freeSync.Exists ? false : null;
            if (on is null || common is not null && common != on) return null;
            common = on;
        }
        return common;
    }

    private T? InSession<T>(Use<T?> use) where T : class
    {
        lock (Gate)
        {
            // Chemin complet : seule la bibliothèque installée par le pilote dans System32 est chargée.
            if (!File.Exists(_library) || !NativeLibrary.TryLoad(_library, out var module)) return null;
            try
            {
                if (!NativeLibrary.TryGetExport(module, "ADLXQueryFullVersion", out var query) || !NativeLibrary.TryGetExport(module, "ADLXInitialize", out var start) || !NativeLibrary.TryGetExport(module, "ADLXTerminate", out var stop)) return null;
                ulong version = 0;
                // Seules les versions dont l'organisation a été relue sont acceptées.
                if (((delegate* unmanaged[Cdecl]<ulong*, int>)query)(&version) != 0 || version >> 48 is not (1 or 2)) return null;
                nint system = 0;
                if (((delegate* unmanaged[Cdecl]<ulong, nint*, int>)start)(version, &system) is not (0 or 2) || system == 0) return null;
                try { return use(new(system)); }
                finally { _ = ((delegate* unmanaged[Cdecl]<int>)stop)(); }
            }
            finally { NativeLibrary.Free(module); }
        }
    }
}
