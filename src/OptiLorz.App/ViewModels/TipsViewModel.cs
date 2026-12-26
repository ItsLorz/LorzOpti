using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OptiLorz.Core;
using OptiLorz.Infrastructure;
using OptiLorz.Models;

namespace OptiLorz.App.ViewModels;

/// <summary>Exigence d'un anti-triche, comparée à l'état réel du PC. Ok = null : Windows ne le dit pas.</summary>
public sealed record BootCheck(string Name, bool? Ok)
{
    public string State => Ok switch { true => L.T("Activé sur ce PC"), false => L.T("Désactivé sur ce PC"), _ => L.T("Non vérifiable") };
}

/// <summary>Conseils pour un jeu : ceux de ses menus, que l'utilisateur règle lui-même, et ceux du pilote, qu'OptiLorz peut appliquer.</summary>
public sealed partial class TipsViewModel(Shell shell, AppServices app, GameTile tile) : ObservableObject
{
    public string Title => tile.Name;
    public string Initial => tile.Initial;
    public InstalledApp Icon => tile.Icon;
    public DriverViewModel Driver { get; } = new(shell, app, tile);

    [ObservableProperty] public partial string Intro { get; set; } = L.T("Lecture de votre matériel");
    [ObservableProperty] public partial IReadOnlyList<GameTip> Tips { get; set; } = [];
    [ObservableProperty] public partial IReadOnlyList<BootCheck> Checks { get; set; } = [];
    [ObservableProperty] public partial string? ChecksText { get; set; }
    /// <summary>Une protection exigée manque : l'explication s'affiche.</summary>
    [ObservableProperty] public partial bool IsBlocked { get; set; }

    public async Task LoadAsync()
    {
        var pc = await app.Diagnostics.GetSnapshotAsync();
        var gpu = pc.MainGpu;
        var screen = pc.Displays.FirstOrDefault(d => d.IsPrimary);
        var sheet = GameTips.For(tile.Name, new(gpu?.Vendor ?? "", gpu?.IsIntegrated ?? false, gpu?.VramBytes, screen?.CurrentHz, pc.HasBattery));
        Tips = sheet.Tips;
        var hardware = string.Join(L.T(" et "), new[] { gpu?.Name, screen is null ? null : L.Tf($"écran {screen.CurrentHz} Hz") }.OfType<string>());
        Intro = (sheet.IsSpecific ? L.T("Conseils pour ce jeu") : L.T("Conseils valables dans la plupart des jeux")) + (hardware.Length > 0 ? L.Tf($", adaptés à votre PC : {hardware}.") : ".");
        await Driver.LoadAsync(screen?.CurrentHz);
        if (sheet.Requirement is not { } need || need.OnlyWindows11 && pc.Windows.Build < 22000) return;
        var (secure, tpm) = await Task.Run(() => (BootSecurity.SecureBoot(), BootSecurity.Tpm20()));
        var checks = new List<BootCheck>();
        if (need.SecureBoot) checks.Add(new(L.T("Démarrage sécurisé"), secure));
        if (need.Tpm) checks.Add(new(L.T("Puce TPM 2.0"), tpm));
        (Checks, ChecksText, IsBlocked) = (checks, need.Scope, checks.Any(c => c.Ok == false));
    }

    [RelayCommand] private void Close() => shell.Panel = null;
}
