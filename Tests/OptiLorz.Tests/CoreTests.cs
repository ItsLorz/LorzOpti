using OptiLorz.Core;
using OptiLorz.Models;

namespace OptiLorz.Tests;

public class ScoreTests
{
    private static readonly ScoreInputs Perfect = new()
    {
        SystemFreePercent = 50, SystemDisk = DiskKind.Nvme, RamAvailablePercent = 70, StartupEnabled = 3, GameMode = true, BackgroundRecording = false,
        MaxProcessorStateAc = 100, TempBytes = 0, Antivirus = true, Firewall = true, CurrentHz = 144, MaxHz = 144
    };

    [Fact]
    public void Perfect_configuration_scores_100()
    {
        var report = ScoreCalculator.Compute(Perfect);
        Assert.Equal(100, report.Score);
        Assert.Equal(100, report.Criteria.Sum(c => c.MaxPoints));
    }

    [Fact]
    public void Worst_configuration_scores_0() => Assert.Equal(0, ScoreCalculator.Compute(new()
    {
        SystemFreePercent = 1, SystemDisk = DiskKind.Hdd, RamAvailablePercent = 5, StartupEnabled = 40, GameMode = false, BackgroundRecording = true,
        MaxProcessorStateAc = 50, TempBytes = 50L << 30, Antivirus = false, Firewall = false, CurrentHz = 60, MaxHz = 240
    }).Score);

    [Fact]
    public void Unmeasured_criteria_are_excluded_not_penalized()
    {
        var report = ScoreCalculator.Compute(Perfect with { CurrentHz = null, RamAvailablePercent = null });
        Assert.Equal(100, report.Score);
        Assert.Equal(2, report.Criteria.Count(c => !c.IsMeasured));
    }

    [Fact]
    public void No_score_is_given_without_enough_measurements() => Assert.Null(ScoreCalculator.Compute(new() { GameMode = true }).Score);
}

public class BrokerPolicyTests
{
    private static bool Allowed(BrokerWrite w, bool startupExists = true) => BrokerPolicy.IsAllowed(w, _ => startupExists, out _);
    private static RegistryTarget Hags => OptimizationCatalog.Find("hags")!.Writes[0].Target;

    [Fact] public void Catalog_values_are_allowed() => Assert.True(Allowed(new(Hags, RegistryValue.DWord(2))));
    [Fact] public void Unexpected_value_is_refused() => Assert.False(Allowed(new(Hags, RegistryValue.DWord(99))));
    [Fact] public void Wrong_type_is_refused() => Assert.False(Allowed(new(Hags, RegistryValue.Text("2"))));

