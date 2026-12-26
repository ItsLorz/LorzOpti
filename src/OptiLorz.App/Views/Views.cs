using System.Windows;
using System.Windows.Controls;
using OptiLorz.App.ViewModels;

namespace OptiLorz.App.Views;

// Mode simple
public partial class HomeView : UserControl { public HomeView() => InitializeComponent(); }
public partial class OptimizeView : UserControl { public OptimizeView() => InitializeComponent(); }
public partial class HeatView : UserControl { public HeatView() => InitializeComponent(); }
public partial class TipsView : UserControl { public TipsView() => InitializeComponent(); }
public partial class UpdatesView : UserControl { public UpdatesView() => InitializeComponent(); }
public partial class ProblemView : UserControl { public ProblemView() => InitializeComponent(); }
public partial class GameView : UserControl { public GameView() => InitializeComponent(); }
public partial class MyAppsView : UserControl { public MyAppsView() => InitializeComponent(); }

public partial class SafetyView : UserControl
{
    private SafetyViewModel? _page;

    public SafetyView()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            _page = DataContext as SafetyViewModel;
            if (_page is null) return;
            _page.SettingsRequested += Scroll;
            if (_page.WantsSettings) Scroll();
        };
        Unloaded += (_, _) => { if (_page is not null) _page.SettingsRequested -= Scroll; };
    }

    private void Scroll()
    {
        _page?.SettingsShown();
        SettingsCard.BringIntoView(new Rect(0, 0, 1, SettingsCard.ActualHeight + 24));
    }
}

// Mode avancé
public partial class ExpertView : UserControl { public ExpertView() => InitializeComponent(); }
public partial class ScoreView : UserControl { public ScoreView() => InitializeComponent(); }
public partial class DiagnosticView : UserControl { public DiagnosticView() => InitializeComponent(); }
public partial class OptimizationView : UserControl { public OptimizationView() => InitializeComponent(); }
public partial class GamingView : UserControl { public GamingView() => InitializeComponent(); }
public partial class PowerView : UserControl { public PowerView() => InitializeComponent(); }
public partial class CleanupView : UserControl { public CleanupView() => InitializeComponent(); }
public partial class RestoreView : UserControl { public RestoreView() => InitializeComponent(); }
public partial class PreferencesView : UserControl { public PreferencesView() => InitializeComponent(); }
