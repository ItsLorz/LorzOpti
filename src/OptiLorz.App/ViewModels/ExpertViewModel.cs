using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OptiLorz.Infrastructure;

namespace OptiLorz.App.ViewModels;

/// <summary>Mode avancé : toutes les pages détaillées, à l'écart du mode simple.</summary>
public sealed partial class ExpertViewModel(AppServices app, IReadOnlyList<PageViewModel> sections) : PageViewModel(app, "expert", L.T("Mode avancé"), "\uE9D9")
{
    private readonly bool _isElevated = ElevationBroker.IsProcessElevated();
    private bool _isOpen;

    public IReadOnlyList<PageViewModel> Sections { get; } = sections;
    [ObservableProperty] public partial PageViewModel Section { get; set; } = sections[0];

    public string RightsText => _isElevated ? L.T("Mode administrateur") : L.T("Mode standard");
    public string RightsHint => _isElevated
        ? L.T("OptiLorz a été lancé en administrateur. Ce n'est pas nécessaire : relancez-le normalement pour réduire ses droits.")
        : L.T("OptiLorz tourne sans droits administrateur. Windows vous les demandera uniquement pour une opération qui l'exige.");

    public bool Select(string id)
    {
        if (id == Id) return true;
        if (Sections.FirstOrDefault(s => s.Id == id) is not { } section) return false;
        Section = section;
        return true;
    }

    partial void OnSectionChanged(PageViewModel oldValue, PageViewModel newValue)
    {
        if (!_isOpen) return;
        oldValue.OnClosed();
        _ = OpenAsync(newValue);
    }

    public override Task OnOpenedAsync()
    {
        _isOpen = true;
        return OpenAsync(Section);
    }

    public override void OnClosed()
    {
        _isOpen = false;
        Section.OnClosed();
    }

    private async Task OpenAsync(PageViewModel section)
    {
        try { await section.OnOpenedAsync(); }
        catch (Exception e)
        {
            App.Log.Error($"Ouverture de {section.Title}", e);
            Shell.Notify(L.T("Cette page n'a pas pu se charger entièrement."), ToastKind.Error);
        }
    }

    [RelayCommand] private void Leave() => Shell.Navigate("home");
}
