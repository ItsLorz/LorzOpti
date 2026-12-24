using OptiLorz.Core;
using OptiLorz.Infrastructure;
using OptiLorz.Models;
using OptiLorz.Services;

namespace OptiLorz.Tests;

internal sealed class MemoryRegistry : IRegistryStore
{
    public Dictionary<RegistryTarget, RegistryValue> Values { get; } = [];
    public Func<RegistryTarget, bool> RefuseWrite { get; set; } = _ => false;
    public RegistryValue? Read(RegistryTarget t) => Values.GetValueOrDefault(t);
    public void Write(RegistryTarget t, RegistryValue v)
    {
        if (RefuseWrite(t)) throw new UnauthorizedAccessException("refusé");
        Values[t] = v;
    }
    public void Delete(RegistryTarget t) => Values.Remove(t);
}

internal sealed class FakeBroker(MemoryRegistry registry) : IElevationBroker
{
    public bool Accept { get; set; } = true;
    public bool LoseResponse { get; set; }
    public FakeTasks? Tasks { get; set; }
    public CleanupResult? Cleaned { get; set; }
    public List<BrokerRequest> Requests { get; } = [];
    public Task<BrokerResponse> ExecuteAsync(BrokerRequest request, CancellationToken ct = default)
    {
        Requests.Add(request);
        if (!Accept) return Task.FromResult(new BrokerResponse(false, false, "Autorisation refusée"));
        foreach (var w in request.Writes)
            if (w.Value is null) registry.Delete(w.Target); else registry.Values[w.Target] = w.Value;
        foreach (var t in request.Tasks) Tasks!.States[t.Path] = Tasks.States[t.Path] with { Enabled = t.Enabled };
        return Task.FromResult(LoseResponse ? new BrokerResponse(false, false, "Pas de réponse") : new BrokerResponse(true, request.CreateRestorePoint, "") { Cleaned = Cleaned });
    }
}

internal sealed class FakeTasks : ITaskStore
{
    public Dictionary<string, ScheduledTaskState> States { get; } = [];
    public ScheduledTaskState? Read(string path) => States.GetValueOrDefault(path);
}

