using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Markup;
using OptiLorz.App.Ui;
using OptiLorz.App.ViewModels;
using OptiLorz.Core;
using OptiLorz.Infrastructure;
using OptiLorz.Services;

[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
[assembly: ThemeInfo(ResourceDictionaryLocation.None, ResourceDictionaryLocation.SourceAssembly)]

namespace OptiLorz.App;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // Seconde instance élevée : elle exécute une opération de la liste blanche, répond, puis s'arrête. Aucune fenêtre.
        if (args.Length > 0 && args[0] == ElevationBroker.Argument) return BrokerHost.Run(args);

        if (args.Length > 0 && args[0] == PowerStartupService.Argument) return ActivateAtLogon();

        if (args.Length > 0 && args[0] == GameBoosterHost.Argument) return RunBackground((paths, log) => GameBoosterHost.Run(paths, log));

        if (args.Length > 0 && args[0] == UpdateInstaller.Argument) return RunBackground((paths, log) => UpdateInstaller.RunAsync(args, paths, log).GetAwaiter().GetResult());

        using var instance = new Mutex(true, InstanceName, out var isFirst);
        if (!isFirst)
        {
            WindowActivator.BringExistingToFront();
            return 0;
        }
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = Format.Fr;
        FrameworkElement.LanguageProperty.OverrideMetadata(typeof(FrameworkElement), new FrameworkPropertyMetadata(XmlLanguage.GetLanguage("fr-FR")));
        FrameworkContentElement.LanguageProperty.OverrideMetadata(typeof(System.Windows.Documents.Run), new FrameworkPropertyMetadata(XmlLanguage.GetLanguage("fr-FR")));
        var app = new App();
        app.InitializeComponent();
        return app.Run();
    }

    private const string InstanceName = @"Local\OptiLorz.Instance";

    /// <summary>Modes sans fenêtre : aucune partie de l'interface n'est chargée.</summary>
    private static int RunBackground(Func<AppPaths, FileLog, int> work)
    {
        try
        {
            var paths = new AppPaths();
            return work(paths, new FileLog(paths.Logs));
        }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException) { return 1; }
    }

    /// <summary>Ouverture de session : active le profil sans fenêtre, puis se termine en moins de deux minutes.</summary>
    private static int ActivateAtLogon()
    {
        using var single = new Mutex(true, @"Local\OptiLorz.Logon", out var isFirst);
        if (!isFirst) return 0;
        try
        {
            var paths = new AppPaths();
            var log = new FileLog(paths.Logs);
            var profile = new SettingsService(paths, log).Current.OptiLorzSchemeId;
            // Après la première activation, la fenêtre ouverte a la main : un choix fait par l'utilisateur n'est pas écrasé.
            var started = false;
            bool ShouldStop()
            {
                if (!started) { started = true; return false; }
                if (!Mutex.TryOpenExisting(InstanceName, out var open)) return false;
                open.Dispose();
                return true;
            }
            return PowerStartupService.RunAtLogonAsync(profile, log, [TimeSpan.Zero, TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(60)], ShouldStop).GetAwaiter().GetResult();
        }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException) { return 1; }
    }
}

public partial class App : Application
{
    private AppServices? _services;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        try { _services = new AppServices(); }
        catch (Exception ex)
        {
            var failure = ProblemGuide.Fail("OptiLorz ne peut pas accéder à son dossier de sauvegarde. Sans sauvegarde, il refuse de démarrer.\n\nRaison", ex);
            var help = ProblemGuide.Explain(failure.Problem, failure.Code);
            MessageBox.Show($"{failure.Message}\n\n{help?.Why}\n\n{string.Join("\n", help?.Steps.Select((s, i) => $"{i + 1}. {s}") ?? [])}", "OptiLorz", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
            return;
        }
        var services = _services;
        DispatcherUnhandledException += (_, args) =>
        {
            services.Log.Error("Erreur inattendue de l'interface", args.Exception);
            services.Shell.Notify(ProblemGuide.Fail("Une erreur imprévue est survenue", args.Exception));
            args.Handled = true;
        };
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            services.Log.Error("Erreur d'une tâche de fond", args.Exception);
            args.SetObserved();
        };
        Motion.Enabled = services.Settings.Current.Animations;
        Sounds.Enabled = services.Settings.Current.Sounds;
        Sounds.Attach();
        Accents.Apply(services.Settings.Current.Accent);
        services.Log.Info($"Démarrage d'OptiLorz {SettingsViewModel.Version.ToString(3)} sur Windows {Environment.OSVersion.Version}.");
        if (Environment.ProcessPath is { } exe)
        {
            services.PowerStartup.RepairPath(exe);
            services.Booster.RepairPath(exe);
            services.AutoStart.RepairPath(exe);
        }
        MainWindow = new MainWindow(services);
        MainWindow.Show();
        // Après l'affichage : le raccourci ne retarde jamais l'ouverture.
        Dispatcher.BeginInvoke(() => OfferShortcut(services), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    }

    /// <summary>Une seule fois, à la vue de tous et annulable d'un clic. Un raccourci supprimé n'est jamais recréé.</summary>
    private static void OfferShortcut(AppServices services)
    {
        var shortcut = services.Shortcut;
        // Lancé depuis une archive ZIP, le programme est dans un dossier temporaire : le raccourci serait vite cassé.
        if (Environment.ProcessPath is not { } exe || exe.StartsWith(System.IO.Path.GetTempPath(), StringComparison.OrdinalIgnoreCase)) return;
        try
        {
            if (shortcut.Repair(exe)) services.Log.Info("Raccourci du Bureau mis à jour.");
            var settings = services.Settings.Current;
            if (settings.ShortcutOffered) return;
            settings.ShortcutOffered = true;
            services.Settings.Save();
            if (shortcut.Exists || shortcut.IsUseless(exe)) return;
            shortcut.Create(exe);
            services.Log.Info("Raccourci créé sur le Bureau.");
            services.Shell.Notify("OptiLorz est maintenant sur votre Bureau.", ToastKind.Success, "Retirer l'icône", () => { services.Shortcut.Remove(); services.Shell.Notify("L'icône est retirée du Bureau.", ToastKind.Success); });
        }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException) { services.Log.Warn("Raccourci du Bureau non créé : " + e.Message); }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _services?.Dispose();
        base.OnExit(e);
    }
}

internal static partial class WindowActivator
{
    public static void BringExistingToFront()
    {
        using var current = Process.GetCurrentProcess();
        foreach (var process in Process.GetProcessesByName(current.ProcessName))
        {
            using (process)
            {
                if (process.Id == current.Id || process.MainWindowHandle == 0) continue;
                ShowWindow(process.MainWindowHandle, 9);
                SetForegroundWindow(process.MainWindowHandle);
                return;
            }
        }
    }

    [LibraryImport("user32.dll")][return: MarshalAs(UnmanagedType.Bool)] private static partial bool ShowWindow(nint window, int command);
    [LibraryImport("user32.dll")][return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetForegroundWindow(nint window);
}
