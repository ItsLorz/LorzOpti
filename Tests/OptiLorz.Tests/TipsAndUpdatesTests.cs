using OptiLorz.Core;
using OptiLorz.Infrastructure;
using OptiLorz.Models;
using OptiLorz.Services;
using Xunit;

namespace OptiLorz.Tests;

public sealed class GameTipsTests
{
    private static readonly TipContext Nvidia8 = new("NVIDIA", false, 8UL << 30, 144);

    [Fact]
    public void Every_sheet_matches_a_game_the_booster_knows()
    {
        var known = GameCatalog.All.Select(g => g.Name).ToHashSet();
        Assert.DoesNotContain(GameTips.Games, g => !known.Contains(g));
    }

    [Fact]
    public void Tips_are_complete_and_promise_no_figure()
    {
        foreach (var game in GameTips.Games.Append("Jeu inconnu"))
        {
            var sheet = GameTips.For(game, Nvidia8);
            Assert.InRange(sheet.Tips.Count, 3, 8);
            Assert.Equal(sheet.Tips.Count, sheet.Tips.Select(t => t.Setting).Distinct().Count());
            foreach (var t in sheet.Tips)
            {
                Assert.All([t.Setting, t.Value, t.Why], text => Assert.False(string.IsNullOrWhiteSpace(text)));
                Assert.DoesNotMatch(@"\+\s*\d|\d+\s*FPS de plus|gagne", t.Why);
            }
        }
    }

    [Fact]
    public void Advice_follows_the_hardware()
    {
        string? Texture(ulong gb) => GameTips.For("Cyberpunk 2077", new("NVIDIA", false, gb << 30)).Tips.FirstOrDefault(t => t.Setting == "Qualité des textures")?.Value;
        Assert.Equal("Faible ou moyenne", Texture(6));
        Assert.Equal("Moyenne ou élevée", Texture(8));
        Assert.Equal("Élevée", Texture(16));
        Assert.Contains(GameTips.For("Valorant", Nvidia8).Tips, t => t.Setting == "NVIDIA Reflex");
        Assert.DoesNotContain(GameTips.For("Valorant", new("AMD", false, 8UL << 30)).Tips, t => t.Setting == "NVIDIA Reflex");
        Assert.DoesNotContain(GameTips.For("Minecraft", Nvidia8).Tips, t => t.Setting == "NVIDIA Reflex");
        Assert.Contains("141", GameTips.For("Valorant", Nvidia8).Tips.Single(t => t.Setting == "Synchronisation verticale").Why);
    }

    [Fact]
    public void Nothing_is_invented_for_unknown_hardware()
    {
        var sheet = GameTips.For("Jeu inconnu", new());
        Assert.False(sheet.IsSpecific);
        Assert.Null(sheet.Requirement);
        Assert.DoesNotContain(sheet.Tips, t => t.Setting is "Qualité des textures" or "NVIDIA Reflex" or "Alimentation");
    }
}

public sealed class AppUpdatesTests : TempFolderTest
{
    private const string Table = "\r   - \r   \\ \rNom                      ID                       Version       Disponible\r\n" +
        "-------------------------------------------------------------------------\r\n" +
        "WinRAR 7.23 (64-bit)     RARLab.WinRAR            7.23.0        7.30.0\r\n" +
        "Lunar Client             Moonsworth.LunarClient   3.7.20-ow     3.7.28\r\n" +
        "Paint                    dotPDN.PaintDotNet       < 5.0.1       5.1.0\r\n" +
        "Nom très long coupé ici… Editeur.NomCoup…         1.0           2.0\r\n" +
        "NVIDIA App               Nvidia.App               1.0           1.1\r\n" +
        "5 mises à niveau disponibles.\r\n\r\n" +
        "Les packages suivants nécessitent un ciblage explicite :\r\nNom      ID        Version   Disponible\r\n------------------------------------------\r\nDiscord  Discord.Discord  1.0.1  1.0.2\r\n";