public sealed class ChangeCoordinatorTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("optilorz-tests-").FullName;
    private readonly MemoryRegistry _registry = new();
    private readonly FakeBroker _broker;
    private readonly JournalService _journal;
    private readonly ChangeCoordinator _coordinator;
    private readonly AppPaths _paths;
    private readonly FileLog _log;

    private static readonly RegistryTarget A = new(RegistryRoot.CurrentUser, @"Software\Test", "A");
    private static readonly RegistryTarget B = new(RegistryRoot.CurrentUser, @"Software\Test", "B");
    private static RegistryTarget Hags => OptimizationCatalog.Find("hags")!.Writes[0].Target;

    public ChangeCoordinatorTests()
    {
        _paths = new(_root);
        _log = new(_paths.Logs);
        _broker = new(_registry);
        _journal = new(_paths, _log);
        _coordinator = new(_registry, _broker, _journal, new(_paths, _log), _log);
    }

    private PlannedChange Plan(RiskLevel risk, params (RegistryTarget Target, RegistryValue Desired)[] writes) =>
        new("test", "Test", "Tests", risk, writes.Select(w => new PlannedRegistryWrite(w.Target, w.Target.Name, _registry.Read(w.Target), w.Desired, "", "")).ToList());

    [Fact]
    public async Task Apply_then_restore_returns_to_the_exact_initial_state()
    {
        _registry.Values[A] = RegistryValue.Text("original");
        var result = await _coordinator.ApplyAsync([Plan(RiskLevel.Safe, (A, RegistryValue.DWord(1)), (B, RegistryValue.DWord(2)))], false);
        Assert.True(result.Success, result.Message);
        Assert.Equal(RegistryValue.DWord(1), _registry.Read(A));

        // Une nouvelle instance relit le fichier : la sauvegarde survit à la fermeture de l'application.
        var reloaded = new JournalService(_paths, _log);
        var coordinator = new ChangeCoordinator(_registry, _broker, reloaded, new(_paths, _log), _log);
        Assert.True((await coordinator.RestoreAsync(reloaded.Active)).Success);
        Assert.Equal(RegistryValue.Text("original"), _registry.Read(A));
        Assert.Null(_registry.Read(B));
        Assert.Empty(reloaded.Active);
    }

    [Fact]
    public async Task Partial_failure_rolls_everything_back()
    {
        _registry.Values[A] = RegistryValue.DWord(0);
        _registry.RefuseWrite = t => t == B;
        var result = await _coordinator.ApplyAsync([Plan(RiskLevel.Safe, (A, RegistryValue.DWord(1)), (B, RegistryValue.DWord(1)))], false);
        Assert.False(result.Success);
        Assert.Equal(RegistryValue.DWord(0), _registry.Read(A));
        Assert.Equal(RecordStatus.Failed, _journal.All.Single().Status);
    }

    [Fact]
    public async Task Advanced_change_is_blocked_without_restore_point()
    {
        _registry.Values[Hags] = RegistryValue.DWord(1);
        _broker.Accept = false;
        var result = await _coordinator.ApplyAsync([Plan(RiskLevel.Advanced, (Hags, RegistryValue.DWord(2)))], createRestorePoint: false);
        Assert.False(result.Success);
        Assert.True(_broker.Requests.Single().CreateRestorePoint);
        Assert.Equal(RegistryValue.DWord(1), _registry.Read(Hags));
    }

    [Fact]
    public async Task Requested_restore_point_failure_changes_nothing()
    {
        _broker.Accept = false;
        var result = await _coordinator.ApplyAsync([Plan(RiskLevel.Safe, (A, RegistryValue.DWord(1)))], createRestorePoint: true);
        Assert.False(result.Success);
        Assert.Empty(_registry.Values);
    }

    [Fact]
    public async Task Lost_elevated_response_keeps_the_change_restorable()
    {
        _registry.Values[Hags] = RegistryValue.DWord(1);
        _broker.LoseResponse = true;
        Assert.False((await _coordinator.ApplyAsync([Plan(RiskLevel.Advanced, (Hags, RegistryValue.DWord(2)))], true)).Success);
        Assert.Equal(RecordStatus.Pending, _journal.Active.Single().Status);
        _broker.LoseResponse = false;
        Assert.True((await _coordinator.RestoreAsync(_journal.Active)).Success);
        Assert.Equal(RegistryValue.DWord(1), _registry.Read(Hags));
    }

    [Fact]
    public async Task Machine_value_that_could_not_be_restored_is_blocked()
    {
        _registry.Values[Hags] = RegistryValue.DWord(7);
        var result = await _coordinator.ApplyAsync([Plan(RiskLevel.Advanced, (Hags, RegistryValue.DWord(2)))], true);
        Assert.False(result.Success);
        Assert.Empty(_broker.Requests);
        Assert.Equal(RegistryValue.DWord(7), _registry.Read(Hags));
    }

    [Fact]
    public async Task Value_changed_since_confirmation_is_not_overwritten()
    {
        var plan = Plan(RiskLevel.Safe, (A, RegistryValue.DWord(1)));
        _registry.Values[A] = RegistryValue.DWord(5);
        Assert.False((await _coordinator.ApplyAsync([plan], false)).Success);
        Assert.Equal(RegistryValue.DWord(5), _registry.Read(A));
    }

    [Fact]
    public async Task Not_recommended_changes_are_never_applied() =>
        Assert.False((await _coordinator.ApplyAsync([Plan(RiskLevel.NotRecommended, (A, RegistryValue.DWord(1)))], true)).Success);

    [Fact]
    public async Task Stacked_changes_restore_to_the_oldest_value()
    {
        _registry.Values[Hags] = RegistryValue.DWord(1);
        await _coordinator.ApplyAsync([Plan(RiskLevel.Advanced, (Hags, RegistryValue.DWord(2)))], true);
        await Task.Delay(20);
        await _coordinator.ApplyAsync([Plan(RiskLevel.Advanced, (Hags, RegistryValue.DWord(1)))], true);
        await Task.Delay(20);
        await _coordinator.ApplyAsync([Plan(RiskLevel.Advanced, (Hags, RegistryValue.DWord(2)))], true);
        Assert.True((await _coordinator.RestoreAsync(_journal.Active)).Success);
        Assert.Equal(RegistryValue.DWord(1), _registry.Read(Hags));
    }

    [Fact]
    public void Damaged_journal_falls_back_to_the_previous_copy()
    {
        _journal.Add([new() { SourceId = "1", Title = "Un" }]);
        _journal.Add([new() { SourceId = "2", Title = "Deux" }]);
        File.WriteAllText(_paths.JournalFile, "{ cassé");
        Assert.Single(new JournalService(_paths, _log).All);
    }

    [Fact]
    public void Save_waits_for_a_program_reading_the_file()
    {
        // Antivirus, indexation ou Game Booster : le fichier est ouvert un court instant par un autre lecteur.
        JsonStore.Save(_paths.SettingsFile, new AppSettings { Accent = "Cyan" });
        var reader = File.Open(_paths.SettingsFile, FileMode.Open, FileAccess.Read, FileShare.Read);
        var attempts = 0;
        JsonStore.Save(_paths.SettingsFile, new AppSettings { Accent = "Monochrome" }, _ => { if (++attempts == 3) reader.Dispose(); });
        Assert.Equal(3, attempts);
        Assert.Equal("Monochrome", JsonStore.Load<AppSettings>(_paths.SettingsFile, out _)!.Accent);
    }

    [Fact]
    public void A_file_that_stays_locked_is_reported_and_left_intact()
    {
        JsonStore.Save(_paths.SettingsFile, new AppSettings { Accent = "Cyan" });
        using (File.Open(_paths.SettingsFile, FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.ThrowsAny<IOException>(() => JsonStore.Save(_paths.SettingsFile, new AppSettings { Accent = "Monochrome" }, _ => { }));
        Assert.Equal("Cyan", JsonStore.Load<AppSettings>(_paths.SettingsFile, out _)!.Accent);
    }

    [Fact]
    public void Damaged_settings_do_not_crash()
    {
        File.WriteAllText(_paths.SettingsFile, "###");
        Assert.Equal("Violet", new SettingsService(_paths, _log).Current.Accent);
    }

    public void Dispose() => Directory.Delete(_root, true);
}

public sealed class CleanupServiceTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("optilorz-clean-").FullName;
    private readonly string _data = Directory.CreateTempSubdirectory("optilorz-data-").FullName;

    private string Make(string relative, bool old)
    {
        var path = Path.Combine(_root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "contenu");
        if (old)
        {
            File.SetCreationTimeUtc(path, DateTime.UtcNow.AddDays(-3));
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddDays(-3));
        }
        return path;
    }

    [Fact]
    public async Task Only_old_listed_files_are_deleted()
    {
        var old = Make("vieux.tmp", true);
        var recent = Make("recent.tmp", false);
        var oldInOpenFolder = Make(@"programme\vieux.dat", true);
        Make(@"programme\actif.dat", false);
        var abandoned = Make(@"abandon\sous\vieux.dat", true);
        var bundle = Make(@".net\App\lib.dll", true);

        var paths = new AppPaths(_data);
        var log = new FileLog(paths.Logs);
        var service = new CleanupService(new CleanupGuard(), new JournalService(paths, log), new FakeBroker(new()), log);
        var scan = service.ScanTemp(_root, default);
        Assert.Equal([old, abandoned], scan.Files.Select(f => f.Path).OrderBy(p => p == old ? 0 : 1));

        var result = await service.CleanAsync([scan]);
        Assert.Equal(2, result.Deleted);
        Assert.False(File.Exists(old));
        Assert.False(Directory.Exists(Path.Combine(_root, "abandon")));
        Assert.True(File.Exists(recent) && File.Exists(oldInOpenFolder) && File.Exists(bundle));
    }

    [Fact]
    public async Task Locked_files_are_skipped_without_error()
    {
        var path = Make("verrou.tmp", true);
        var paths = new AppPaths(_data);
        var log = new FileLog(paths.Logs);
        var service = new CleanupService(new CleanupGuard(), new JournalService(paths, log), new FakeBroker(new()), log);
        var scan = service.ScanTemp(_root, default);
        await using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.Equal((0, 1), (await service.CleanAsync([scan])) is var r ? (r.Deleted, r.Skipped) : default);
        Assert.True(File.Exists(path));
    }

    public void Dispose()
    {
        Directory.Delete(_root, true);
        Directory.Delete(_data, true);
    }
}

