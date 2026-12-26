using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OptiLorz.Core;
using OptiLorz.Models;

namespace OptiLorz.App.ViewModels;

/// <summary>Un réglage du pilote : sa valeur actuelle et celle qu'OptiLorz conseille.</summary>
public sealed record DriverLine(string Name, string Why, string Current, string Wanted, bool IsDone)
{
    public string Shown => IsDone ? Wanted : L.Tf($"{Current} → {Wanted}");
}

/// <summary>Réglages du pilote graphique conseillés pour un jeu. Rien ne change sans l'accord de l'utilisateur, et tout s'annule.</summary>
public sealed partial class DriverViewModel(Shell shell, AppServices app, GameTile tile) : ObservableObject
{
    private IReadOnlyList<NvidiaWish> _nvidia = [];
    private IReadOnlyList<RadeonWish> _radeon = [];
    private int _card;

    private IReadOnlyList<string> Files => tile.Known?.Executables ?? (tile.Added is { } added ? [added.Entry] : []);

    [ObservableProperty] public partial bool IsVisible { get; set; }
    [ObservableProperty] public partial string Title { get; set; } = "";
    /// <summary>À quoi s'appliquent les réglages : ce jeu seul, ou tous les jeux.</summary>
    [ObservableProperty] public partial string Scope { get; set; } = "";
    [ObservableProperty] public partial string? Warning { get; set; }
    [ObservableProperty] public partial IReadOnlyList<DriverLine> Lines { get; set; } = [];
    [ObservableProperty] public partial bool CanApply { get; set; }
    [ObservableProperty] public partial bool CanUndo { get; set; }

    public async Task LoadAsync(int? hz)
    {
        try { await Task.Run(() => Read(hz)); }
        // Un pilote qui répond mal ne doit pas empêcher de lire les conseils.
        catch (Exception e) when (e is IOException or System.Runtime.InteropServices.SEHException) { app.Log.Error("Lecture des réglages du pilote", e); IsVisible = false; }
        void Read(int? screen) { if (app.Nvidia.IsAvailable) ReadNvidia(screen); else ReadRadeon(screen); }
    }

    private void ReadNvidia(int? hz)
    {
        const string sync = "G-Sync";
        _nvidia = DriverAdvice.ForNvidia(tile.Name, hz, app.Nvidia.HasVariableRefresh());
        if (_nvidia.Count == 0) return;
        var profiles = Files.Select(app.Nvidia.Find).OfType<NvidiaProfileState>().DistinctBy(p => p.Name).ToList();
        Title = L.T("Réglages du pilote NVIDIA");
        Scope = profiles.Count > 0 ? L.T("Pour ce jeu seulement. Vos autres jeux ne changent pas.") : L.T("NVIDIA ne connaît pas encore ce jeu. Ajoutez-le dans le Panneau de configuration NVIDIA pour le régler ici.");
        if (profiles.Count > 0 && tile.Name == "Minecraft") Warning = L.T("Édition Bedrock seulement. Minecraft Java passe par un autre programme et ne change pas.");
        Lines = profiles.Count == 0 ? [] : _nvidia.Select(w =>
        {
            // Avec plusieurs profils, c'est celui qui reste à régler qui compte.
            var now = profiles.Select(p => p.Effective(w.Setting)).OrderBy(v => v == w.Value).First();
            return new DriverLine(NvidiaSettings.Name(w.Setting), w.Setting switch
            {
                NvidiaSettings.LowLatency => DriverAdvice.WhyLowLatency,
                NvidiaSettings.FrameCap => DriverAdvice.WhyCap(sync),
                _ => DriverAdvice.WhySync(w.Value == NvidiaSettings.SyncOn, sync)
            }, NvidiaSettings.Describe(w.Setting, now), NvidiaSettings.Describe(w.Setting, w.Value), now == w.Value);
        }).ToList();
        Finish();
    }

    private void ReadRadeon(int? hz)
    {
        const string sync = "FreeSync";
        if (app.Radeon.Read() is not { } card) return;
        _radeon = DriverAdvice.ForRadeon(card, hz);
        if (_radeon.Count == 0) return;
        _card = card.Id;
        Title = L.T("Réglages du pilote AMD");
        Scope = L.T("Pour tous vos jeux : AMD ne permet pas aux autres logiciels d'en régler un seul.");
        Warning = L.T("En essai : ces réglages n'ont pas encore été vérifiés sur une vraie carte Radeon.");
        Lines = _radeon.Select(w => new DriverLine(RadeonSettings.Name(w.Setting), w.Setting switch
        {
            RadeonSetting.AntiLag => DriverAdvice.WhyAntiLag,
            RadeonSetting.FrameCap => DriverAdvice.WhyCap(sync),
            _ => DriverAdvice.WhySync(w.Value.On, sync)
        }, RadeonSettings.Describe(w.Setting, card.Values[w.Setting]), RadeonSettings.Describe(w.Setting, w.Value), RadeonSettings.Same(w.Setting, card.Values[w.Setting], w.Value))).ToList();
        Finish();
    }

    private void Finish()
    {
        CanApply = Lines.Any(l => !l.IsDone);
        CanUndo = Records().Count > 0;
        IsVisible = true;
    }

    /// <summary>Ce qu'OptiLorz a changé ici. L'alimentation maximale, choisie à part dans le mode avancé, n'en fait pas partie.</summary>
    private List<ChangeRecord> Records() => app.Journal.Active.Where(r => r.Radeon is not null && _radeon.Count > 0
        || r.Nvidia is { } n && n.Setting != NvidiaSettings.Power && Files.Any(f => string.Equals(Path.GetFileName(f), n.Executable, StringComparison.OrdinalIgnoreCase))).ToList();

    [RelayCommand]
    private async Task ApplyAsync()
    {
        var isNvidia = _nvidia.Count > 0;
        var (confirmed, _) = await shell.AskAsync(new()
        {
            Title = isNvidia ? L.Tf($"Régler le pilote pour {tile.Name}") : L.T("Régler le pilote AMD"), ConfirmText = L.T("Appliquer"), RequireRestorePoint = true,
            Message = (isNvidia ? L.T("OptiLorz change ces options du pilote NVIDIA pour ce jeu, comme vous le feriez dans son Panneau de configuration.") : L.T("OptiLorz change ces options pour tous vos jeux, comme vous le feriez dans AMD Software."))
                + " " + L.T("Aucune fréquence ni tension n'est modifiée. Vous pourrez revenir en arrière à tout moment."),
            Consent = L.T("J'accepte de modifier ces réglages du pilote graphique."),
            Lines = Lines.Where(l => !l.IsDone).Select(l => new DialogLine(l.Name, l.Current, l.Wanted)).ToList()
        });
        if (!confirmed) return;
        shell.Notify(await shell.TrackAsync(L.T("Réglage du pilote graphique"), () => isNvidia ? app.Coordinator.ApplyNvidiaAsync(tile.Name, Files, _nvidia) : app.Coordinator.ApplyRadeonAsync(_card, _radeon)));
        shell.NotifySystemChanged();
        await ReloadAsync();
    }

    [RelayCommand]
    private async Task UndoAsync()
    {
        await shell.RestoreAsync(Records(), L.T("Rétablir les réglages du pilote"));
        await ReloadAsync();
    }

    private async Task ReloadAsync() => await LoadAsync((await app.Diagnostics.GetSnapshotAsync()).Displays.FirstOrDefault(d => d.IsPrimary)?.CurrentHz);
}
