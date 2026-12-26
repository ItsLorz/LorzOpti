using OptiLorz.Core;
using OptiLorz.Models;
using OptiLorz.Services;

namespace OptiLorz.Tests;

public sealed class BackgroundStartTests : IDisposable
{
    private const string Exe = @"C:\Jeux\OptiLorz.exe", RunPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private static readonly RegistryTarget Run = new(RegistryRoot.CurrentUser, RunPath, "OptiLorz");
    private static readonly RegistryTarget Approval = new(RegistryRoot.CurrentUser, StartupApproval.Run, "OptiLorz");
    private static readonly RegistryValue Quiet = RegistryValue.Text($"\"{Exe}\" --background");

    private readonly string _root = Directory.CreateTempSubdirectory("optilorz-demarrage").FullName;
    private readonly MemoryRegistry _registry = new();
    private AutoStartService Service => new(_registry, new Infrastructure.FileLog(_root));

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void Starting_with_windows_never_opens_the_window()
    {
        Service.Set(true, Exe);
        Assert.Equal(Quiet, _registry.Read(Run));
        Assert.True(Service.IsEnabled);
        Service.Set(false, Exe);
        Assert.Null(_registry.Read(Run));
        Assert.False(Service.IsEnabled);
    }

    [Theory]
    [InlineData(Exe)]
    [InlineData(@"C:\Autre dossier\OptiLorz.exe")]
    public void An_entry_from_an_older_version_stops_opening_the_window(string old)
    {
        _registry.Write(Run, RegistryValue.Text($"\"{old}\""));
        Assert.True(Service.StopOpeningWindow(Exe));
        Assert.Equal(Quiet, _registry.Read(Run));
        // Une seule fois : l'utilisateur n'est prévenu que du vrai changement.
        Assert.False(Service.StopOpeningWindow(Exe));
    }

    [Fact]
    public void Nothing_is_added_when_the_user_did_not_choose_it()
    {
        Assert.False(Service.StopOpeningWindow(Exe));
        Service.RepairPath(Exe);
        Assert.Empty(_registry.Values);
    }

    [Fact]
    public void A_refusal_from_windows_does_not_block_the_opening()
    {
        _registry.Write(Run, RegistryValue.Text($"\"{Exe}\""));
        _registry.RefuseWrite = _ => true;
        Assert.False(Service.StopOpeningWindow(Exe));
    }

    [Fact]
    public void A_choice_made_in_task_manager_is_respected_until_the_switch_is_turned_on()
    {
        _registry.Write(Run, RegistryValue.Text($"\"{Exe}\""));
        _registry.Write(Approval, StartupApproval.Build(false, DateTime.UtcNow));
        Assert.False(Service.IsEnabled);
        Assert.False(Service.StopOpeningWindow(Exe));
        Assert.False(Service.IsEnabled);
        Service.Set(true, Exe);
        Assert.True(Service.IsEnabled);
    }

    [Fact]
    public void Game_mode_runs_at_logon_only_when_it_is_on()
    {
        var game = new RegistryTarget(RegistryRoot.CurrentUser, RunPath, "OptiLorz Game Booster");
        Assert.False(GameBoosterHost.IsRegistered(_registry));
        _registry.Write(game, RegistryValue.Text($"\"{Exe}\" --game-booster"));
        Assert.True(GameBoosterHost.IsRegistered(_registry));
        _registry.Write(new(RegistryRoot.CurrentUser, StartupApproval.Run, "OptiLorz Game Booster"), StartupApproval.Build(false, DateTime.UtcNow));
        Assert.False(GameBoosterHost.IsRegistered(_registry));
    }

    [Fact]
    public void The_simple_icon_never_claims_that_games_are_boosted()
    {
        var opened = 0;
        var menu = TrayText.IdleMenu(() => opened++, () => { });
        Assert.Contains("désactivé", menu[0].Text);
        menu.Single(i => i.IsDefault).Action!();
        Assert.Equal(1, opened);
    }
}
