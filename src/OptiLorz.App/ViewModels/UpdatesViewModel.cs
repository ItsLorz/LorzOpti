using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OptiLorz.App.Ui;
using OptiLorz.Core;
using OptiLorz.Services;

namespace OptiLorz.App.ViewModels;

public enum UpdateState { Waiting, Running, Done, Failed }

public sealed partial class UpdateRow(AppUpdate update) : ObservableObject
{
    public AppUpdate Update { get; } = update;
    public string Versions => $"{Update.Current} → {Update.Available}";
    [ObservableProperty] public partial bool IsSelected { get; set; } = true;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsRunning), nameof(CanSelect))] public partial UpdateState State { get; set; }
    [ObservableProperty] public partial string Note { get; set; } = "";
    public bool IsRunning => State == UpdateState.Running;
    public bool CanSelect => State is UpdateState.Waiting or UpdateState.Failed;
}

/// <summary>Mises à jour des applications. La recherche commence à l'ouverture du panneau, jamais avant.</summary>
public sealed partial class UpdatesViewModel(AppServices app, Action changed) : ObservableObject
{
    private readonly CancellationTokenSource _closing = new();

    [ObservableProperty] public partial IReadOnlyList<UpdateRow> Rows { get; set; } = [];
    [ObservableProperty] public partial string StateText { get; set; } = "";
    [ObservableProperty] public partial string StartText { get; set; } = "";
    [ObservableProperty] public partial string? HiddenText { get; set; }
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(StartCommand), nameof(SearchCommand), nameof(CloseCommand))] public partial bool IsBusy { get; set; }
    /// <summary>La recherche a abouti et tout est à jour.</summary>
    [ObservableProperty] public partial bool IsClean { get; set; }
    [ObservableProperty] public partial bool HasFailed { get; set; }
    /// <summary>Il reste au moins une mise à jour à proposer.</summary>
    [ObservableProperty] public partial bool HasChoice { get; set; }

    private bool IsFree => !IsBusy;
    private bool CanStart => IsFree && Rows.Any(r => r.IsSelected && r.CanSelect);

    [RelayCommand(CanExecute = nameof(IsFree))]
    private async Task SearchAsync()
    {
        (IsBusy, IsClean, HasFailed, Rows, HiddenText) = (true, false, false, [], null);
        StateText = L.T("Recherche des mises à jour");
        try
        {
            var check = await app.AppUpdates.CheckAsync(_closing.Token);
            if (_closing.IsCancellationRequested) return;
            HasFailed = !check.Result.Success;
            IsClean = check.Result.Success && check.Updates.Count == 0;
            StateText = HasFailed ? check.Result.Message : IsClean ? L.T("Toutes vos applications sont à jour") : Format.Count(check.Updates.Count, L.T("mise à jour disponible"), L.T("mises à jour disponibles"));
            Rows = check.Updates.Select(u => new UpdateRow(u)).ToList();
            foreach (var r in Rows) r.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(UpdateRow.IsSelected)) Count(); };
            HiddenText = check.HiddenDrivers == 0 ? null : L.Tf($"{Format.Count(check.HiddenDrivers, L.T("pilote ou outil de fabricant non proposé"), L.T("pilotes ou outils de fabricants non proposés"))} : OptiLorz ne touche pas aux pilotes.");
        }
        finally { IsBusy = false; }
        Count();
    }

    private void Count()
    {
        var n = Rows.Count(r => r.IsSelected && r.CanSelect);
        StartText = n == 0 ? L.T("Mettre à jour") : L.Tf($"Mettre à jour ({n})");
        HasChoice = Rows.Any(r => r.CanSelect);
        StartCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(CanStart))]
    private async Task StartAsync()
    {
        var chosen = Rows.Where(r => r.IsSelected && r.CanSelect).ToList();
        var (confirmed, _) = await app.Shell.AskAsync(new()
        {
            Title = chosen.Count == 1 ? L.Tf($"Mettre à jour {chosen[0].Update.Name} ?") : L.Tf($"Mettre à jour {chosen.Count} applications ?"), ConfirmText = L.T("Mettre à jour"), HideDetails = true,
            Message = L.T("L'outil officiel de Microsoft (winget) télécharge chaque application, contrôle son fichier, puis l'installe. Enregistrez votre travail : une application ouverte peut se fermer. Windows peut demander une autorisation. OptiLorz ne peut pas revenir à l'ancienne version."),
            Consent = L.T("J'accepte les licences des éditeurs de ces applications."),
            Lines = chosen.Select(r => new DialogLine(r.Update.Name, r.Update.Current, r.Update.Available, r.Update.Id)).ToList()
        });
        if (!confirmed) return;
        IsBusy = true;
        var done = 0;
        try
        {
            for (var i = 0; i < chosen.Count; i++)
            {
                var row = chosen[i];
                (row.State, row.Note) = (UpdateState.Running, L.T("Installation"));
                StateText = L.Tf($"{i + 1} sur {chosen.Count} : {row.Update.Name}");
                var result = await app.Shell.TrackAsync(L.Tf($"Mise à jour de {row.Update.Name}"), () => app.AppUpdates.UpdateAsync(row.Update));
                (row.State, row.Note) = (result.Success ? UpdateState.Done : UpdateState.Failed, result.Message);
                if (result.Success) done++; else row.IsSelected = false;
            }
        }
        finally { IsBusy = false; }
        StateText = done == chosen.Count ? Format.Count(done, L.T("application mise à jour"), L.T("applications mises à jour")) : L.Tf($"{done} sur {chosen.Count} mises à jour. Les autres gardent leur version actuelle.");
        if (done > 0) Sounds.Success();
        Count();
        changed();
    }

    [RelayCommand]
    private void Open()
    {
        app.Shell.Panel = this;
        SearchCommand.Execute(null);
    }

    private bool CanClose => app.Shell.Working is null;
    [RelayCommand(CanExecute = nameof(CanClose))]
    private void Close()
    {
        _closing.Cancel();
        app.Shell.Panel = null;
    }
}
