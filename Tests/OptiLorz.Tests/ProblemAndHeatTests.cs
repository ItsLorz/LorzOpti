using System.Buffers.Binary;
using System.ComponentModel;
using System.IO.MemoryMappedFiles;
using System.Net.Http;
using System.Runtime.InteropServices;
using OptiLorz.Core;
using OptiLorz.Infrastructure;
using OptiLorz.Models;
using OptiLorz.Services;

namespace OptiLorz.Tests;

public sealed class ProblemTests
{
    private static RestoreFacts Healthy(uint code = 0) => new(false, true, false, false, 100L << 30, code);

    [Fact]
    public void An_error_without_text_still_gives_a_reason()
    {
        // Le cas signalé : Windows renvoie un code, et rien d'autre.
        var r = ProblemGuide.Fail("Point de restauration indisponible", new COMException("", unchecked((int)0x80041001)));
        Assert.Equal("Point de restauration indisponible : Windows n'a pas donné de raison (code 0x80041001).", r.Message);
        Assert.Equal(ProblemKind.Unexpected, r.Problem);
    }

    public static TheoryData<Exception, ProblemKind> Exceptions => new()
    {
        { new Win32Exception(1223), ProblemKind.AdminRefused },
        { new Win32Exception(5), ProblemKind.AccessDenied },
        { new UnauthorizedAccessException(), ProblemKind.AccessDenied },
        { new Win32Exception(225), ProblemKind.Blocked },
        { new IOException("", unchecked((int)0x80070070)), ProblemKind.DiskFull },
        { new IOException("", unchecked((int)0x80070020)), ProblemKind.FileBusy },
        { new HttpRequestException(), ProblemKind.NoNetwork },
        { new TaskCanceledException(), ProblemKind.TimedOut },
        { new AggregateException(new TimeoutException()), ProblemKind.TimedOut },
        { new InvalidOperationException(" "), ProblemKind.Unexpected }
    };

    [Theory, MemberData(nameof(Exceptions))]
    public void Errors_are_recognised_and_never_blank(Exception e, ProblemKind expected)
    {
        var r = ProblemGuide.Fail("Action", e);
        Assert.Equal(expected, r.Problem);
        Assert.True(r.Message.Length > "Action : ".Length + 8, r.Message);
    }

    [Fact]
    public void A_reason_written_by_OptiLorz_needs_no_other_explanation()
    {
        var r = ProblemGuide.Fail("Raccourci impossible", new IOException("Un autre fichier porte ce nom."));
        Assert.Equal(("Raccourci impossible : Un autre fichier porte ce nom.", ProblemKind.None), (r.Message, r.Problem));
    }

    [Fact]
    public void Restore_point_causes_come_from_what_Windows_reports()
    {
        const uint failed = 0x80041001;
        Assert.Equal(ProblemKind.RestoreSafeMode, ProblemGuide.FindRestoreCause(Healthy(failed) with { SafeMode = true, PolicyOff = true }));
        Assert.Equal(ProblemKind.RestorePolicy, ProblemGuide.FindRestoreCause(Healthy(failed) with { PolicyOff = true, ProtectionOn = false }));
        Assert.Equal(ProblemKind.RestoreOff, ProblemGuide.FindRestoreCause(Healthy(failed) with { ProtectionOn = false }));
        Assert.Equal(ProblemKind.RestoreService, ProblemGuide.FindRestoreCause(Healthy(1058) with { ServiceOff = true }));
        Assert.Equal(ProblemKind.RestoreOff, ProblemGuide.FindRestoreCause(Healthy(1058)));
        Assert.Equal(ProblemKind.RestoreMissing, ProblemGuide.FindRestoreCause(Healthy(0x80041010) with { ProtectionOn = null }));
        Assert.Equal(ProblemKind.RestoreSpace, ProblemGuide.FindRestoreCause(Healthy(failed) with { FreeBytes = 200L << 20 }));
        Assert.Equal(ProblemKind.RestoreBusy, ProblemGuide.FindRestoreCause(Healthy(0x80042316)));
        // Rien d'anormal n'est visible : la cause n'est pas inventée.
        Assert.Equal(ProblemKind.RestoreUnknown, ProblemGuide.FindRestoreCause(Healthy(failed)));
        Assert.Equal(ProblemKind.RestoreUnknown, ProblemGuide.FindRestoreCause(new(false, null, false, false, null, failed)));
    }

