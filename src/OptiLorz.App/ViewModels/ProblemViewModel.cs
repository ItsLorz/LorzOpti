using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OptiLorz.Core;
using OptiLorz.Models;

namespace OptiLorz.App.ViewModels;

public enum ProblemChoice { Close, Retry, Continue }

public sealed record ProblemStep(int Number, string Text);

/// <summary>Fenêtre d'explication : ce qui s'est passé, pourquoi, et comment corriger.</summary>
public sealed partial class ProblemViewModel(Shell shell, OperationResult result, Problem problem, bool canRetry, bool canContinue) : ObservableObject
{
    private readonly TaskCompletionSource<ProblemChoice> _choice = new();

    public string Title => problem.Title;
    public string Why => problem.Why;
    public IReadOnlyList<ProblemStep> Steps { get; } = problem.Steps
        .Select((s, i) => new ProblemStep(i + 1, canRetry ? s : s.Replace(L.T("Cliquez sur « Réessayer »"), L.T("Recommencez")).Replace(L.T("cliquez sur « Réessayer »"), L.T("recommencez")))).ToList();
    public string? ActionText => problem.Action == ProblemAction.None ? null : problem.ActionText;
    public string Technical => result.Message + (result.Code is { Length: > 0 } code && !result.Message.Contains(code) ? L.Tf($" Code : {code}.") : "");
    public bool CanRetry => canRetry;
    public bool CanContinue => canContinue;
    public Task<ProblemChoice> Choice => _choice.Task;

    [ObservableProperty] public partial string CopyText { get; set; } = L.T("Copier le rapport");

    [RelayCommand] private void Act() => shell.OpenProblemTool(problem.Action);
    [RelayCommand] private void Copy() { if (shell.CopyReport(result)) CopyText = L.T("Rapport copié"); }
    [RelayCommand] private void Discord() => shell.Open(Shell.DiscordUrl);
    [RelayCommand] private void Retry() => _choice.TrySetResult(ProblemChoice.Retry);
    [RelayCommand] private void Continue() => _choice.TrySetResult(ProblemChoice.Continue);
    [RelayCommand] private void Close() => _choice.TrySetResult(ProblemChoice.Close);
}
