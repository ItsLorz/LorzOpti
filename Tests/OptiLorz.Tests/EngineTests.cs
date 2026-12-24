using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using OptiLorz.Core;
using OptiLorz.Infrastructure;
using OptiLorz.Models;
using OptiLorz.Services;

namespace OptiLorz.Tests;

public abstract class TempFolderTest : IDisposable
{
    protected string Root { get; } = Directory.CreateTempSubdirectory("optilorz-v2-").FullName;
    private protected AppPaths Paths { get; }
    private protected FileLog Log { get; }

    protected TempFolderTest()
    {
        Paths = new(Path.Combine(Root, "donnees"));
        Log = new(Paths.Logs);
    }

    protected string Make(string relative, bool old = true, string content = "contenu")
    {
        var path = Path.Combine(Root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        if (old)
        {
            File.SetCreationTimeUtc(path, DateTime.UtcNow.AddDays(-3));
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddDays(-3));
        }
        return path;
    }

    protected static void Junction(string link, string target)
    {
        using var p = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"") { CreateNoWindow = true })!;
        p.WaitForExit();
        Assert.True(Directory.Exists(link));
    }

    public void Dispose()
    {
        foreach (var d in new DirectoryInfo(Root).EnumerateDirectories("*", SearchOption.AllDirectories).Where(d => d.Attributes.HasFlag(FileAttributes.ReparsePoint)).ToList()) d.Delete();
        Directory.Delete(Root, true);
        GC.SuppressFinalize(this);
    }
}

public class CpuTests
{
    private const long Mo = 1 << 20;

    [Theory]
    [InlineData("Intel", "13th Gen Intel Core i5-13400F", 6, 4, new[] { 20 }, CpuFamily.IntelHybrid)]
    [InlineData("Intel", "Intel Core i7-9700K", 8, 0, new[] { 12 }, CpuFamily.IntelClassic)]
    [InlineData("AMD", "AMD Ryzen 7 7800X3D 8-Core Processor", 8, 0, new[] { 96 }, CpuFamily.RyzenX3D)]
    [InlineData("AMD", "AMD Ryzen 9 7950X3D 16-Core Processor", 16, 0, new[] { 96, 32 }, CpuFamily.RyzenX3DDual)]
    [InlineData("AMD", "AMD Ryzen 9 9950X3D 16-Core Processor", 16, 0, new int[0], CpuFamily.RyzenX3DDual)]
    [InlineData("AMD", "AMD Ryzen 9 5900X 12-Core Processor", 12, 0, new[] { 32, 32 }, CpuFamily.Ryzen)]
    [InlineData("AMD", "AMD Ryzen AI 9 HX 370", 4, 8, new[] { 16, 8 }, CpuFamily.RyzenHybrid)]
    [InlineData("Qualcomm", "Snapdragon X", 12, 0, new int[0], CpuFamily.Unknown)]
    public void Families_are_recognized(string maker, string name, int fast, int slow, int[] l3, CpuFamily expected) =>
        Assert.Equal(expected, CpuProfile.Detect(maker, name, new(fast, slow, l3.Select(m => m * Mo).ToList())).Family);

    [Fact]
    public void Dual_x3d_leaves_parking_to_windows_and_others_do_not()
    {
        var dual = PowerPlanBlueprint.Build(false, new(CpuFamily.RyzenX3DDual, false));
        var parking = Assert.Single(dual, t => t.FollowsWindows);
        Assert.Null(parking.Ac);
        Assert.Null(parking.Dc);
        foreach (var family in Enum.GetValues<CpuFamily>().Where(f => f != CpuFamily.RyzenX3DDual))
        {
            var plan = PowerPlanBlueprint.Build(false, new(family, false));
            Assert.DoesNotContain(plan, t => t.FollowsWindows);
            Assert.Equal(100u, plan.Single(t => t.Setting == parking.Setting).Ac);
        }
        Assert.Equal(PowerPlanBlueprint.Build(false, new(CpuFamily.Ryzen, false)).Count + 2, PowerPlanBlueprint.Build(false, new(CpuFamily.IntelHybrid, true)).Count);
    }

    [Fact]
    public void Topology_counts_cores_and_level_3_caches()
    {
        static byte[] Entry(int relation, params byte[] body) => [.. BitConverter.GetBytes(relation), .. BitConverter.GetBytes(8 + body.Length), .. body];
        byte[] data =
        [
            .. Entry(0, 1, 1), .. Entry(0, 1, 1), .. Entry(0, 0, 0),
            .. Entry(2, [2, 8, 64, 0, .. BitConverter.GetBytes(1 << 20)]), .. Entry(2, [3, 8, 64, 0, .. BitConverter.GetBytes(96 << 20)])
        ];
        var topology = CpuTopologyReader.Parse(data);
        Assert.Equal((2, 1), (topology.PerformanceCores, topology.EfficientCores));
        Assert.Equal([96 * Mo], topology.L3Bytes);
        // Données tronquées : lecture arrêtée proprement.
        Assert.Equal(CpuTopology.Unknown, CpuTopologyReader.Parse([1, 2, 3, 4, 255, 255, 255, 127]));
    }
}