    [Fact]
    public void Every_known_problem_says_why_and_what_to_do()
    {
        foreach (var kind in Enum.GetValues<ProblemKind>().Where(k => k != ProblemKind.None))
        {
            var p = ProblemGuide.Explain(kind, "0x80041001");
            Assert.NotNull(p);
            Assert.True(p.Title.Length > 10 && p.Why.Length > 40 && p.Steps.Count > 0, kind.ToString());
            Assert.Equal(p.Action == ProblemAction.None, p.ActionText.Length == 0);
            // Jamais de conseil qui affaiblit la protection du PC.
            var text = string.Join(" ", p.Steps).ToLowerInvariant();
            Assert.DoesNotContain("désactivez votre antivirus", text.Replace("ne désactivez pas", ""));
        }
        Assert.Null(ProblemGuide.Explain(ProblemKind.None));
        Assert.True(ProblemGuide.IsRestore(ProblemKind.RestoreOff) && ProblemGuide.IsRestore(ProblemKind.RestoreUnknown));
        Assert.False(ProblemGuide.IsRestore(ProblemKind.AdminRefused) || ProblemGuide.IsRestore(ProblemKind.None));
    }

    [Fact]
    public void The_report_contains_no_personal_data()
    {
        var text = ProblemGuide.Report("2.3.0", "10.0.26200", ProblemKind.FileBusy, @"Échec : C:\Users\Camille Martin\Jeux\a.exe, compte camille martin", "32", new(2026, 12, 26), "Camille Martin");
        Assert.DoesNotContain("camille", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(@"%USERPROFILE%\Jeux\a.exe", text);
        Assert.Contains("code 32", text);
    }

    [Fact]
    public void The_cause_survives_the_trip_from_the_administrator_process()
    {
        var sent = BrokerResponse.From(OperationResult.Fail("Refus", ProblemKind.RestoreService, "1058"));
        var received = System.Text.Json.JsonSerializer.Deserialize<BrokerResponse>(System.Text.Json.JsonSerializer.Serialize(sent, JsonStore.Options), JsonStore.Options)!.ToFailure();
        Assert.Equal((ProblemKind.RestoreService, "1058", "Refus"), (received.Problem, received.Code, received.Message));
    }
}

public sealed class HeatTests
{
    [Theory]
    [InlineData(HeatPart.Gpu, 65, null, HeatLevel.Normal)]
    [InlineData(HeatPart.Gpu, 83, null, HeatLevel.Warm)]
    [InlineData(HeatPart.Gpu, 90, null, HeatLevel.Hot)]
    [InlineData(HeatPart.Cpu, 84, null, HeatLevel.Normal)]
    [InlineData(HeatPart.Cpu, 96, null, HeatLevel.Hot)]
    [InlineData(HeatPart.Disk, 72, 84.0, HeatLevel.Normal)] // la limite du disque prime
    [InlineData(HeatPart.Disk, 72, null, HeatLevel.Hot)]
    [InlineData(HeatPart.Disk, 72, 0.0, HeatLevel.Hot)]     // limite absurde ignorée
    public void Verdicts(HeatPart part, double celsius, double? warning, HeatLevel expected) => Assert.Equal(expected, Heat.Judge(part, celsius, warning));

    [Fact]
    public void Nothing_is_announced_without_a_measure()
    {
        Assert.Equal(HeatLevel.Unknown, Heat.Judge(HeatPart.Cpu, null));
        Assert.Equal("Non lisible", Heat.Word(HeatLevel.Unknown));
        Assert.Equal("", Heat.Advice(HeatPart.Cpu, HeatLevel.Unknown));
    }

    [Fact]
    public void A_frozen_board_sensor_is_never_believed()
    {
        var frozen = new ZoneFilter();
        for (var i = 0; i < 50; i++) Assert.Null(frozen.Accept(27.9));
        var alive = new ZoneFilter();
        Assert.Null(alive.Accept(45));
        Assert.Equal(47, alive.Accept(47));
        Assert.Equal(45, alive.Accept(45));
        Assert.Null(alive.Accept(-273));
        Assert.Null(alive.Accept(null));
    }

