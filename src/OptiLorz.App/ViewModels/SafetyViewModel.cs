using CommunityToolkit.Mvvm.Input;

namespace OptiLorz.App.ViewModels;

/// <summary>Sécurité &amp; Réglages : tout annuler, mettre à jour, régler l'essentiel.</summary>
public sealed partial class SafetyViewModel(AppServices app, RestoreViewModel restore, SettingsViewModel settings) : PageViewModel(app, "safety", L.T("Sécurité & Réglages"), "\uEA18")
{
    public RestoreViewModel Restore { get; } = restore;
    public SettingsViewModel Settings { get; } = settings;

    /// <summary>L'icône Réglages mène directement aux interrupteurs.</summary>
    public event Action? SettingsRequested;
    public bool WantsSettings { get; private set; }
    public void ShowSettings()
    {
        WantsSettings = true;
        SettingsRequested?.Invoke();
    }
    public void SettingsShown() => WantsSettings = false;

    public override Task OnOpenedAsync() => Restore.OnOpenedAsync();
}
