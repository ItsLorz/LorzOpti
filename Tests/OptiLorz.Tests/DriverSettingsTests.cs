using OptiLorz.Core;
using OptiLorz.Models;
using OptiLorz.Services;
using Xunit;

namespace OptiLorz.Tests;

public sealed class DriverSettingsTests : TempFolderTest
{
    private readonly FakeNvidia _nvidia = new();
    private readonly FakeRadeon _radeon = new();
    private readonly FakeBroker _broker = new(new MemoryRegistry());
    private readonly JournalService _journal;

    public DriverSettingsTests() => _journal = new(Paths, Log);

    private ChangeCoordinator Coordinator(JournalService? journal = null) => new(new MemoryRegistry(), _broker, journal ?? _journal, new(Paths, Log), Log, null, _nvidia, _radeon);

    /// <summary>Profils en mémoire : apex_dx12 partage celui d'apex, comme chez NVIDIA.</summary>
    private sealed class FakeNvidia : INvidiaProfiles
    {
        public Dictionary<string, Dictionary<uint, uint?>> Profiles { get; } = new() { ["Apex Legends"] = [], ["GTA V"] = [], ["GTA V Enhanced"] = [] };
        public uint? General { get; set; }
        public int Writes { get; private set; }
        public bool Refuse { get; set; }
        public bool IsAvailable => true;
        private static string? NameOf(string file) => file.ToLowerInvariant() switch { "r5apex.exe" or "r5apex_dx12.exe" => "Apex Legends", "gta5.exe" => "GTA V", "gta5_enhanced.exe" => "GTA V Enhanced", _ => null };
        public NvidiaProfileState? Find(string executable) => NameOf(executable) is not { } name ? null
            : new(name, NvidiaSettings.All.ToDictionary(id => id, id => Profiles[name].GetValueOrDefault(id) is { } own ? new NvidiaValue(own, own) : new(null, id == NvidiaSettings.VerticalSync ? General : null)));
        public void Write(string executable, IReadOnlyDictionary<uint, uint?> values)
        {
            if (Refuse) throw new IOException("refusé");
            Writes++;
            foreach (var (id, value) in values) Profiles[NameOf(executable)!][id] = value;
        }
        public bool? HasVariableRefresh() => null;
    }

    private sealed class FakeRadeon : IRadeonDriver
    {
        public Dictionary<RadeonSetting, RadeonValue> Values { get; } = new() { [RadeonSetting.AntiLag] = new(false), [RadeonSetting.FrameCap] = new(false, 77), [RadeonSetting.VerticalSync] = new(false, 1) };
        public bool? FreeSync { get; set; } = true;
        public bool Refuse { get; set; }
        public RadeonState? Read(int? gpu = null) => gpu is null or 7 ? new(7, "Radeon", new Dictionary<RadeonSetting, RadeonValue>(Values), FreeSync, 15, 1000) : null;
        public void Write(int gpu, RadeonSetting setting, RadeonValue value) { if (Refuse) throw new IOException("refusé"); Values[setting] = value; }
    }

    [Fact]
    public void Advice_follows_the_screen_and_the_game()
    {
        static uint? Of(IReadOnlyList<NvidiaWish> w, uint id) => w.FirstOrDefault(x => x.Setting == id)?.Value;
        var plain = DriverAdvice.ForNvidia("Minecraft", 144, false);
        Assert.Equal((1u, NvidiaSettings.SyncOff, null), (Of(plain, NvidiaSettings.LowLatency), Of(plain, NvidiaSettings.VerticalSync), Of(plain, NvidiaSettings.FrameCap)));
        var gsync = DriverAdvice.ForNvidia("Minecraft", 144, true);
        Assert.Equal((141u, NvidiaSettings.SyncOn), (Of(gsync, NvidiaSettings.FrameCap), Of(gsync, NvidiaSettings.VerticalSync)));
        // Reflex remplace la faible latence du pilote. Un écran inconnu ne donne aucun réglage de synchronisation.
        Assert.Null(Of(DriverAdvice.ForNvidia("Valorant", 144, false), NvidiaSettings.LowLatency));
        Assert.Empty(DriverAdvice.ForNvidia("Valorant", 144, null));
        // Sans fréquence connue, forcer la synchronisation sans limite ajouterait du retard : rien n'est proposé.
        Assert.Empty(DriverAdvice.ForNvidia("Valorant", null, true));
        foreach (var hz in new int?[] { null, 0, 50, 60, 144, 500 }) foreach (var sync in new bool?[] { null, true, false })
        {
            Assert.All(DriverAdvice.ForNvidia("Minecraft", hz, sync), w => Assert.True(NvidiaSettings.IsAllowed(w)));
            _radeon.FreeSync = sync;
            Assert.All(DriverAdvice.ForRadeon(_radeon.Read()!, hz), w => Assert.True(RadeonSettings.IsAllowed(w)));
        }
    }