/// <summary>Essais sur le vrai Windows. Ils remettent toujours le PC dans son état initial.</summary>
[Trait("Category", "Reel")]
public sealed class RealSystemTests : IDisposable
{
    private readonly string _data = Directory.CreateTempSubdirectory("optilorz-reel-").FullName;
    private readonly AppPaths _paths;
    private readonly FileLog _log;

    public RealSystemTests()
    {
        _paths = new(_data);
        _log = new(_paths.Logs);
    }

    [Fact]
    public void Registry_round_trip_preserves_type_and_absence()
    {
        const string key = @"Software\OptiLorz.Tests";
        var store = new RegistryStore();
        try
        {
            foreach (var value in new[] { RegistryValue.DWord(-1), RegistryValue.Text("é;=1"), new RegistryValue(RegistryDataType.ExpandString, "%TEMP%"), RegistryValue.Bytes([3, 0, 255]) })
            {
                var target = new RegistryTarget(RegistryRoot.CurrentUser, key, "V" + value.Type);
                Assert.Null(store.Read(target));
                store.Write(target, value);
                Assert.Equal(value, store.Read(target));
                store.Delete(target);
                Assert.Null(store.Read(target));
            }
            using var raw = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(key);
            raw.SetValue("Multi", new[] { "a" }, Microsoft.Win32.RegistryValueKind.MultiString);
            Assert.Throws<NotSupportedException>(() => store.Read(new(RegistryRoot.CurrentUser, key, "Multi")));
        }
        finally { Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(key, false); }
    }

