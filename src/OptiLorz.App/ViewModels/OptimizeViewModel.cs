using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OptiLorz.App.Ui;
using OptiLorz.Core;
using OptiLorz.Models;
using OptiLorz.Services;

namespace OptiLorz.App.ViewModels;

public sealed partial class OptimizeChoice(OneClickItem item) : ObservableObject
{
    public OneClickItem Item { get; } = item;
    [ObservableProperty] public partial bool IsSelected { get; set; } = item.SelectedByDefault;
}

public enum OptimizePhase { Choosing, Running, Done }

/// <summary>Parcours « OPTIMISER MON PC » : liste à cocher, progression, puis score relu sur le PC.</summary>
public sealed partial class OptimizeViewModel : ObservableObject
{
    private readonly AppServices _app;
    private readonly OneClickPlan _plan;
    private readonly TaskCompletionSource<OneClickResult?> _closed = new();
    private OneClickResult? _result;

    public OptimizeViewModel(AppServices app, OneClickPlan plan)
    {
        (_app, _plan) = (app, plan);
        Choices = plan.Items.Select(i => new OptimizeChoice(i)).ToList();
        foreach (var c in Choices) c.PropertyChanged += (_, _) => Count();
        RestorePoint = new(new() { Title = "", Message = "", OfferRestorePoint = true }, app.Settings.HasRecentRestorePoint);
        Score = plan.ScoreBefore ?? double.NaN;
        Count();
    }

    public Task<OneClickResult?> Closed => _closed.Task;
    public string CpuLabel => _plan.Cpu.Label;
    public string CpuStrategy => _plan.Cpu.Strategy;
    public IReadOnlyList<OptimizeChoice> Choices { get; }
    public bool HasChoices => Choices.Count > 0;
    public string Intro => HasChoices
        ? "Gardez uniquement ce qui vous convient. Chaque valeur d'origine est sauvegardée avant d'être changée."
        : "Tous les réglages sécurisés pris en charge par ce PC sont déjà en place. Il n'y a rien à appliquer.";
    /// <summary>Mêmes règles que pour les autres modifications : proposé, coché d'office si Windows le permet.</summary>
    public DialogViewModel RestorePoint { get; }
    public string? AdvancedText => _plan.AdvancedLeftOut.Count == 0 ? null
        : $"Non inclus, car avancé : {string.Join(", ", _plan.AdvancedLeftOut.Select(n => $"« {n} »"))}. À décider dans Optimisation Windows ou Gaming & FPS.";

    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsChoosing), nameof(IsRunning), nameof(IsDone))] public partial OptimizePhase Phase { get; set; }
    public bool IsChoosing => Phase == OptimizePhase.Choosing;
    public bool IsRunning => Phase == OptimizePhase.Running;
    public bool IsDone => Phase == OptimizePhase.Done;

    [ObservableProperty] public partial string StartText { get; set; } = "";
    [ObservableProperty] public partial double Percent { get; set; }
    [ObservableProperty] public partial string Step { get; set; } = "";
    [ObservableProperty] public partial double Score { get; set; }
    [ObservableProperty] public partial string ScoreText { get; set; } = "";
    [ObservableProperty] public partial string Headline { get; set; } = "";
    [ObservableProperty] public partial string Detail { get; set; } = "";
    [ObservableProperty] public partial IReadOnlyList<string> Failures { get; set; } = [];
    [ObservableProperty] public partial bool IsCelebrating { get; set; }

    private void Count()
    {
        StartText = $"Optimiser ({Choices.Count(c => c.IsSelected)})";
        StartCommand.NotifyCanExecuteChanged();
    }

    private bool CanStart => Choices.Any(c => c.IsSelected);

    [RelayCommand(CanExecute = nameof(CanStart))]
    private async Task StartAsync()
    {
        var selected = Choices.Where(c => c.IsSelected).Select(c => c.Item.Id).ToList();
        var point = RestorePoint.CreateRestorePoint;
        Phase = OptimizePhase.Running;
        var progress = new Progress<(double Percent, string Step)>(p =>
        {
            if (!IsRunning) return;
            Percent = p.Percent;
            Step = point && p.Percent <= 5 ? Shell.CreatingPoint : p.Step;
        });
        try { _result = await _app.OneClick.ApplyAsync(_plan, selected, point, progress); }
        catch (Exception e)
        {
            _app.Log.Error("Optimisation en un clic interrompue", e);
            _result = new(false, "L'optimisation s'est arrêtée : " + e.Message, 0, [], _plan.ScoreBefore, null);
        }
        Percent = 100;
        await Task.Delay(Motion.IsActive ? 450 : 0);
        Show(_result, selected);
    }

    private void Show(OneClickResult r, IReadOnlyList<string> selected)
    {
        Phase = OptimizePhase.Done;
        Failures = r.Failures;
        if (r.Applied == 0)
        {
            Headline = "Aucun réglage n'a été appliqué";
            Detail = r.Failures.Count == 0 ? r.Message : "Windows a refusé les réglages ci-dessous. Les valeurs d'origine sont en place.";
            ScoreText = "Score inchangé";
            return;
        }
        Headline = r.Success ? "Votre PC est optimisé" : "Optimisation terminée en partie";
        var restart = selected.Select(id => OptimizationCatalog.Find(id)?.Restart ?? RestartNeed.None).DefaultIfEmpty().Max();
        Detail = Format.Count(r.Applied, "réglage appliqué et vérifié", "réglages appliqués et vérifiés") + "." + restart switch
        {
            RestartNeed.Reboot => " Redémarrez le PC pour terminer.",
            RestartNeed.SignOut => " Certains effets apparaîtront à la prochaine ouverture de session.",
            _ => ""
        };
        // Le score affiché est toujours celui d'une nouvelle analyse, jamais une estimation.
        var after = r.After?.Score.Score;
        Score = after ?? double.NaN;
        ScoreText = after is null ? "Nouveau score indisponible" : r.ScoreBefore is { } before && before != after ? $"Avant : {before}" : "Score de configuration";
        if (!r.Success) return;
        IsCelebrating = true;
        Sounds.Success();
    }

    [RelayCommand] private void Close() => _closed.TrySetResult(_result);

    [RelayCommand]
    private void OpenHistory()
    {
        Close();
        _app.Shell.Navigate("restore");
    }
}
