using CommunityToolkit.Mvvm.ComponentModel;

namespace OptiLorz.App.ViewModels;

/// <summary>Quatre onglets, et un mode avancé qui n'apparaît pas dans la navigation.</summary>
public sealed partial class MainViewModel : ObservableObject
{
    private readonly AppServices _app;
    private readonly SafetyViewModel _safety;
    private readonly ExpertViewModel _expert;

    public MainViewModel(AppServices app)
    {
        _app = app;
        Shell = app.Shell;
        // Partagés : la même donnée s'affiche dans un onglet simple et dans le mode avancé.
        var booster = new BoosterViewModel(app);
        var restore = new RestoreViewModel(app);
        var settings = new SettingsViewModel(app);
        _safety = new(app, restore, settings);
        _expert = new(app,
        [
            new ScoreViewModel(app), new DiagnosticViewModel(app), new OptimizationViewModel(app), new GamingViewModel(app, booster),
            new PowerViewModel(app), new CleanupViewModel(app), restore, settings
        ]);
        Tabs = [new HomeViewModel(app), new GameViewModel(app, booster), new AppsViewModel(app), _safety];
        for (var i = 0; i < Tabs.Count; i++) Tabs[i].Rank = i;
        _expert.Rank = Tabs.Count;
        Shell.NavigationRequested += Navigate;
        Tab = Tabs[0];
    }

    public Shell Shell { get; }
    public IReadOnlyList<PageViewModel> Tabs { get; }

    /// <summary>Onglet choisi, ou null pendant le mode avancé.</summary>
    [ObservableProperty] public partial PageViewModel? Tab { get; set; }
    [ObservableProperty] public partial PageViewModel? Current { get; set; }

    partial void OnTabChanged(PageViewModel? value)
    {
        if (value is not null) Current = value;
    }

    private void Navigate(string id)
    {
        if (id == "settings") _safety.ShowSettings();
        if (Tabs.FirstOrDefault(t => t.Id == id || id == "settings" && t == _safety) is { } tab) { Tab = tab; return; }
        if (!_expert.Select(id)) return;
        Tab = null;
        Current = _expert;
    }

    partial void OnCurrentChanged(PageViewModel? oldValue, PageViewModel? newValue)
    {
        oldValue?.OnClosed();
        if (newValue is not null) Open(newValue);
    }

    private async void Open(PageViewModel page)
    {
        try { await page.OnOpenedAsync(); }
        catch (Exception e)
        {
            _app.Log.Error($"Ouverture de {page.Title}", e);
            Shell.Notify(L.T("Cette page n'a pas pu se charger entièrement."), ToastKind.Error);
        }
    }
}