public class NewRulesTests
{
    [Theory]
    [InlineData(@"C:\Jeux\cs2.exe", "Counter-Strike 2")]
    [InlineData(@"C:\Jeux\CS2.EXE", "Counter-Strike 2")]
    [InlineData(@"D:\Perso\monjeu.exe", "monjeu")]
    [InlineData(@"D:\Autre\monjeu.exe", null)]
    [InlineData(@"C:\Jeux\dota2.exe", null)]
    [InlineData(@"C:\Program Files (x86)\Steam\steam.exe", null)]
    [InlineData(@"C:\Windows\explorer.exe", null)]
    public void Only_listed_games_are_boosted(string path, string? expected) =>
        Assert.Equal(expected, GameCatalog.Match(path, [@"D:\Perso\monjeu.exe", "steam.exe", "explorer.exe"], ["dota2.exe"]));

    [Fact]
    public void Built_in_games_are_unique_and_acceptable()
    {
        Assert.Equal(GameCatalog.All.Count, GameCatalog.All.Select(g => g.Executable.ToLowerInvariant()).Distinct().Count());
        Assert.All(GameCatalog.All, g => Assert.Null(GameCatalog.RefuseReason(@"C:\Jeux\" + g.Executable)));
    }

    [Fact] public void Process_lasso_is_reported_once() => Assert.Equal(["Process Lasso"], BoosterConflicts.Find(["ProcessLasso", "processgovernor", "cs2"]));

    [Theory]
    [InlineData(@"\Microsoft\Windows\Defrag\ScheduledDefrag", "", "", true)]
    [InlineData(@"\MicrosoftEdgeUpdateTaskMachineCore", "", @"C:\Program Files (x86)\Microsoft\EdgeUpdate\MicrosoftEdgeUpdate.exe", true)]
    [InlineData(@"\GoogleUpdaterTaskSystem", "Google", @"C:\Program Files\Google\GoogleUpdater\updater.exe", true)]
    [InlineData(@"\SoftLanding\S-1-5-21\ActionCenterTriggerTask", "", "", true)]
    [InlineData(@"\MSIAfterburner", "", "", true)]
    [InlineData(@"\Avast Emergency Update", "", "", true)]
    [InlineData(@"\NvDriverUpdateCheckDaily", "NVIDIA Corporation", "", true)]
    [InlineData(@"\Dossier\..\Microsoft\Tache", "", "", true)]
    [InlineData(@"\CCleaner Update", "Piriform", @"C:\Program Files\CCleaner\CCUpdate.exe", false)]
    [InlineData(@"\Opera GX scheduled assistant", "", @"C:\Jeux\assistant.exe", false)]
    public void Essential_scheduled_tasks_are_protected(string path, string author, string action, bool isProtected) =>
        Assert.Equal(isProtected, AppPolicy.GetTaskProtectionReason(path, author, action) is not null);

    [Fact]
    public void Values_changed_by_another_optimizer_can_be_reset_and_restored()
    {
        var definition = OptimizationCatalog.Find("scheduler-defaults")!;
        // Valeurs réellement posées par d'autres optimiseurs : elles doivent rester restaurables par le processus administrateur.
        foreach (var (name, value) in new[] { ("Win32PrioritySeparation", 40), ("SystemResponsiveness", 0), ("NetworkThrottlingIndex", -1) })
        {
            var write = definition.Writes.Single(w => w.Target.Name == name);
            Assert.True(write.IsSatisfied(null));
            Assert.False(write.IsSatisfied(RegistryValue.DWord(value)));
            Assert.True(BrokerPolicy.IsAllowed(new(write.Target, RegistryValue.DWord(value)), _ => false, out _));
        }
    }

    [Fact]
    public void Apps_are_sorted_with_unknown_values_last()
    {
        InstalledApp App(string n, long? size, int? year) => new() { Id = n, Name = n, SizeBytes = size, InstallDate = year is { } y ? new DateTime(y, 1, 1) : null };
        InstalledApp[] apps = [App("b", null, 2024), App("a", 5, null), App("c", 9, 2025)];
        Assert.Equal(["a", "b", "c"], AppFolders.Sort(apps, AppSort.Name).Select(a => a.Name));
        Assert.Equal(["c", "a", "b"], AppFolders.Sort(apps, AppSort.Size).Select(a => a.Name));
        Assert.Equal(["c", "b", "a"], AppFolders.Sort(apps, AppSort.Date).Select(a => a.Name));
    }

    [Fact]
    public void Shared_folders_are_never_shown_as_an_app_folder()
    {
        var programs = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        Assert.Null(AppFolders.Resolve(programs, @"C:\Windows\Installer\icone.ico", "MsiExec.exe /X{12345678-1234-1234-1234-123456789ABC}"));
        Assert.Null(AppFolders.Resolve(@"C:\", null, null));
        Assert.Null(AppFolders.Resolve(@"\\serveur\partage", null, null));
        var real = Path.Combine(programs, "Common Files");
        Assert.Equal(real, AppFolders.Resolve($"\"{real}\\\"", null, null));
        Assert.Equal(real, AppFolders.Resolve(null, $"\"{real}\\app.exe\",0", null));
    }
}

public sealed class MachineCleanupTests : TempFolderTest
{
    private MachineCleanup Create() => new(Path.Combine(Root, "Windows"), Path.Combine(Root, "ProgramData"));

    [Fact]
    public void Only_old_items_of_known_folders_are_deleted()
    {
        var old = Make(@"Windows\Temp\vieux.tmp");
        var readOnly = Make(@"Windows\Temp\lecture.tmp");
        File.SetAttributes(readOnly, FileAttributes.ReadOnly);
        var nested = Make(@"Windows\Temp\abandon\sous\vieux.dat");
        var recent = Make(@"Windows\Temp\recent.tmp", old: false);
        var system = Make(@"Windows\System32\noyau.dll");
        var report = Make(@"ProgramData\Microsoft\Windows\WER\ReportArchive\app\rapport.wer");

        var service = Create();
        // Une date future ne contourne pas la règle des 24 heures.
        var future = DateTime.UtcNow.AddDays(10);
        var scan = service.Scan(future);
        Assert.Equal(3, scan.Single(c => c.Id == MachineCleanup.WindowsTemp).ItemCount);
        Assert.All(scan, c => Assert.True(c.RequiresAdmin));

        var result = service.Clean([MachineCleanup.WindowsTemp], future);
        Assert.Equal((3, 0), (result.Deleted, result.Skipped));
        Assert.False(File.Exists(old) || File.Exists(readOnly) || Directory.Exists(Path.Combine(Root, @"Windows\Temp\abandon")));
        Assert.True(File.Exists(recent) && File.Exists(system) && File.Exists(report) && !File.Exists(nested));
    }

    [Fact]
    public void A_folder_swapped_for_a_link_does_not_redirect_the_deletion()
    {
        var precious = Make(@"Documents\precieux.txt");
        var temp = Path.Combine(Root, @"Windows\Temp");
        Directory.CreateDirectory(temp);
        var link = Path.Combine(temp, "piege");
        Junction(link, Path.GetDirectoryName(precious)!);

        // Appel direct : simule un lien posé après l'analyse, juste avant la suppression.
        Assert.Null(SafeDelete.Delete(Path.Combine(link, "precieux.txt"), temp, null));
        Assert.Null(SafeDelete.Delete(link, temp, null));
        Assert.Equal(0, Create().Clean([MachineCleanup.WindowsTemp], DateTime.UtcNow).Deleted);
        Assert.True(File.Exists(precious));
    }

    [Fact]
    public void Folders_with_content_are_kept()
    {
        var file = Make(@"Windows\Temp\dossier\a.tmp");
        Assert.Null(SafeDelete.Delete(Path.GetDirectoryName(file)!, Path.Combine(Root, @"Windows\Temp"), null));
        Assert.True(File.Exists(file));
    }

    [Fact]
    public void An_unknown_location_is_refused() => Assert.Throws<KeyNotFoundException>(() => Create().Clean([@"C:\Users"], DateTime.UtcNow));

    [Fact]
    public async Task Machine_folders_need_a_visible_size_and_an_authorization()
    {
        var broker = new FakeBroker(new()) { Cleaned = new(4, 1, 400) };
        var service = new CleanupService(new CleanupGuard(), new JournalService(Paths, Log), broker, Log);
        CleanupCategory Category(string id, bool hidden) => new() { Id = id, Name = id, Description = "", RequiresAdmin = true, NeedsElevatedScan = hidden, ItemCount = hidden ? 0 : 5 };

        var result = await service.CleanAsync([Category(MachineCleanup.WindowsTemp, false), Category(MachineCleanup.ErrorReports, true)]);
        Assert.Equal((4, 1, 400L), (result.Deleted, result.Skipped, result.FreedBytes));
        Assert.Equal([MachineCleanup.WindowsTemp], Assert.Single(broker.Requests).Cleanup!.Categories);

        broker.Accept = false;
        result = await service.CleanAsync([Category(MachineCleanup.WindowsTemp, false)]);
        Assert.Equal(0, result.Deleted);
        Assert.NotNull(result.Warning);
    }

    [Fact]
    public async Task Trim_is_refused_on_a_hard_disk()
    {
        var broker = new FakeBroker(new());
        var service = new CleanupService(new CleanupGuard(), new JournalService(Paths, Log), broker, Log);
        Assert.False((await service.TrimAsync(new("D:", "", 1, 1, DiskKind.Hdd, false))).Success);
        Assert.Empty(broker.Requests);
    }
}

public sealed class CoordinatorV2Tests : TempFolderTest
{
    private const string Task1 = @"\Editeur\Assistant";
    private readonly MemoryRegistry _registry = new();
    private readonly FakeTasks _tasks = new();
    private readonly FakeNvidia _nvidia = new();
    private readonly FakeBroker _broker;
    private readonly JournalService _journal;
    private readonly ChangeCoordinator _coordinator;

    public CoordinatorV2Tests()
    {
        _tasks.States[Task1] = new(Task1, "Editeur", @"C:\App\a.exe", true);
        _broker = new(_registry) { Tasks = _tasks };
        _journal = new(Paths, Log);
        _coordinator = new(_registry, _broker, _journal, new(Paths, Log), Log, _tasks, _nvidia);
    }

    private sealed class FakeNvidia : INvidiaProfiles
    {
        public uint? Value { get; set; }
        public bool Refuse { get; set; }
        public bool IsAvailable => true;
        public NvidiaProfileState? Find(string executable) => executable.EndsWith("cs2.exe", StringComparison.Ordinal) ? new("Counter-strike 2", Value) : null;
        public void Write(string executable, uint? value) { if (Refuse) throw new IOException("refusé"); Value = value; }
    }

    [Fact]
    public async Task Task_is_disabled_with_a_restore_point_then_restored()
    {
        Assert.True((await _coordinator.SetTaskAsync(Task1, false)).Success);
        Assert.True(_broker.Requests.Single().CreateRestorePoint);
        await Task.Delay(20);
        Assert.True((await _coordinator.SetTaskAsync(Task1, true)).Success);
        await Task.Delay(20);
        Assert.True((await _coordinator.SetTaskAsync(Task1, false)).Success);
        // La sauvegarde relue depuis le disque suffit à revenir au tout premier état.
        var journal = new JournalService(Paths, Log);
        var result = await new ChangeCoordinator(_registry, _broker, journal, new(Paths, Log), Log, _tasks, _nvidia).RestoreAsync(journal.Active);
        Assert.True(result.Success, result.Message);
        Assert.True(_tasks.States[Task1].Enabled);
        Assert.Empty(journal.Active);
    }

    [Fact]
    public async Task Refused_authorization_leaves_the_task_unchanged()
    {
        _broker.Accept = false;
        Assert.False((await _coordinator.SetTaskAsync(Task1, false)).Success);
        Assert.True(_tasks.States[Task1].Enabled);
        Assert.Empty(_journal.Active);
    }

    [Fact]
    public async Task Protected_task_never_reaches_the_elevated_process()
    {
        const string path = @"\MicrosoftEdgeUpdateTaskMachineCore";
        _tasks.States[path] = new(path, "", "", true);
        Assert.False((await _coordinator.SetTaskAsync(path, false)).Success);
        Assert.Empty(_broker.Requests);
    }

    [Theory, InlineData(null), InlineData(0u)]
    public async Task Nvidia_setting_returns_to_its_exact_previous_value(uint? before)
    {
        _nvidia.Value = before;
        Assert.True((await _coordinator.SetNvidiaPowerAsync(@"C:\Jeux\cs2.exe", "Counter-Strike 2")).Success);
        Assert.Equal(1u, _nvidia.Value);
        Assert.True(_broker.Requests.Single().CreateRestorePoint);
        Assert.True((await _coordinator.RestoreAsync(_journal.Active)).Success);
        Assert.Equal(before, _nvidia.Value);
    }

    [Fact]
    public async Task Nvidia_is_untouched_without_restore_point_or_known_game()
    {
        Assert.False((await _coordinator.SetNvidiaPowerAsync("inconnu.exe", "Inconnu")).Success);
        _broker.Accept = false;
        Assert.False((await _coordinator.SetNvidiaPowerAsync("cs2.exe", "CS2")).Success);
        Assert.Null(_nvidia.Value);
        Assert.Empty(_journal.All);
    }

    [Fact]
    public void Backups_of_version_1_are_kept_and_reused()
    {
        var old = new AppPaths(Path.Combine(Root, "v1"));
        var record = new ChangeRecord { SourceId = "x", Title = "Ancien réglage", Status = RecordStatus.Applied, Registry = [new() { Target = new(RegistryRoot.CurrentUser, "A", "B"), Label = "L", Before = RegistryValue.Text("avant"), After = RegistryValue.DWord(1) }] };
        JsonStore.Save(old.LegacyJournalFile, new List<ChangeRecord> { record });
        var before = File.ReadAllBytes(old.LegacyJournalFile);

        Assert.Equal(RegistryValue.Text("avant"), new JournalService(old, Log).Active.Single().Registry.Single().Before);
        Assert.EndsWith("backup_state.json", old.JournalFile);
        Assert.True(File.Exists(old.JournalFile));
        Assert.Equal(before, File.ReadAllBytes(old.LegacyJournalFile));
        // Une seconde ouverture lit le nouveau fichier et ne duplique rien.
        Assert.Single(new JournalService(old, Log).All);
    }
}

public sealed class OneClickTests : TempFolderTest
{
    private readonly MemoryRegistry _registry = new();
    private readonly FakeBroker _broker;
    private readonly FakePower _power = new();
    private readonly OneClickService _service;
    private readonly AnalysisResult _analysis;

    private sealed class FakePower : IPowerProfile
    {
        public bool Active { get; set; }
        public Task<bool> IsActiveAsync() => Task.FromResult(Active);
        public Task<OperationResult> ActivateAsync() { Active = true; return Task.FromResult(OperationResult.Ok()); }
    }

    public OneClickTests()
    {
        _broker = new(_registry);
        var optimizations = new OptimizationService(new DiagnosticsService(Log), _registry, Log);
        var coordinator = new ChangeCoordinator(_registry, _broker, new(Paths, Log), new(Paths, Log), Log);
        var states = OptimizationCatalog.All.Select(d => new OptimizationStatus(d, OptimizationState.NotApplied, d.Id != "menu-delay", "", null)).ToList();
        var system = new SystemSnapshot(new("", "", 1, 1, 1), [], new(1, null, null, 1), [], [], new("", "", 26100, 0, "", null, null, null), [], [], false, "");
        _analysis = new(DateTime.Now, system, new(60, []), states, [], 0);
        _service = new(_ => Task.FromResult(_analysis with { Score = new(80, []) }), optimizations, coordinator, _power, () => new(CpuFamily.IntelHybrid, true), Log);
    }

    private static Progress<(double, string)> Silent => new();

    [Fact]
    public async Task Advanced_settings_are_named_but_never_offered()
    {
        var plan = await _service.PrepareAsync(_analysis);
        Assert.Contains(plan.Items, i => i.Id == OneClickService.PowerItem);
        Assert.DoesNotContain(plan.Items, i => OptimizationCatalog.Find(i.Id)?.Risk == RiskLevel.Advanced);
        Assert.False(plan.Items.Single(i => i.Id == "menu-delay").SelectedByDefault);
        Assert.NotEmpty(plan.AdvancedLeftOut);

        // Même demandé explicitement, un réglage avancé n'est pas appliqué.
        Assert.False((await _service.ApplyAsync(plan, ["hags"], false, Silent)).Success);
        Assert.Empty(_registry.Values);
    }

    [Fact]
    public async Task Only_the_selection_is_applied_and_the_score_is_measured_again()
    {
        var plan = await _service.PrepareAsync(_analysis);
        var result = await _service.ApplyAsync(plan, ["transparency", OneClickService.PowerItem], true, Silent);
        Assert.True(result.Success, result.Message);
        Assert.Equal((2, 60, 80), (result.Applied, result.ScoreBefore, result.After!.Score.Score));
        Assert.True(_power.Active);
        Assert.Equal(OptimizationCatalog.Find("transparency")!.Writes.Select(w => w.Target), _registry.Values.Keys);
    }

    [Fact]
    public async Task Refused_restore_point_stops_everything()
    {
        _broker.Accept = false;
        var plan = await _service.PrepareAsync(_analysis);
        Assert.False((await _service.ApplyAsync(plan, plan.Items.Select(i => i.Id).ToList(), true, Silent)).Success);
        Assert.Empty(_registry.Values);
        Assert.False(_power.Active);
    }

    [Fact]
    public async Task One_failure_is_reported_and_does_not_block_the_others()
    {
        _registry.RefuseWrite = t => t.Name == "Enabled";
        var result = await _service.ApplyAsync(await _service.PrepareAsync(_analysis), ["personalized-ads", "transparency"], false, Silent);
        Assert.False(result.Success);
        Assert.Equal(1, result.Applied);
        Assert.Single(result.Failures);
    }
}

public sealed class GameBoosterTests : TempFolderTest
{
    private static readonly Guid Normal = Guid.NewGuid(), Ours = Guid.NewGuid(), Other = Guid.NewGuid();
    private readonly FakeProcesses _processes = new();
    private readonly FakeSwitch _power = new();
    private readonly AppSettings _settings = new() { OptiLorzSchemeId = Ours };

    private sealed class FakeProcesses : IProcessControl
    {
        public Dictionary<int, (RunningProcess Process, ProcessPriorityClass Priority, TaskCompletionSource Exit)> Running { get; } = [];
        public bool Refuse { get; set; }
        public int Attempts { get; private set; }
        public void Add(int id, string path) => Running[id] = (new(id, 1000 + id, path), ProcessPriorityClass.Normal, new());
        public void Close(int id) { Running.Remove(id, out var p); p.Exit.SetResult(); }
        public RunningProcess? Describe(int id) => Running.TryGetValue(id, out var p) ? p.Process : null;
        public ProcessPriorityClass? GetPriority(RunningProcess process) => Running.TryGetValue(process.Id, out var p) ? p.Priority : null;
        public bool SetPriority(RunningProcess process, ProcessPriorityClass priority)
        {
            Attempts++;
            if (Refuse || !Running.TryGetValue(process.Id, out var p)) return false;
            Running[process.Id] = p with { Priority = priority };
            return true;
        }
        public Task WaitForExitAsync(RunningProcess process, CancellationToken ct) => Running.TryGetValue(process.Id, out var p) ? p.Exit.Task.WaitAsync(ct) : Task.CompletedTask;
    }

    /// <summary>Processus planté : il ne voit plus jamais la fermeture d'un jeu et n'écrit donc plus rien.</summary>
    private sealed class CrashedProcesses(FakeProcesses inner) : IProcessControl
    {
        public RunningProcess? Describe(int id) => inner.Describe(id);
        public ProcessPriorityClass? GetPriority(RunningProcess process) => inner.GetPriority(process);
        public bool SetPriority(RunningProcess process, ProcessPriorityClass priority) => inner.SetPriority(process, priority);
        public Task WaitForExitAsync(RunningProcess process, CancellationToken ct) => Task.Delay(Timeout.Infinite, ct);
    }

    private sealed class FakeSwitch : IPowerSwitch
    {
        public Guid Active { get; set; } = Normal;
        public Guid GetActive() => Active;
        public IReadOnlyList<PowerSchemeInfo> List() => [new(Normal, "Équilibré", Active == Normal), new(Ours, PowerPlanBlueprint.Name, Active == Ours), new(Other, "Autre", Active == Other)];
        public void SetActive(Guid scheme) => Active = scheme;
    }

    private GameBoosterService Create() => new(Paths.BoosterStateFile, () => _settings, _processes, _power, Log);
    private GameBoosterService CreateThenCrash() => new(Paths.BoosterStateFile, () => _settings, new CrashedProcesses(_processes), _power, Log);

    private static async Task Until(Func<bool> condition)
    {
        for (var i = 0; i < 200 && !condition(); i++) await Task.Delay(10);
        Assert.True(condition());
    }

    [Fact]
    public async Task Game_is_boosted_then_everything_returns_to_normal()
    {
        await using var booster = Create();
        _processes.Add(1, @"C:\Jeux\cs2.exe");
        _processes.Add(2, @"C:\Apps\notes.exe");
        await booster.OnForegroundAsync(2);
        Assert.Equal(Normal, _power.Active);

        await booster.OnForegroundAsync(1);
        await booster.OnForegroundAsync(1);
        Assert.Equal((Ours, ProcessPriorityClass.High, 1), (_power.Active, _processes.Running[1].Priority, _processes.Attempts));
        _processes.Close(1);
        await Until(() => booster.Games.Count == 0 && _power.Active == Normal);
    }

    [Fact]
    public async Task Anti_cheat_refusal_is_tried_once_and_the_profile_still_applies()
    {
        _processes.Refuse = true;
        await using var booster = Create();
        _processes.Add(1, @"C:\Riot\VALORANT-Win64-Shipping.exe");
        for (var i = 0; i < 5; i++) await booster.OnForegroundAsync(1);
        Assert.Equal((1, Ours), (_processes.Attempts, _power.Active));
    }

    [Fact]
    public async Task Profile_is_restored_only_after_the_last_game()
    {
        await using var booster = Create();
        _processes.Add(1, @"C:\Jeux\cs2.exe");
        _processes.Add(2, @"C:\Jeux\dota2.exe");
        await booster.OnForegroundAsync(1);
        await booster.OnForegroundAsync(2);
        _processes.Close(1);
        await Until(() => booster.Games.Count == 1);
        Assert.Equal(Ours, _power.Active);
        _processes.Close(2);
        await Until(() => _power.Active == Normal);
    }

    [Fact]
    public async Task A_profile_chosen_by_hand_during_the_game_is_kept()
    {
        await using var booster = Create();
        _processes.Add(1, @"C:\Jeux\cs2.exe");
        await booster.OnForegroundAsync(1);
        _power.Active = Other;
        _processes.Close(1);
        await Until(() => booster.Games.Count == 0);
        Assert.Equal(Other, _power.Active);
    }

    [Fact]
    public async Task Stopping_restores_a_running_game()
    {
        _processes.Add(1, @"C:\Jeux\cs2.exe");
        await using (var booster = Create()) await booster.OnForegroundAsync(1);
        Assert.Equal((ProcessPriorityClass.Normal, Normal), (_processes.Running[1].Priority, _power.Active));
    }

    [Fact]
    public async Task State_left_by_a_crash_is_repaired_at_the_next_start()
    {
        _processes.Add(1, @"C:\Jeux\cs2.exe");
        // Arrêt brutal : l'instance n'est jamais libérée.
        await CreateThenCrash().OnForegroundAsync(1);
        Assert.Equal(Ours, _power.Active);

        await using (var resumed = Create())
        {
            await resumed.RecoverAsync();
            Assert.Single(resumed.Games);
            Assert.Equal(Ours, _power.Active);
        }
        await CreateThenCrash().OnForegroundAsync(1);
        _processes.Running.Remove(1);
        await using var next = Create();
        await next.RecoverAsync();
        Assert.Empty(next.Games);
        Assert.Equal(Normal, _power.Active);
    }

    [Fact]
    public async Task Nothing_changes_if_the_initial_state_cannot_be_saved()
    {
        Directory.CreateDirectory(Paths.BoosterStateFile + ".tmp");
        _processes.Add(1, @"C:\Jeux\cs2.exe");
        await Create().OnForegroundAsync(1);
        Assert.Equal((0, Normal), (_processes.Attempts, _power.Active));
    }

    [Fact]
    public async Task Options_are_respected()
    {
        (_settings.BoosterRaisePriority, _settings.BoosterSwitchPower) = (false, false);
        await using var booster = Create();
        _processes.Add(1, @"C:\Jeux\cs2.exe");
        await booster.OnForegroundAsync(1);
        Assert.Equal((0, Normal), (_processes.Attempts, _power.Active));
    }
}

public sealed class UpdateTests : TempFolderTest
{
    private static readonly Version Current = new(2, 0, 0, 0);
    private static readonly byte[] Payload = Encoding.UTF8.GetBytes("nouvelle version");
    private static string Sha(byte[] data) => Convert.ToHexStringLower(SHA256.HashData(data));

    private sealed class Server(Dictionary<string, byte[]> files) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(files.TryGetValue(Path.GetFileName(request.RequestUri!.AbsolutePath), out var data) ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(data) } : new HttpResponseMessage(HttpStatusCode.NotFound));
    }

    private static string Json(string tag, string? sha = null, string host = "https://github.com/ItsLorz/LorzOpti", bool checksum = true)
    {
        string Asset(string name, long size, string? digest) => $$"""{"name":"{{name}}","size":{{size}},"digest":{{(digest is null ? "null" : $"\"sha256:{digest}\"")}},"browser_download_url":"{{host}}/releases/download/{{tag}}/{{name}}"}""";
        return $$"""{"tag_name":"{{tag}}","body":"### Ajouts","assets":[{{Asset("OptiLorz.exe", Payload.Length, sha ?? Sha(Payload))}}{{(checksum ? "," + Asset("OptiLorz.exe.sha256", 80, null) : "")}}]}""";
    }

    [Theory]
    [InlineData("v1.1.0", false), InlineData("v2.0.0", false), InlineData("v2.0.1", true), InlineData("v2.1", true), InlineData("v10.0.0", true), InlineData("bizarre", false)]
    public void Only_newer_versions_are_offered(string tag, bool expected) => Assert.Equal(expected, UpdateService.Read(Json(tag), Current).Release is not null);

    [Fact]
    public void Release_details_are_read()
    {
        var release = UpdateService.Read(Json("v2.0.1"), Current).Release!;
        Assert.Equal(("### Ajouts", new Version(2, 0, 1)), (release.Changelog, release.Version));
    }

    [Fact]
    public void Program_folder_is_checked_before_downloading_and_left_clean()
    {
        var exe = Path.Combine(Root, "OptiLorz.exe");
        Assert.True(UpdateService.CanReplace(exe));
        Assert.Empty(Directory.GetFiles(Root, "*.essai"));
        Assert.False(UpdateService.CanReplace(Path.Combine(Root, "absent", "OptiLorz.exe")));
    }

    [Fact]
    public void Foreign_address_or_missing_checksum_cannot_be_installed()
    {
        foreach (var json in new[] { Json("v3.0.0", host: "https://github.com/Autre/Depot"), Json("v3.0.0", host: "http://github.com/ItsLorz/LorzOpti"), Json("v3.0.0", checksum: false) })
        {
            var check = UpdateService.Read(json, Current);
            Assert.Null(check.Release);
            Assert.StartsWith("https://github.com/ItsLorz/LorzOpti/", check.PageUrl);
        }
    }

    private async Task<(OperationResult Result, string? File)> Download(byte[] served, string published, string? digest = null)
    {
        var release = UpdateService.Read(Json("v2.0.1", digest), Current).Release!;
        var service = new UpdateService(Paths, Log, new Server(new() { ["OptiLorz.exe"] = served, ["OptiLorz.exe.sha256"] = Encoding.ASCII.GetBytes(published + "  OptiLorz.exe\r\n") }));
        return await service.DownloadAsync(release, Current);
    }

    [Fact]
    public async Task Verified_file_is_kept()
    {
        var (result, file) = await Download(Payload, Sha(Payload));
        Assert.True(result.Success, result.Message);
        Assert.Equal(Payload, File.ReadAllBytes(file!));
    }

    [Fact]
    public async Task Altered_files_are_refused_and_removed()
    {
        var altered = Payload.ToArray();
        altered[0]++;
        Assert.Null((await Download(altered, Sha(Payload))).File);
        Assert.Null((await Download([.. Payload, 1], Sha(Payload))).File);
        Assert.Null((await Download(altered, Sha(altered))).File);
        Assert.Null((await Download(Payload, "pas une empreinte")).File);
        Assert.Empty(Directory.Exists(Paths.Updates) ? Directory.GetFiles(Paths.Updates) : []);
    }

    [Fact]
    public async Task Replacement_waits_for_the_old_program_and_keeps_a_copy()
    {
        var target = Make("App.exe", content: "ancienne");
        var source = Make("Telecharge.exe", content: "nouvelle");
        var backup = Path.Combine(Paths.Updates, "precedente.exe");
        var used = File.Open(target, FileMode.Open, FileAccess.Read, FileShare.Read);
        var replace = UpdateInstaller.ReplaceAsync(source, target, backup, Log, attempts: 10);
        await Task.Delay(300);
        Assert.False(replace.IsCompleted);
        await used.DisposeAsync();
        Assert.True((await replace).Success);
        Assert.Equal(("nouvelle", "ancienne"), (File.ReadAllText(target), File.ReadAllText(backup)));
        Assert.False(File.Exists(target + ".nouveau"));
    }

    [Fact]
    public async Task Failed_replacement_leaves_the_old_program_in_place()
    {
        var target = Make("App.exe", content: "ancienne");
        await using (File.Open(target, FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.False((await UpdateInstaller.ReplaceAsync(Make("Telecharge.exe"), target, Path.Combine(Root, "copie.exe"), Log, attempts: 1)).Success);
        Assert.Equal("ancienne", File.ReadAllText(target));
        Assert.False(File.Exists(target + ".nouveau"));
    }
}

/// <summary>Essais sur le vrai Windows, sans aucune modification durable.</summary>
[Trait("Category", "Reel")]
public sealed class RealEngineTests : TempFolderTest
{
    [Fact]
    public async Task Priority_of_a_real_process_is_raised_then_restored()
    {
        using var child = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "ping.exe"), "-n 60 127.0.0.1") { CreateNoWindow = true, UseShellExecute = false })!;
        try
        {
            var control = new ProcessControl();
            var process = control.Describe(child.Id)!;
            Assert.EndsWith("ping.exe", process.Path, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(ProcessPriorityClass.Normal, control.GetPriority(process));
            Assert.True(control.SetPriority(process, ProcessPriorityClass.High));
            child.Refresh();
            Assert.Equal(ProcessPriorityClass.High, child.PriorityClass);
            Assert.False(control.SetPriority(process, ProcessPriorityClass.RealTime));
            Assert.True(control.SetPriority(process, ProcessPriorityClass.Normal));
            // Même numéro, autre heure de démarrage : ce n'est pas le même programme.
            Assert.False(control.SetPriority(process with { StartTime = 1 }, ProcessPriorityClass.High));

            var exit = control.WaitForExitAsync(process, default);
            await Task.Delay(200);
            Assert.False(exit.IsCompleted);
            child.Kill();
            await exit.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally { if (!child.HasExited) child.Kill(); }
    }

    [Fact]
    public void Foreground_watcher_starts_and_stops()
    {
        var watch = Stopwatch.StartNew();
        new ForegroundWatcher(_ => { }).Dispose();
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2));
    }

    [Fact]
    public async Task Hardware_details_match_this_pc()
    {
        using var service = new DiagnosticsService(Log);
        var s = await service.GetSnapshotAsync();
        Assert.Equal(s.Cpu.Cores, s.Cpu.Topology.PerformanceCores + s.Cpu.Topology.EfficientCores);
        Assert.NotEmpty(s.Cpu.Topology.L3Bytes);
        Assert.NotEqual(CpuFamily.Unknown, CpuDetector.Current.Family);
        service.ReadLive(s.Cpu, s.MainGpu);
        await Task.Delay(1000);
        var live = service.ReadLive(s.Cpu, s.MainGpu);
        if (s.MainGpu?.Vendor != "NVIDIA") return;
        Assert.InRange(live.GpuMemoryUsed!.Value, 1ul, s.MainGpu.VramBytes!.Value);
        Assert.InRange(live.GpuCoreMhz!.Value, 50, 5000);
        Assert.InRange(live.GpuTemperature!.Value, 5, 110);
    }

    [Fact]
    public void Nvidia_profiles_can_be_read()
    {
        var nvidia = new NvidiaProfiles();
        if (!nvidia.IsAvailable) return;
        Assert.NotNull(nvidia.Find("cs2.exe"));
        Assert.Null(nvidia.Find("optilorz-jeu-inexistant.exe"));
    }

    [Fact]
    public async Task Store_apps_have_a_folder_and_a_size()
    {
        var service = new AppsService(new StartupService(new RegistryStore(), Log), new JournalService(Paths, Log), Log);
        var apps = await service.ListAsync();
        Assert.Contains(apps, a => a.Kind == AppKind.Classic && a.InstallLocation is not null);
        var store = apps.First(a => a.Kind == AppKind.Store && a.InstallLocation is not null && a.Name.Contains("Calc", StringComparison.OrdinalIgnoreCase));
        Assert.True(await service.MeasureAsync(store) > 0);
    }

    [Fact]
    public void Elevated_process_refuses_a_forged_request()
    {
        BrokerResponse Send(BrokerRequest request)
        {
            var name = "OptiLorz-" + Guid.NewGuid().ToString("N");
            using var pipe = new System.IO.Pipes.NamedPipeServerStream(name, System.IO.Pipes.PipeDirection.In, 1, System.IO.Pipes.PipeTransmissionMode.Byte, System.IO.Pipes.PipeOptions.Asynchronous);
            var host = Task.Run(() => BrokerHost.Run([ElevationBroker.Argument, name, Convert.ToBase64String(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(request, JsonStore.Options))]));
            pipe.WaitForConnection();
            using var reader = new StreamReader(pipe);
            var response = System.Text.Json.JsonSerializer.Deserialize<BrokerResponse>(reader.ReadToEnd(), JsonStore.Options)!;
            host.Wait();
            return response;
        }
        Assert.False(Send(new(false, "", []) { Cleanup = new(true, [@"C:\Users"], DateTime.UtcNow) }).Success);
        Assert.False(Send(new(false, "", []) { Tasks = [new(@"\Microsoft\Windows\Defrag\ScheduledDefrag", false)] }).Success);
        Assert.False(Send(new(false, "", []) { TrimVolume = '&' }).Success);
        // Analyse seule : lecture sans suppression, avec les trois emplacements prévus.
        Assert.Equal(3, Send(new(false, "", []) { Cleanup = new(false, [], DateTime.UtcNow) }).Categories.Count);
    }
}
