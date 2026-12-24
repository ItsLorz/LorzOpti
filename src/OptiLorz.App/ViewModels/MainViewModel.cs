using CommunityToolkit.Mvvm.ComponentModel;
using OptiLorz.Infrastructure;

namespace OptiLorz.App.ViewModels;

public sealed partial class MainViewModel : ObservableObject
{
    private readonly AppServices _app;

    public MainViewModel(AppServices app)
    {
        _app = app;
        Shell = app.Shell;
        Pages =
        [
            new HomeViewModel(app), new DiagnosticViewModel(app), new OptimizationViewModel(app), new GamingViewModel(app), new AppsViewModel(app),
            new PowerViewModel(app), new CleanupViewModel(app), new RestoreViewModel(app), new SettingsViewModel(app)
        ];
        Shell.NavigationRequested += id => Current = Pages.FirstOrDefault(p => p.Id == id) ?? Current;
        Current = Pages[0];
    }

    public Shell Shell { get; }
    public IReadOnlyList<PageViewModel> Pages { get; }
    public bool IsElevated { get; } = ElevationBroker.IsProcessElevated();
    public string RightsText => IsElevated ? "Mode administrateur" : "Mode standard";
    public string RightsHint => IsElevated
        ? "OptiLorz a été lancé en administrateur. Ce n'est pas nécessaire : relancez-le normalement pour réduire ses droits."
        : "OptiLorz tourne sans droits administrateur. Windows vous les demandera uniquement pour une opération qui l'exige.";

    [ObservableProperty] public partial PageViewModel Current { get; set; }

    partial void OnCurrentChanged(PageViewModel oldValue, PageViewModel newValue)
    {
        oldValue?.OnClosed();
        Open(newValue);
    }

    private async void Open(PageViewModel page)
    {
        try { await page.OnOpenedAsync(); }
        catch (Exception e)
        {
            _app.Log.Error($"Ouverture de {page.Title}", e);
            Shell.Notify("Cette page n'a pas pu se charger entièrement.", ToastKind.Error);
        }
    }
}