    internal static byte[] CoreTemp(float[] temperatures, bool fahrenheit = false, bool delta = false)
    {
        var d = new byte[4096];
        BinaryPrimitives.WriteUInt32LittleEndian(d.AsSpan(1024), 100);
        BinaryPrimitives.WriteUInt32LittleEndian(d.AsSpan(1536), (uint)temperatures.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(d.AsSpan(1540), 1);
        for (var i = 0; i < temperatures.Length; i++) BinaryPrimitives.WriteSingleLittleEndian(d.AsSpan(1544 + i * 4), temperatures[i]);
        (d[2684], d[2685]) = ((byte)(fahrenheit ? 1 : 0), (byte)(delta ? 1 : 0));
        return d;
    }

    private static byte[] Afterburner(params (uint Source, float Value)[] entries)
    {
        const int header = 32, size = 1324;
        var d = new byte[header + size * entries.Length];
        uint[] head = [0x4D41484D, 0x20000, header, (uint)entries.Length, size];
        for (var i = 0; i < head.Length; i++) BinaryPrimitives.WriteUInt32LittleEndian(d.AsSpan(i * 4), head[i]);
        for (var i = 0; i < entries.Length; i++)
        {
            BinaryPrimitives.WriteSingleLittleEndian(d.AsSpan(header + i * size + 1300), entries[i].Value);
            BinaryPrimitives.WriteUInt32LittleEndian(d.AsSpan(header + i * size + 1320), entries[i].Source);
        }
        return d;
    }

    [Fact]
    public void Core_Temp_layout()
    {
        Assert.Equal(61, SharedHeat.ParseCoreTemp(CoreTemp([55, 61, 58]))!.Value, 3);
        Assert.Equal(60, SharedHeat.ParseCoreTemp(CoreTemp([140], fahrenheit: true))!.Value, 3);
        Assert.Equal(70, SharedHeat.ParseCoreTemp(CoreTemp([45, 30], delta: true))!.Value, 3);
        Assert.Null(SharedHeat.ParseCoreTemp(new byte[4096]));
        Assert.Null(SharedHeat.ParseCoreTemp(new byte[100]));
    }

    [Fact]
    public void Afterburner_layout()
    {
        Assert.Equal(66.5, SharedHeat.ParseAfterburner(Afterburner((0x00, 71), (0x80, 66.5f)))!.Value, 3);
        Assert.Null(SharedHeat.ParseAfterburner(Afterburner((0x00, 71))));
        Assert.Null(SharedHeat.ParseAfterburner(Afterburner((0x80, float.MaxValue)))); // valeur « indisponible » d'Afterburner
        Assert.Null(SharedHeat.ParseAfterburner(new byte[64]));
    }

    [Fact]
    public void Foreign_memory_can_never_crash_the_reader()
    {
        // Le contenu appartient à un autre programme : il peut être faux, tronqué ou malveillant.
        var random = new Random(42);
        for (var i = 0; i < 4000; i++)
        {
            var d = i % 2 == 0 ? CoreTemp([50, 60]) : Afterburner((0x80, 60));
            for (var n = random.Next(1, 40); n > 0; n--) d[i % 2 == 0 ? random.Next(d.Length) : random.Next(4, Math.Min(d.Length, 40))] = (byte)random.Next(256);
            var cut = d.AsSpan(0, random.Next(d.Length + 1));
            foreach (var t in new[] { SharedHeat.ParseCoreTemp(cut), SharedHeat.ParseAfterburner(cut) }) Assert.True(t is null or (> 5 and < 130));
        }
    }
}

public sealed class GameHeatTests : TempFolderTest
{
    private DateTimeOffset _now = new(2026, 12, 26, 20, 0, 0, TimeSpan.Zero);
    private string FilePath => Path.Combine(Root, "derniere-partie.json");

    [Fact]
    public void The_last_game_keeps_its_highest_and_average_temperatures()
    {
        var gpu = new Queue<double?>([60, 72, null, 66]);
        var recorder = new GameHeatRecorder(FilePath, () => (null, gpu.Dequeue()), Log, () => _now);
        recorder.Begin("Valorant");
        for (var i = 0; i < 4; i++) recorder.Sample();
        _now = _now.AddMinutes(52);
        recorder.Finish();
        var g = LastGameStore.Read(FilePath)!;
        Assert.Equal(("Valorant", 72.0, 66.0, null), (g.Name, g.GpuMax!.Value, g.GpuAverage!.Value, g.CpuMax));
        Assert.Equal(TimeSpan.FromMinutes(52), g.Length);
    }