    [Fact]
    public async Task Power_plan_is_created_activated_reverted_and_deleted()
    {
        var before = PowerSchemes.List();
        var settings = new SettingsService(_paths, _log);
        var journal = new JournalService(_paths, _log);
        var registry = new RegistryStore();
        var service = new PowerPlanService(settings, journal, new(registry, new ElevationBroker(_log), journal, settings, _log), _log);
        try
        {
            var activated = await service.ActivateAsync();
            Assert.True(activated.Success, activated.Message);
            var state = await service.GetStateAsync();
            Assert.True(state.OptiLorz?.IsActive);
            Assert.Equal(before.Count + 1, state.Schemes.Count);
            Assert.Contains(state.Differences, d => d.Supported && d.Name == "État maximal du processeur" && d.NewAc == "100 %");

            Assert.True((await service.DeactivateAsync()).Success);
            Assert.Equal(before.Single(s => s.IsActive).Id, PowerSchemes.GetActive());
        }
        finally
        {
            await service.DeleteAsync();
            PowerSchemes.SetActive(before.Single(s => s.IsActive).Id);
        }
        Assert.Equal(before, PowerSchemes.List());
    }

    [Fact]
    public async Task Logon_activation_switches_to_the_profile_and_never_recreates_it()
    {
        var before = PowerSchemes.List();
        var settings = new SettingsService(_paths, _log);
        var journal = new JournalService(_paths, _log);
        var service = new PowerPlanService(settings, journal, new(new RegistryStore(), new ElevationBroker(_log), journal, settings, _log), _log);
        TimeSpan[] once = [TimeSpan.Zero];
        try
        {
            Assert.True((await service.ActivateAsync()).Success);
            var own = settings.Current.OptiLorzSchemeId;
            Assert.True((await service.DeactivateAsync()).Success);

            Assert.Equal(0, await PowerStartupService.RunAtLogonAsync(own, _log, once, () => false));
            Assert.Equal(own, PowerSchemes.GetActive());

            // Réactivé hors journal : le retour doit tout de même viser le profil d'avant, pas le profil équilibré.
            Assert.True((await service.DeactivateAsync()).Success);
            Assert.Equal(before.Single(s => s.IsActive).Id, PowerSchemes.GetActive());
        }
        finally
        {
            await service.DeleteAsync();
            PowerSchemes.SetActive(before.Single(s => s.IsActive).Id);
        }
        Assert.Equal(1, await PowerStartupService.RunAtLogonAsync(Guid.NewGuid(), _log, once, () => false));
        Assert.Equal(before, PowerSchemes.List());
    }

