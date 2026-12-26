using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OptiLorz.App.Ui;
using OptiLorz.Core;
using OptiLorz.Models;

namespace OptiLorz.App.ViewModels;

/// <summary>Jeu affiché en vignette : trouvé sur ce PC, ou ajouté à la main.</summary>
public sealed record GameTile(string Name, InstalledApp Icon, KnownGameItem? Known, AddedGame? Added)
{
    public string Initial => Name[..1].ToUpperInvariant();
}

/// <summary>Mode Jeu : un interrupteur et la liste des jeux.</summary>
public sealed partial class GameViewModel : PageViewModel
{
    private IReadOnlyList<GameTile> _installed = [];
    private bool _searched, _isOpen;

    public GameViewModel(AppServices app, BoosterViewModel booster) : base(app, "game", L.T("Mode Jeu"), "\uE7FC")
    {
        Booster = booster;
        booster.Added.CollectionChanged += (_, _) => Fill();
        Shell.SystemChanged += () => { if (_isOpen) _ = RefreshAsync(); };
    }

    public BoosterViewModel Booster { get; }
    public ObservableCollection<GameTile> Games { get; } = [];
    [ObservableProperty] public partial string GamesText { get; set; } = L.T("Recherche de vos jeux");
    [ObservableProperty] public partial string OthersText { get; set; } = "";
    [ObservableProperty] public partial bool ShowOthers { get; set; }
    /// <summary>Conseils pour ce jeu, à appliquer soi-même dans ses menus.</summary>
    [RelayCommand]
    private async Task ShowTipsAsync(GameTile tile)
    {
        // Sans RunAsync : la fiche s'ouvre même pendant la recherche des jeux.
        var tips = new TipsViewModel(Shell, App, tile);
        Shell.Panel = tips;
        try { await tips.LoadAsync(); }
        catch (Exception e)
        {
            App.Log.Error($"Conseils pour {tile.Name}", e);
            Shell.Notify(ProblemGuide.Fail(L.T("L'opération n'a pas abouti"), e));
        }
    }

    [RelayCommand] private void ToggleOthers() => ShowOthers = !ShowOthers;

    public override async Task OnOpenedAsync()
    {
        _isOpen = true;
        await RefreshAsync();
        if (_searched) return;
        await RunAsync(async () =>
        {
            var apps = await App.Apps.ListAsync();
            _installed = InstalledGames.Find(Booster.Known, apps);
            _searched = true;
        });
        Fill();
    }

    public override void OnClosed()
    {
        base.OnClosed();
        _isOpen = false;
    }

    private Task RefreshAsync() => Booster.RefreshAsync();

    private void Fill()
    {
        Games.Clear();
        foreach (var g in Booster.Added) Games.Add(new(g.Name, new() { Id = g.Entry, Name = g.Name, IconSource = g.Entry }, null, g));
        foreach (var g in _installed) Games.Add(g);
        GamesText = Games.Count == 0 ? L.T("Aucun jeu trouvé pour l'instant") : Format.Count(Games.Count, L.T("jeu prêt"), L.T("jeux prêts"));
        OthersText = L.Tf($"{Booster.Known.Count} jeux reconnus d'office au lancement");
    }
}

/// <summary>Rapproche les jeux connus des applications installées. Le nom doit correspondre mot pour mot, au début.</summary>
public static class InstalledGames
{
    public static IReadOnlyList<GameTile> Find(IReadOnlyList<KnownGameItem> known, IReadOnlyList<InstalledApp> apps)
    {
        var games = known.Select(k => (Game: k, Words: Words(k.Name))).OrderByDescending(g => g.Words.Length).ToList();
        var found = new Dictionary<string, GameTile>();
        foreach (var app in apps)
        {
            var words = Words(app.Name);
            // Le nom le plus long d'abord : « Elden Ring Nightreign » ne doit pas passer pour « Elden Ring ».
            // Un nom d'un seul mot court doit correspondre exactement : « Rust » est aussi un langage de programmation.
            var match = games.FirstOrDefault(g => words == g.Words || g.Words.Length > 5 && words.StartsWith(g.Words + " ", StringComparison.Ordinal));
            if (match.Game is { } game) found.TryAdd(game.Name, new(game.Name, app, game, null));
        }
        return found.Values.OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    private static string Words(string name)
    {
        var letters = name.Where(c => c is not ('™' or '®' or '©')).Select(c => char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : ' ').ToArray();
        return string.Join(' ', new string(letters).Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }
}