    [Fact]
    public void Table_is_read_and_doubtful_lines_are_ignored()
    {
        var updates = AppUpdates.Parse(Table);
        Assert.Equal(["RARLab.WinRAR", "Moonsworth.LunarClient", "dotPDN.PaintDotNet", "Nvidia.App"], updates.Select(u => u.Id));
        Assert.Equal(new AppUpdate("WinRAR 7.23 (64-bit)", "RARLab.WinRAR", "7.23.0", "7.30.0"), updates[0]);
        Assert.Equal("< 5.0.1", updates[2].Current);
        Assert.Empty(AppUpdates.Parse("Aucun package installé ne correspond aux critères."));
        Assert.Empty(AppUpdates.Parse(""));
    }

    [Theory]
    [InlineData("RARLab.WinRAR", true)]
    [InlineData("Microsoft.VCRedist.2015+.x64", true)]
    [InlineData("--all", false)]
    [InlineData("a b", false)]
    [InlineData("a&calc", false)]
    [InlineData("", false)]
    public void Only_real_identifiers_reach_the_tool(string id, bool ok) => Assert.Equal(ok, AppUpdates.IsValidId(id));

    private AppUpdateService Create(List<string> calls, Func<IReadOnlyList<string>, (int, string)> answer) =>
        new(new JournalService(Paths, Log), Log, (a, _) => { calls.Add(string.Join(" ", a)); return Task.FromResult(answer(a)); });

    [Fact]
    public async Task Search_hides_drivers_and_changes_nothing()
    {
        var calls = new List<string>();
        var check = await Create(calls, _ => (0, Table)).CheckAsync();
        Assert.True(check.Result.Success);
        Assert.Equal(3, check.Updates.Count);
        Assert.Equal(1, check.HiddenDrivers);
        Assert.Equal("upgrade --source winget --disable-interactivity", Assert.Single(calls));
    }

    [Fact]
    public async Task Search_failure_is_never_shown_as_up_to_date()
    {
        Assert.False((await Create([], _ => (unchecked((int)0x8A150044), "")).CheckAsync()).Result.Success);
        Assert.True((await Create([], _ => (unchecked((int)0x8A15002B), "")).CheckAsync()).Result.Success);
    }

    [Fact]
    public async Task Update_targets_one_exact_app_and_is_recorded()
    {
        var calls = new List<string>();
        var journal = new JournalService(Paths, Log);
        var service = new AppUpdateService(journal, Log, (a, _) => { calls.Add(string.Join(" ", a)); return Task.FromResult((0, "")); });
        Assert.True((await service.UpdateAsync(new("WinRAR", "RARLab.WinRAR", "7.23.0", "7.30.0"))).Success);
        Assert.StartsWith("upgrade --id RARLab.WinRAR --exact --source winget", Assert.Single(calls));
        var record = Assert.Single(journal.All);
        Assert.False(record.IsReversible);
        Assert.Equal("7.23.0 → 7.30.0", record.Note);
    }

    [Fact]
    public async Task Drivers_bad_ids_and_failures_are_refused_and_explained()
    {
        var calls = new List<string>();
        var service = Create(calls, _ => (unchecked((int)0x8A150101), ""));
        Assert.False((await service.UpdateAsync(new("NVIDIA App", "Nvidia.App", "1", "2"))).Success);
        Assert.False((await service.UpdateAsync(new("x", "--all", "1", "2"))).Success);
        Assert.Empty(calls);
        Assert.Contains("ouverte", (await service.UpdateAsync(new("WinRAR", "RARLab.WinRAR", "1", "2"))).Message);
    }
}

public sealed class TrayTextTests
{
    [Fact]
    public void Menu_says_what_is_going_on()
    {
        var opened = 0;
        var menu = TrayText.Menu("Valorant", () => opened++, () => { });
        Assert.Contains("Valorant", menu[0].Text);
        Assert.Null(menu[0].Action);
        menu.Single(i => i.IsDefault).Action!();
        Assert.Equal(1, opened);
        Assert.Contains("Valorant", TrayText.Tip("Valorant"));
        Assert.Contains("attente", TrayText.Tip(null));
        // Windows coupe les bulles d'aide au-delà de 127 caractères.
        Assert.True(TrayText.Tip(new string('x', 60)).Length < 128);
    }
}

[Trait("Category", "Reel")]
public sealed class RealToolTests
{
    [Fact]
    public void Boot_security_is_readable_without_admin_rights()
    {
        _ = BootSecurity.SecureBoot();
        Assert.NotNull(BootSecurity.Tpm20());
    }
}