    [Theory]
    [InlineData(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", "Evil")]
    [InlineData(@"SOFTWARE\Policies\Microsoft\Windows Defender", "DisableAntiSpyware")]
    [InlineData(@"SYSTEM\CurrentControlSet\Services\mpssvc", "Start")]
    [InlineData(@"SYSTEM\CurrentControlSet\Control\GraphicsDrivers\..\Lsa", "HwSchMode")]
    public void Anything_outside_the_whitelist_is_refused(string path, string name) =>
        Assert.False(Allowed(new(new(RegistryRoot.LocalMachine, path, name), RegistryValue.DWord(1))));

    [Fact]
    public void User_hive_never_goes_through_elevation() =>
        Assert.False(Allowed(new(OptimizationCatalog.Find("game-mode")!.Writes[0].Target, RegistryValue.DWord(1))));

    [Fact]
    public void Startup_needs_an_existing_entry_and_the_exact_format()
    {
        var target = new RegistryTarget(RegistryRoot.LocalMachine, StartupApproval.Run, "App");
        Assert.True(Allowed(new(target, StartupApproval.Build(false, DateTime.UtcNow))));
        Assert.False(Allowed(new(target, StartupApproval.Build(false, DateTime.UtcNow)), startupExists: false));
        Assert.False(Allowed(new(target, RegistryValue.Bytes(new byte[4000]))));
    }
}

public class CatalogTests
{
    [Fact] public void Ids_are_unique() => Assert.Equal(OptimizationCatalog.All.Count, OptimizationCatalog.All.Select(o => o.Id).Distinct().Count());

    [Fact]
    public void Catalog_never_targets_security_or_updates()
    {
        string[] forbidden = ["defender", "firewall", "mpssvc", "wuauserv", "windowsupdate", "deviceguard", @"\services\", "lsa"];
        foreach (var w in OptimizationCatalog.All.SelectMany(o => o.Writes))
            Assert.DoesNotContain(forbidden, f => w.Target.Display.Contains(f, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Every_machine_write_is_advanced_and_whitelisted()
    {
        foreach (var o in OptimizationCatalog.All.Where(o => o.RequiresAdmin))
        {
            Assert.Equal(RiskLevel.Advanced, o.Risk);
            foreach (var w in o.Writes) Assert.True(BrokerPolicy.IsAllowed(new(w.Target, w.Desired(null)), _ => false, out _));
        }
    }

    [Fact]
    public void Desired_value_always_satisfies_its_own_check()
    {
        foreach (var w in OptimizationCatalog.All.SelectMany(o => o.Writes)) Assert.True(w.IsSatisfied(w.Desired(null)), w.Target.Display);
    }

    [Fact]
    public void Token_string_keeps_other_settings()
    {
        Assert.Equal("VRROptimizeEnable=0;SwapEffectUpgradeEnable=1;", TokenString.Set("VRROptimizeEnable=0;SwapEffectUpgradeEnable=0;", "SwapEffectUpgradeEnable", "1"));
        Assert.Equal("SwapEffectUpgradeEnable=1;", TokenString.Set(null, "SwapEffectUpgradeEnable", "1"));
    }
}

public class StartupApprovalTests
{
    [Theory, InlineData(true), InlineData(false)]
    public void State_survives_a_round_trip(bool enabled) => Assert.Equal(enabled, StartupApproval.IsEnabled(StartupApproval.Build(enabled, DateTime.UtcNow)));

    [Fact] public void Missing_value_means_enabled() => Assert.True(StartupApproval.IsEnabled(null));
}

public class AppPolicyTests
{
    [Theory]
    [InlineData("Microsoft Edge")]
    [InlineData("Microsoft Edge WebView2 Runtime")]
    [InlineData("Microsoft Visual C++ 2015-2022 Redistributable (x64) - 14.40")]
    [InlineData("Microsoft Windows Desktop Runtime - 8.0.6 (x64)")]
    [InlineData("Microsoft .NET Runtime - 8.0.6 (x64)")]
    [InlineData("NVIDIA Pilote graphique 566.36")]
    [InlineData("NVIDIA PhysX System Software 9.23")]
    [InlineData("Realtek Audio Driver")]
    [InlineData("AMD Software")]
    [InlineData("Windows Security")]
    public void Essential_software_is_protected(string name) => Assert.NotNull(AppPolicy.GetProtectionReason(name));

    [Theory]
    [InlineData("Steam"), InlineData("Discord"), InlineData("Driver Booster 12"), InlineData("7-Zip 24.08 (x64)"), InlineData("Mozilla Firefox")]
    public void Ordinary_software_can_be_removed(string name) => Assert.Null(AppPolicy.GetProtectionReason(name));

    [Fact] public void Suggestions_are_always_explained() => Assert.NotNull(AppPolicy.GetUselessReason("Driver Booster 12"));

    [Fact]
    public void Msi_repair_command_becomes_an_uninstall()
    {
        var parsed = AppPolicy.ParseUninstallCommand("MsiExec.exe /I{12345678-1234-1234-1234-123456789ABC}")!.Value;
        Assert.EndsWith("msiexec.exe", parsed.File);
        Assert.Equal("/X{12345678-1234-1234-1234-123456789ABC}", parsed.Arguments);
    }

    [Theory]
    [InlineData("\"C:\\Program Files\\App\\unins000.exe\" /LOG", "C:\\Program Files\\App\\unins000.exe", "/LOG")]
    [InlineData("C:\\Program Files\\App\\uninstall.exe --x", "C:\\Program Files\\App\\uninstall.exe", "--x")]
    public void Classic_commands_are_split(string command, string file, string args) => Assert.Equal((file, args), AppPolicy.ParseUninstallCommand(command));

    [Theory]
    [InlineData("cmd.exe /c del C:\\"), InlineData("powershell.exe -c x"), InlineData("C:\\Windows\\System32\\cmd.exe /c x"), InlineData("app.exe"), InlineData("")]
    public void Shells_and_relative_paths_are_refused(string command) => Assert.Null(AppPolicy.ParseUninstallCommand(command));
}

public sealed class CleanupGuardTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("optilorz-guard-").FullName;
    private readonly CleanupGuard _guard = new();

    [Fact]
    public void File_inside_the_root_is_allowed()
    {
        var file = Path.Combine(_root, "a.tmp");
        File.WriteAllText(file, "x");
        Assert.True(_guard.CanDelete(file, _root));
    }

    [Fact]
    public void Path_escape_is_refused()
    {
        var file = Path.Combine(_root, "..", "autre.tmp");
        Assert.False(_guard.CanDelete(file, _root));
        Assert.False(_guard.CanDelete(_root, _root));
    }

    [Fact]
    public void Personal_and_system_folders_are_refused()
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        foreach (var path in new[] { Path.Combine(profile, "Downloads"), Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), profile, @"C:\", @"C:\Windows\Temp", @"C:\Program Files\App\Cache", Path.Combine(profile, @"Saved Games\Jeu") })
            Assert.False(_guard.IsRootAllowed(path), path);
    }

    [Fact]
    public void Junctions_are_never_followed()
    {
        var outside = Directory.CreateTempSubdirectory("optilorz-cible-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(outside, "precieux.txt"), "x");
            var link = Path.Combine(_root, "lien");
            using (var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{outside}\"") { CreateNoWindow = true })!) p.WaitForExit();
            Assert.True(Directory.Exists(link));
            Assert.False(_guard.CanDelete(Path.Combine(link, "precieux.txt"), _root));
            Directory.Delete(link);
        }
        finally { Directory.Delete(outside, true); }
    }

    public void Dispose() => Directory.Delete(_root, true);
}

public sealed class StartupPolicyTests
{
    [Theory]
    [InlineData("SecurityHealth", @"C:\Windows\system32\SecurityHealthSystray.exe", true)]
    [InlineData("Riot Vanguard", @"C:\Program Files\Riot Vanguard\vgtray.exe", true)]
    [InlineData("Discord", @"C:\Users\x\AppData\Local\Discord\Update.exe --processStart Discord.exe", false)]
    [InlineData("Steam", @"C:\Program Files (x86)\Steam\steam.exe -silent", false)]
    public void Security_and_anti_cheat_entries_cannot_be_disabled(string name, string command, bool isProtected) =>
        Assert.Equal(isProtected, AppPolicy.GetStartupProtectionReason(name, command) is not null);
}
