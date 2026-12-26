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

public sealed partial class OptimizeStep(string text) : ObservableObject
{
    public string Text { get; } = text;
    [ObservableProperty] public partial bool IsActive { get; set; }
    [ObservableProperty] public partial bool IsDone { get; set; }
}

public enum OptimizePhase { Choosing, Running, Done }

/// <summary>Parcours « Optimiser mon PC » : étapes en direct, puis résultat relu sur le PC. La liste à cocher est facultative.</summary>
public sealed partial class OptimizeViewModel : ObservableObject
{
    private readonly AppServices _app;
    private readonly OneClickPlan _plan;
    private readonly TaskCompletionSource<OneClickResult?> _closed = new();
    private readonly HashSet<string> _before;
    private OneClickResult? _result;
    private int _reached;
    private bool _finished;

    public OptimizeViewModel(AppServices app, OneClickPlan plan)
    {
        (_app, _plan) = (app, plan);
        _before = app.Journal.All.Select(r => r.Id).ToHashSet();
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
        ? L.T("Gardez uniquement ce qui vous convient. Chaque valeur d'origine est sauvegardée avant d'être changée.")
        : L.T("Tous les réglages sécurisés pris en charge par ce PC sont déjà en place. Il n'y a rien à appliquer.");
    /// <summary>Mêmes règles que pour les autres modifications : proposé, coché d'office si Windows le permet.</summary>
    public DialogViewModel RestorePoint { get; }
    public string? AdvancedText => _plan.AdvancedLeftOut.Count == 0 ? null
        : L.Tf($"Non inclus, car avancé : {string.Join(", ", _plan.AdvancedLeftOut.Select(n => L.Tf($"« {n} »")))}. À décider dans le mode avancé.");

    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsChoosing), nameof(IsRunning), nameof(IsDone))] public partial OptimizePhase Phase { get; set; }
    public bool IsChoosing => Phase == OptimizePhase.Choosing;
    public bool IsRunning => Phase == OptimizePhase.Running;
    public bool IsDone => Phase == OptimizePhase.Done;

    [ObservableProperty] public partial string StartText { get; set; } = "";
    [ObservableProperty] public partial IReadOnlyList<OptimizeStep> Steps { get; set; } = [];
    [ObservableProperty] public partial double Percent { get; set; }
    [ObservableProperty] public partial string StepText { get; set; } = "";
    [ObservableProperty] public partial string? StepHint { get; set; }

    [ObservableProperty] public partial double Score { get; set; }
    [ObservableProperty] public partial string ScoreText { get; set; } = "";
    [ObservableProperty] public partial string Headline { get; set; } = "";
    [ObservableProperty] public partial string Detail { get; set; } = "";
    [ObservableProperty] public partial IReadOnlyList<string> Improvements { get; set; } = [];
    [ObservableProperty] public partial IReadOnlyList<string> Failures { get; set; } = [];
    /// <summary>Ce que l'utilisateur peut encore corriger lui-même.</summary>
    [ObservableProperty] public partial IReadOnlyList<string> Tips { get; set; } = [];
    [ObservableProperty] public partial bool HasImproved { get; set; }
    /// <summary>Le point de restauration Windows a été refusé : rien n'a été modifié, l'utilisateur décide de la suite.</summary>
    [ObservableProperty] public partial bool PointWasRefused { get; set; }
    /// <summary>Ce qui a tout arrêté, si OptiLorz sait l'expliquer.</summary>
    [ObservableProperty] public partial OperationResult? Cause { get; set; }
    [ObservableProperty] public partial bool IsCelebrating { get; set; }

    private void Count()
    {
        StartText = L.Tf($"Optimiser ({Choices.Count(c => c.IsSelected)})");
        StartCommand.NotifyCanExecuteChanged();
    }

    private bool CanStart => Choices.Any(c => c.IsSelected);

    [RelayCommand(CanExecute = nameof(CanStart))]
    private async Task StartAsync()
    {
        var selected = Choices.Where(c => c.IsSelected).Select(c => c.Item).ToList();
        var point = RestorePoint.CreateRestorePoint;
        var steps = new List<OptimizeStep> { new(L.T("Sauvegarde de sécurité")) };
        // Une étape par domaine réellement concerné, dans l'ordre où le service les applique.
        var stepOf = new Dictionary<string, int>();
        foreach (var area in selected.GroupBy(i => i.Area).OrderBy(g => g.Key))
        {
            foreach (var item in area) stepOf[item.Title] = steps.Count;
            steps.Add(new(area.Key switch
            {
                OneClickArea.Power => L.T("Réglage du processeur"), OneClickArea.Startup => L.T("Allègement du démarrage"),
                OneClickArea.Privacy => L.T("Confidentialité"), _ => L.T("Fluidification de Windows")
            }));
        }
        steps.Add(new(L.T("Vérification du résultat")));

        (_reached, _finished, _result, PointWasRefused, Cause) = (0, false, null, false, null);
        (Steps, Percent, StepHint) = (steps, 0, point ? L.T("Windows peut demander votre accord. Comptez deux minutes au plus.") : null);
        Phase = OptimizePhase.Running;

        var progress = new Progress<(double Percent, string Step)>(p =>
            _reached = Math.Max(_reached, p.Percent <= 5 ? 0 : p.Percent >= 70 ? steps.Count - 1 : stepOf.GetValueOrDefault(p.Step)));
        var display = FollowAsync(steps);
        try { _result = await _app.OneClick.ApplyAsync(_plan, selected.Select(i => i.Id).ToList(), point, progress); }
        catch (Exception e)
        {
            _app.Log.Error("Optimisation en un clic interrompue", e);
            var cause = ProblemGuide.Fail(L.T("L'optimisation s'est arrêtée"), e);
            _result = new(false, cause.Message, 0, [], _plan.ScoreBefore, null) { Cause = cause };
        }
        _finished = true;
        await display;
        Show(_result, selected, point);
    }

    /// <summary>Affiche les étapes dans l'ordre. L'affichage peut prendre un peu de retard sur le travail réel, jamais d'avance.</summary>
    private async Task FollowAsync(List<OptimizeStep> steps)
    {
        for (var i = 0; i < steps.Count; i++)
        {
            steps[i].IsActive = true;
            StepText = steps[i].Text + "…";
            if (i > 0) StepHint = null;
            await Task.Delay(Motion.IsActive ? 600 : 0);
            while (_reached <= i && !_finished) await Task.Delay(60);
            // Rien n'a été appliqué : les étapes suivantes n'ont pas eu lieu et ne doivent pas être cochées.
            if (_result is { Applied: 0 }) return;
            (steps[i].IsActive, steps[i].IsDone) = (false, true);
            Percent = 100.0 * (i + 1) / steps.Count;
        }
        StepText = L.T("Terminé !");
        await Task.Delay(Motion.IsActive ? 700 : 0);
    }

    private void Show(OneClickResult r, List<OneClickItem> selected, bool point)
    {
        Phase = OptimizePhase.Done;
        Failures = r.Failures;
        HasImproved = r.Applied > 0;
        if (!HasImproved)
        {
            PointWasRefused = point && r.Failures.Count == 0 && !_app.Settings.HasRecentRestorePoint;
            Headline = L.T("Rien n'a été modifié");
            Cause = r.Cause is { Problem: not ProblemKind.None } ? r.Cause : null;
            Detail = PointWasRefused ? (ProblemGuide.Explain(Cause?.Problem ?? ProblemKind.None, Cause?.Code)?.Why ?? r.Message) + L.T(" OptiLorz garde de toute façon vos réglages d'origine : vous pouvez continuer.")
                : r.Failures.Count == 0 ? r.Message : L.T("Windows a refusé ces réglages. Vos valeurs d'origine sont en place.");
            return;
        }
        // Un refus commence toujours par le nom du réglage concerné.
        var applied = selected.Where(i => !r.Failures.Any(f => f.StartsWith(i.Title + " :", StringComparison.Ordinal))).ToList();
        var improvements = applied.Select(i => i.Id == OneClickService.StartupItem ? L.Tf($"Démarrage allégé : {OneClickService.Names(_plan.Startup)}") : Plain.Improvement(i.Id, i.Title)).ToList();
        if (r.After is { } analysis)
        {
            if (OneClickService.IsProtected(analysis)) improvements.Insert(0, L.T("Sécurité vérifiée : antivirus et pare-feu actifs"));
            Tips = OneClickService.LeftToUser(analysis);
        }
        Improvements = improvements;
        Headline = r.Success ? L.T("Votre PC est optimisé") : L.T("Optimisation terminée en partie");
        Detail = applied.Select(i => OptimizationCatalog.Find(i.Id)?.Restart ?? RestartNeed.None).DefaultIfEmpty().Max() switch
        {
            RestartNeed.Reboot => L.T("Redémarrez votre PC pour profiter de tout."),
            RestartNeed.SignOut => L.T("Certains effets apparaîtront au prochain démarrage du PC."),
            _ => L.T("C'est actif dès maintenant.")
        };
        // Le score affiché est toujours celui d'une nouvelle analyse, jamais une estimation.
        var after = r.After?.Score.Score;
        Score = after ?? double.NaN;
        ScoreText = after is null ? L.T("Score indisponible") : r.ScoreBefore is { } before && before != after ? L.Tf($"{before} avant") : L.T("sur 100");
        if (!r.Success) return;
        IsCelebrating = true;
        Sounds.Success();
    }

    [RelayCommand]
    private Task ContinueWithoutPointAsync()
    {
        RestorePoint.CreateRestorePoint = false;
        return StartAsync();
    }

    [RelayCommand]
    private async Task ExplainAsync()
    {
        if (Cause is not { } cause) return;
        switch (await _app.Shell.ExplainAsync(cause, canRetry: true, canContinue: PointWasRefused))
        {
            case ProblemChoice.Retry: await StartAsync(); break;
            case ProblemChoice.Continue: await ContinueWithoutPointAsync(); break;
        }
    }

    [RelayCommand] private void Close() => _closed.TrySetResult(_result);

    /// <summary>Annule uniquement ce que ce parcours vient de changer.</summary>
    [RelayCommand]
    private async Task UndoAsync()
    {
        var records = _app.Journal.Active.Where(r => !_before.Contains(r.Id)).ToList();
        Close();
        await _app.Shell.RestoreAsync(records, L.T("Annuler ces changements ?"));
    }

    [RelayCommand]
    private void OpenExpert()
    {
        Close();
        _app.Shell.Navigate("diagnostic");
    }
}