    [Fact]
    public void Short_launches_and_unread_games_do_not_replace_the_last_one()
    {
        double? gpu = 70;
        var recorder = new GameHeatRecorder(FilePath, () => (null, gpu), Log, () => _now);
        void Play(string name, int minutes) { recorder.Begin(name); recorder.Sample(); _now = _now.AddMinutes(minutes); recorder.Finish(); }
        Play("CS2", 30);
        Play("Raté", 1);
        gpu = null;
        Play("Sans capteur", 30);
        Assert.Equal("CS2", LastGameStore.Read(FilePath)!.Name);
        gpu = 65;
        Play("Rocket League", 10);
        Assert.Equal("Rocket League", LastGameStore.Read(FilePath)!.Name);
        Assert.False(File.Exists(FilePath + ".bak"));
    }

    [Fact]
    public void A_damaged_file_is_ignored()
    {
        File.WriteAllText(FilePath, "{ cassé");
        Assert.Null(LastGameStore.Read(FilePath));
        Assert.Null(LastGameStore.Read(FilePath + ".absent"));
    }
}

public sealed class DesktopShortcutTests : TempFolderTest
{
    private readonly string _notepad = Path.Combine(Environment.SystemDirectory, "notepad.exe");
    private DesktopShortcut Desktop => new(Root);
    private string Link => Path.Combine(Root, "OptiLorz.lnk");
    private string Copy(string folder)
    {
        var exe = Path.Combine(Directory.CreateDirectory(Path.Combine(Root, folder)).FullName, "OptiLorz.exe");
        File.Copy(_notepad, exe);
        return exe;
    }

    [Fact]
    public void Creates_reads_and_removes_its_own_shortcut_only()
    {
        var exe = Copy("é accents");
        Assert.False(Desktop.Exists);
        Desktop.Create(exe);
        Assert.True(Desktop.Exists);
        Assert.Equal(exe, Desktop.Target(), ignoreCase: true);
        Desktop.Remove();
        Assert.False(File.Exists(Link));
        Assert.True(File.Exists(exe));
    }

    [Fact]
    public void Someone_elses_file_is_never_replaced_or_deleted()
    {
        File.WriteAllText(Link, "autre chose");
        Assert.Throws<IOException>(() => Desktop.Create(Copy("app")));
        Desktop.Remove();
        Assert.Equal("autre chose", File.ReadAllText(Link));
    }

    [Fact]
    public void Follows_a_moved_program_but_never_comes_back_after_a_deletion()
    {
        string first = Copy("avant"), second = Copy("après");
        Assert.False(Desktop.Repair(first));
        Assert.False(File.Exists(Link));
        Desktop.Create(first);
        Assert.False(Desktop.Repair(second)); // même version, ancien programme toujours là
        File.Delete(first);
        Assert.True(Desktop.Repair(second));
        Assert.Equal(second, Desktop.Target(), ignoreCase: true);
        Assert.False(Desktop.Repair(second));
    }

    [Fact]
    public void Useless_when_the_program_is_already_on_the_desktop()
    {
        Assert.True(Desktop.IsUseless(Path.Combine(Root, "OptiLorz.exe")));
        Assert.False(Desktop.IsUseless(Path.Combine(Root, "sous-dossier", "OptiLorz.exe")));
    }
}

[Trait("Category", "Reel")]
public sealed class RealHeatTests
{
    [Fact]
    public void The_system_drive_is_found_and_its_temperature_is_plausible()
    {
        var disk = HeatSensors.DiskOf(Environment.SystemDirectory[0]);
        Assert.NotNull(disk);
        // Un disque peut ne rien communiquer (machine virtuelle) ; s'il répond, la valeur doit tenir debout.
        if (HeatSensors.Disk(disk.Value) is { } heat) Assert.InRange(heat.Celsius, 10, 95);
        Assert.Null(HeatSensors.Disk(127));
    }

    [Fact]
    public void Shared_memory_of_a_monitoring_tool_is_read()
    {
        // Ne pas écraser la mémoire d'un vrai Core Temp déjà ouvert.
        if (HeatSensors.SharedCpu() is not null) return;
        using var file = MemoryMappedFile.CreateNew("CoreTempMappingObjectEx", 4096);
        using (var view = file.CreateViewAccessor()) view.WriteArray(0, HeatTests.CoreTemp([50, 63]), 0, 4096);
        Assert.Equal((63.0, "Core Temp"), HeatSensors.SharedCpu());
    }

    [Fact]
    public void Reading_the_restore_settings_changes_nothing_and_never_fails()
    {
        var facts = RestorePoints.ReadFacts(0x80041001);
        Assert.Equal(0x80041001u, facts.Code);
        Assert.False(facts.SafeMode);
        Assert.True(facts.FreeBytes > 0);
    }
}
