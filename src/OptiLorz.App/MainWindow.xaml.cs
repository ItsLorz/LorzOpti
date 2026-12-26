using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using OptiLorz.App.Ui;
using OptiLorz.App.ViewModels;

namespace OptiLorz.App;

public partial class MainWindow : Window
{
    private readonly AppServices _services;
    private readonly MainViewModel? _main;

    public MainWindow(AppServices services)
    {
        _services = services;
        InitializeComponent();

        LoadBackdrop();

        _main = new MainViewModel(services);
        DataContext = _main;
        _main.PropertyChanged += OnMainChanged;
        services.Shell.PropertyChanged += OnShellChanged;
        services.BackgroundChanged += ApplyBackdrop;
        services.BackgroundImageChanged += LoadBackdrop;
        Spotlight.Attach(this);
        ApplyBackdrop();

        SourceInitialized += (_, _) => WindowLook.Apply(this);
        StateChanged += (_, _) =>
        {
            services.IsWindowVisible = WindowState != WindowState.Minimized;
            // Réduite, la fenêtre rend sa mémoire à Windows. Elle la reprend d'elle-même en revenant.
            if (!services.IsWindowVisible) RestSoon();
            // Windows place une fenêtre agrandie légèrement hors de l'écran : la marge compense.
            Root.Margin = WindowState == WindowState.Maximized ? new Thickness(7) : default;
            MaximizeButton.Content = WindowState == WindowState.Maximized ? "\uE923" : "\uE922";
        };
        Activated += (_, _) => services.IsWindowActive = true;
        Deactivated += (_, _) => services.IsWindowActive = false;
        Motion.Open(Root);
        // Garde la fenêtre entière sur les petits écrans.
        Width = Math.Min(Width, SystemParameters.WorkArea.Width - 24);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height - 24);
    }

    private void OnMainChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.Current)) ApplyBackdrop();
    }

    /// <summary>Image choisie par l'utilisateur, nette. Sinon celle d'OptiLorz, floutée et presque effacée.</summary>
    private void LoadBackdrop()
    {
        var custom = _services.CustomBackgroundFile is { } file ? BackgroundImage.LoadCustom(file) : null;
        if (custom is null && _services.CustomBackgroundFile is not null) _services.Log.Warn("Fond personnalisé illisible : fond OptiLorz utilisé.");
        Backdrop.Source = custom ?? BackgroundImage.Load();
        Backdrop.Effect = custom is null ? new BlurEffect { Radius = 48, RenderingBias = RenderingBias.Performance } : null;
        // Calculé une seule fois. Une image nette n'est jamais mise en cache à demi-taille.
        Backdrop.CacheMode = custom is null ? new BitmapCache(0.5) : null;
        _imageOpacity = custom is null ? 0.13 : 0.7;
        if (_main is not null) ApplyBackdrop();
    }

    private double _imageOpacity;

    private bool _navReady;

    private void OnNavChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        // Aucun onglet n'est choisi pendant le mode avancé.
        Motion.FadeTo(NavMarker, Nav.SelectedIndex < 0 ? 0 : 1, 180);
        if (Nav.SelectedIndex < 0) return;
        ((TranslateTransform)NavMarker.RenderTransform).Slide(Nav.SelectedIndex * 46);
        // Pas de son pour la page affichée d'office à l'ouverture.
        if (_navReady) Sounds.Click();
        _navReady = true;
    }

    /// <summary>Fermer pendant une modification laisserait Windows à mi-chemin : la fenêtre attend sa fin.</summary>
    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (_services.Shell.Working is null && _services.Shell.Optimize is not { IsRunning: true }) return;
        e.Cancel = true;
        _services.Shell.Notify(L.T("Une modification est en cours. OptiLorz pourra se fermer dès qu'elle sera terminée."), ToastKind.Error);
    }

    private void ApplyBackdrop()
    {
        Motion.FadeTo(Backdrop, _imageOpacity * (1 - _services.Settings.Current.BackgroundDim));
        Motion.FadeTo(Glow, _main?.Current is HomeViewModel ? 1 : 0.4);
    }

    private void OnShellChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (nameof(Shell.Dialog) or nameof(Shell.Optimize) or nameof(Shell.Panel) or nameof(Shell.Problem))) return;
        // Pendant un dialogue, rien derrière lui ne doit être activable, au clavier non plus.
        var shell = _services.Shell;
        var layer = shell.Problem is not null ? ProblemLayer : shell.Dialog is not null ? DialogLayer : shell.Optimize is not null ? OptimizeLayer : shell.Panel is not null ? PanelLayer : null;
        // Un seul calque répond au clavier : celui du dessus.
        foreach (var other in new Layer[] { PanelLayer, OptimizeLayer, DialogLayer, ProblemLayer }) other.IsEnabled = other == layer;
        Spotlight.Clear();
        Main.IsEnabled = layer is null;
        if (layer is null) Nav.Focus();
        else Dispatcher.BeginInvoke(() => layer.MoveFocus(new TraversalRequest(FocusNavigationDirection.First)), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    /// <summary>Laisse passer une réduction par erreur, et n'interrompt jamais une opération.</summary>
    private async void RestSoon()
    {
        await Task.Delay(3000);
        if (!_services.IsWindowVisible && _services.Shell.Working is null) await Task.Run(Infrastructure.BackgroundMode.Rest);
    }

    /// <summary>Ctrl + 1 à 4 : changer d'onglet. Sans effet derrière un dialogue.</summary>
    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Handled || _main is null || !Main.IsEnabled || Keyboard.Modifiers != ModifierKeys.Control) return;
        var index = e.Key is >= Key.D1 and <= Key.D9 ? e.Key - Key.D1 : e.Key is >= Key.NumPad1 and <= Key.NumPad9 ? e.Key - Key.NumPad1 : -1;
        if (index < 0 || index >= _main.Tabs.Count) return;
        _main.Tab = _main.Tabs[index];
        e.Handled = true;
    }

    private void OnMinimize(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void OnMaximize(object sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void OnClose(object sender, RoutedEventArgs e) => Close();
}