    [Fact]
    public async Task Startup_registration_is_journaled_repaired_and_fully_removed()
    {
        var registry = new MemoryRegistry();
        var journal = new JournalService(_paths, _log);
        var service = new PowerStartupService(registry, journal, new(registry, new FakeBroker(registry), journal, new(_paths, _log), _log), _log);
        Assert.False(service.IsEnabled);

        Assert.True((await service.EnableAsync(@"C:\Ancien\OptiLorz.exe")).Success);
        Assert.True(service.IsEnabled);
        Assert.Single(journal.Active);
        Assert.Equal("\"C:\\Ancien\\OptiLorz.exe\" --mode-performance", registry.Values.Single().Value.Data);

        service.RepairPath(@"C:\Nouveau\OptiLorz.exe");
        Assert.Contains("Nouveau", registry.Values.Single().Value.Data);

        Assert.True((await service.DisableAsync()).Success);
        Assert.Empty(registry.Values);
        Assert.Empty(journal.Active);

        // Désactivé depuis le Gestionnaire des tâches, puis réactivé ici.
        registry.Values[new(RegistryRoot.CurrentUser, StartupApproval.Run, "OptiLorz Performance")] = StartupApproval.Build(false, DateTime.UtcNow);
        Assert.True((await service.EnableAsync(@"C:\Nouveau\OptiLorz.exe")).Success);
        Assert.True(service.IsEnabled);
        Assert.True((await service.DisableAsync()).Success);
        Assert.False(service.IsEnabled);
    }

    [Fact]
    public async Task Diagnostics_return_real_hardware()
    {
        using var service = new DiagnosticsService(_log);
        var s = await service.GetSnapshotAsync();
        Assert.True(s.Cpu.Cores > 0 && s.Cpu.Threads >= s.Cpu.Cores);
        Assert.NotEmpty(s.Volumes);
        Assert.NotNull(s.SystemVolume);
        Assert.True(s.Memory.TotalBytes > 1UL << 30);
        await Task.Delay(300);
        service.ReadLive(s.Cpu, s.MainGpu);
        await Task.Delay(1000);
        var live = service.ReadLive(s.Cpu, s.MainGpu);
        Assert.InRange(live.CpuPercent, 0, 100);
    }

    [Fact]
    public async Task Listing_services_work_without_admin_rights()
    {
        var startup = new StartupService(new RegistryStore(), _log);
        var journal = new JournalService(_paths, _log);
        var entries = await startup.ListAsync();
        var apps = await new AppsService(startup, journal, _log).ListAsync();
        Assert.NotEmpty(apps);
        Assert.Contains(apps, a => a.IsProtected);
        Assert.All(apps.Where(a => a.Name.StartsWith("Microsoft Edge", StringComparison.Ordinal)), a => Assert.True(a.IsProtected));
        var processes = await new ProcessService(_log).SampleAsync();
        Assert.NotEmpty(processes);
        var tasks = await new ProcessService(_log).ListThirdPartyTasksAsync();
        var scan = await new CleanupService(new CleanupGuard(), journal, new FakeBroker(new()), _log).ScanAsync();
        using var diagnostics = new DiagnosticsService(_log);
        var optimizations = await new OptimizationService(diagnostics, new RegistryStore(), _log).EvaluateAsync();
        Assert.NotNull(tasks);
        Assert.All(scan.Where(c => !c.IsRecycleBin), c => Assert.NotEmpty(c.Roots));
        Assert.Equal(OptimizationCatalog.All.Count, optimizations.Count);
        Assert.DoesNotContain(optimizations, o => o.State == OptimizationState.Unknown);
    }

    [Fact]
    public async Task Official_uninstaller_is_run_and_verified()
    {
        const string path = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\OptiLorzTestApp";
        try
        {
            using (var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(path))
            {
                key.SetValue("DisplayName", "Faux logiciel de test");
                key.SetValue("UninstallString", $"\"{Path.Combine(Environment.SystemDirectory, "reg.exe")}\" delete \"HKCU\\{path}\" /f");
            }
            var journal = new JournalService(_paths, _log);
            var service = new AppsService(new StartupService(new RegistryStore(), _log), journal, _log);
            var app = Assert.Single(await service.ListAsync(), a => a.Name == "Faux logiciel de test");
            var result = await service.UninstallAsync(app);
            Assert.True(result.Success, result.Message);
            Assert.DoesNotContain(await service.ListAsync(), a => a.Name == "Faux logiciel de test");
            Assert.Equal(ChangeKind.Uninstall, journal.All.Single().Kind);
            Assert.False((await service.UninstallAsync(app with { Name = "Microsoft Edge" })).Success);
        }
        finally { Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(path, false); }
    }

    public void Dispose() => Directory.Delete(_data, true);
}