    [Fact]
    public async Task Nvidia_settings_are_applied_together_then_restored_from_disk()
    {
        _nvidia.Profiles["Apex Legends"][NvidiaSettings.FrameCap] = 200;
        var wishes = DriverAdvice.ForNvidia("Minecraft", 144, true);
        Assert.True((await Coordinator().ApplyNvidiaAsync("Apex Legends", ["r5apex.exe", "r5apex_dx12.exe"], wishes)).Success);
        // Un seul profil pour les deux exécutables : une seule écriture, un seul point de restauration.
        Assert.Equal((1, 3), (_nvidia.Writes, _journal.Active.Count));
        Assert.True(_broker.Requests.Single().CreateRestorePoint);
        Assert.Equal(141u, _nvidia.Profiles["Apex Legends"][NvidiaSettings.FrameCap]);
        Assert.All(_nvidia.Profiles["GTA V"], v => Assert.Null(v.Value));

        var journal = new JournalService(Paths, Log);
        Assert.True((await Coordinator(journal).RestoreAsync(journal.Active)).Success);
        Assert.Equal(200u, _nvidia.Profiles["Apex Legends"][NvidiaSettings.FrameCap]);
        Assert.Null(_nvidia.Profiles["Apex Legends"][NvidiaSettings.LowLatency]);
        Assert.Null(_nvidia.Profiles["Apex Legends"][NvidiaSettings.VerticalSync]);
        Assert.Empty(journal.Active);
    }

    [Fact]
    public async Task Nvidia_leaves_alone_what_is_already_right_and_covers_every_profile()
    {
        _nvidia.General = NvidiaSettings.SyncOff;
        NvidiaWish[] wishes = [new(NvidiaSettings.VerticalSync, NvidiaSettings.SyncOff)];
        Assert.True((await Coordinator().ApplyNvidiaAsync("GTA V", ["GTA5.exe"], wishes)).Success);
        Assert.Equal((0, 0), (_nvidia.Writes, _broker.Requests.Count));
        Assert.True((await Coordinator().ApplyNvidiaAsync("GTA V", ["GTA5.exe", "GTA5_Enhanced.exe"], [new(NvidiaSettings.LowLatency, 1)])).Success);
        Assert.Equal(2, _nvidia.Writes);
    }

    [Fact]
    public async Task Nvidia_refusals_change_nothing_and_say_so()
    {
        NvidiaWish[] good = [new(NvidiaSettings.LowLatency, 1)];
        // Identifiant inconnu, valeur hors limites, jeu inconnu, point de restauration refusé.
        Assert.False((await Coordinator().ApplyNvidiaAsync("Apex", ["r5apex.exe"], [new(0x1234, 1)])).Success);
        Assert.False((await Coordinator().ApplyNvidiaAsync("Apex", ["r5apex.exe"], [new(NvidiaSettings.FrameCap, 5)])).Success);
        Assert.False((await Coordinator().ApplyNvidiaAsync("Inconnu", ["inconnu.exe"], good)).Success);
        _broker.Accept = false;
        Assert.False((await Coordinator().ApplyNvidiaAsync("Apex", ["r5apex.exe"], good)).Success);
        Assert.Equal((0, 0), (_nvidia.Writes, _journal.All.Count));
        _broker.Accept = _nvidia.Refuse = true;
        Assert.False((await Coordinator().ApplyNvidiaAsync("Apex", ["r5apex.exe"], good)).Success);
        Assert.Empty(_journal.Active);
    }

    [Fact]
    public async Task Radeon_settings_return_to_their_exact_previous_values()
    {
        var before = new Dictionary<RadeonSetting, RadeonValue>(_radeon.Values);
        Assert.True((await Coordinator().ApplyRadeonAsync(7, DriverAdvice.ForRadeon(_radeon.Read()!, 144))).Success);
        Assert.Equal((new(true), new(true, 141), new RadeonValue(true, 3)), (_radeon.Values[RadeonSetting.AntiLag], _radeon.Values[RadeonSetting.FrameCap], _radeon.Values[RadeonSetting.VerticalSync]));
        Assert.True(_broker.Requests.Single().CreateRestorePoint);
        var journal = new JournalService(Paths, Log);
        Assert.True((await Coordinator(journal).RestoreAsync(journal.Active)).Success);
        Assert.Equal(before, _radeon.Values);
    }

    [Fact]
    public async Task Radeon_refusals_change_nothing_and_say_so()
    {
        RadeonWish[] good = [new(RadeonSetting.AntiLag, new(true))];
        Assert.False((await Coordinator().ApplyRadeonAsync(8, good)).Success);
        Assert.False((await Coordinator().ApplyRadeonAsync(7, [new(RadeonSetting.FrameCap, new(true, 5))])).Success);
        _radeon.Refuse = true;
        Assert.False((await Coordinator().ApplyRadeonAsync(7, good)).Success);
        Assert.Empty(_journal.Active);
        _radeon.Refuse = false;
        // Réglage que la carte n'accepte pas, par exemple parce que Radeon Chill est actif.
        _radeon.Values.Remove(RadeonSetting.AntiLag);
        Assert.DoesNotContain(DriverAdvice.ForRadeon(_radeon.Read()!, 144), w => w.Setting == RadeonSetting.AntiLag);
        Assert.False((await Coordinator().ApplyRadeonAsync(7, good)).Success);
    }

    [Fact]
    public void Nvidia_backups_made_before_2_5_still_mean_power()
    {
        var old = System.Text.Json.JsonSerializer.Deserialize<NvidiaChangeItem>("""{"Executable":"cs2.exe","ProfileName":"CS2","Previous":null,"Value":1}""");
        Assert.Equal(NvidiaSettings.Power, old!.Setting);
    }
}
