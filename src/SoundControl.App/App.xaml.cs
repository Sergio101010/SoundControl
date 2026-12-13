using System.IO;
using System.Windows;
using System.Windows.Threading;
using SoundControl.App.Services;
using SoundControl.App.ViewModels;
using SoundControl.Core.Audio;
using SoundControl.Core.Config;
using SoundControl.Core.Logging;
using SoundControl.Core.Rules;

namespace SoundControl.App;

public partial class App : Application
{
    // Nombres fijos para que una segunda copia encuentre a la primera.
    private const string InstanceMutexName = @"Local\SoundControl.Instance.5B0E61C2";
    private const string ShowEventName = @"Local\SoundControl.Show.5B0E61C2";

    private Mutex? _instanceMutex;
    private EventWaitHandle? _showEvent;
    private RegisteredWaitHandle? _showWait;

    private AudioEngine? _engine;
    private ChangeFeed? _changes;
    private RulesService? _rules;
    private MixerViewModel? _viewModel;
    private MainWindow? _window;
    private ThemeService? _theme;
    private TrayService? _tray;
    private ShortcutController? _shortcuts;
    private DispatcherTimer? _reapplyTimer;
    private EventLogFile? _log;
    private bool _initialStateLogged;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var startInTray = e.Args.Any(a => string.Equals(a, StartupRegistration.TrayArgument, StringComparison.OrdinalIgnoreCase));

        if (!ClaimSingleInstance(startInTray))
        {
            Shutdown();
            return;
        }

        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        _log = new EventLogFile(EventLogFile.DefaultDirectory);
        _log.WriteLine($"=== SoundControl iniciado {DateTime.Now:yyyy-MM-dd HH:mm:ss}{(startInTray ? " (en la bandeja)" : string.Empty)} ===");
        DispatcherUnhandledException += (_, args) => _log?.WriteLine("ERROR no controlado: " + args.Exception);

        var store = new SettingsStore(SettingsStore.DefaultPath);
        var loaded = store.Load();

        _engine = new AudioEngine(new DispatcherSynchronizationContext(Dispatcher));
        _changes = new ChangeFeed(_engine);
        _changes.EventLogged += (_, audioEvent) => _log.Write(audioEvent);

        if (loaded.Warning is not null)
        {
            _changes.Publish(new AudioEvent(DateTime.Now, AudioEventKind.Warning, Detail: loaded.Warning));
        }

        var settings = loaded.Settings;
        var ruleCount = settings.Apps.Count + settings.Devices.Count;
        _log.WriteLine($"Configuración: {store.FilePath} · {ruleCount} reglas · reglas {(settings.RulesEnabled ? "activas" : "en pausa")}");

        _rules = new RulesService(_engine, store, new WindowsDucking(), _changes, settings);

        _theme = new ThemeService(this, _rules);

        var startup = new StartupRegistration();
        var exePath = ExecutablePath();
        TryRefreshStartupPath(startup, exePath);

        var defaults = new DefaultDeviceService(_engine, _rules, _changes);
        var routing = new AppRoutingService(_engine, _rules);
        _viewModel = new MixerViewModel(_engine, _rules, defaults, routing, startup, exePath);
        _engine.StateChanged += OnAudioStateChanged;
        _engine.PeaksUpdated += (_, peaks) => _viewModel.ApplyPeaks(peaks);
        _changes.EventLogged += (_, audioEvent) => _viewModel.AddEvent(audioEvent);

        // Recoge los cambios externos que llegaron mientras el usuario movía un control.
        _reapplyTimer = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) => _viewModel.Reapply(), Dispatcher);
        _reapplyTimer.Start();

        _window = new MainWindow(_viewModel, _log.DirectoryPath);
        MainWindow = _window;
        _theme.Attach(_window);
        _window.IsVisibleChanged += (_, _) => UpdatePeakMeters();
        _window.StateChanged += (_, _) => UpdatePeakMeters();
        _window.HiddenToTray += (_, _) => OnHiddenToTray();

        _shortcuts = new ShortcutController(_engine, _rules, _changes, _viewModel);

        _tray = new TrayService(_viewModel);
        _tray.OpenRequested += (_, _) => ShowMainWindow();
        _tray.ExitRequested += (_, _) => ExitApplication();
        _tray.PopupVisibilityChanged += (_, _) => UpdatePeakMeters();

        SessionEnding += (_, _) =>
        {
            _log?.WriteLine("Windows está cerrando la sesión.");
            _window.AllowClose = true;
        };

        if (!startInTray)
        {
            _window.Show();
        }

        // Las reglas se cargan antes de arrancar el motor: así se aplican desde el primer instante.
        _rules.Start();
        _engine.Start();
        ListenForOtherInstances();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _showWait?.Unregister(null);
        _reapplyTimer?.Stop();
        _tray?.Dispose();
        _shortcuts?.Dispose();
        _theme?.Dispose();
        _rules?.Dispose();
        _changes?.Dispose();
        _engine?.Dispose();
        _log?.WriteLine($"=== SoundControl cerrado {DateTime.Now:yyyy-MM-dd HH:mm:ss} ===");
        _log?.Dispose();
        _showEvent?.Dispose();
        _instanceMutex?.Dispose();
        base.OnExit(e);
    }

    /// <summary>
    /// Solo puede haber un SoundControl: dos copias aplicando reglas se pelearían. Si ya hay una,
    /// se le pide que muestre su ventana (salvo al arrancar con Windows) y esta copia se cierra.
    /// </summary>
    private bool ClaimSingleInstance(bool startInTray)
    {
        _instanceMutex = new Mutex(initiallyOwned: true, InstanceMutexName, out var createdNew);
        _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        if (createdNew)
        {
            return true;
        }

        if (!startInTray)
        {
            _showEvent.Set();
        }

        _instanceMutex.Dispose();
        _instanceMutex = null;
        return false;
    }

    private void ListenForOtherInstances() =>
        _showWait = ThreadPool.RegisterWaitForSingleObject(
            _showEvent!,
            (_, _) => Dispatcher.BeginInvoke(ShowMainWindow),
            null,
            Timeout.Infinite,
            executeOnlyOnce: false);

    private void OnAudioStateChanged(object? sender, AudioSystemState state)
    {
        if (!_initialStateLogged)
        {
            _initialStateLogged = true;
            _log?.WriteLine("Estado inicial:" + Environment.NewLine + AudioStateFormatter.Describe(state));
        }

        _viewModel?.Apply(state);
    }

    private void ShowMainWindow() => _window?.Reveal();

    private void OnHiddenToTray()
    {
        if (_rules is { Settings.TrayHintShown: false })
        {
            _tray?.ShowNotification(
                "SoundControl sigue activo",
                "Tus reglas siguen funcionando. Haz clic en el icono de la bandeja para abrirlo; para cerrarlo del todo, clic derecho y Salir.");
            _rules.MarkTrayHintShown();
        }
    }

    private void ExitApplication()
    {
        if (_window is not null)
        {
            _window.AllowClose = true;
            _window.Close();
        }

        Shutdown();
    }

    // Los medidores de nivel solo se leen cuando alguien los está mirando.
    private void UpdatePeakMeters()
    {
        if (_engine is null || _window is null)
        {
            return;
        }

        _engine.PeakMetersEnabled = (_window.IsVisible && _window.WindowState != WindowState.Minimized) || _tray?.IsPopupOpen == true;
    }

    private void TryRefreshStartupPath(StartupRegistration startup, string exePath)
    {
        try
        {
            if (startup.RefreshPath(exePath))
            {
                _log?.WriteLine("Inicio con Windows actualizado a " + exePath);
            }
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            _log?.WriteLine("No se pudo revisar el inicio con Windows: " + ex.Message);
        }
    }

    /// <summary>El .exe de la app, también cuando se lanza con "dotnet SoundControl.App.dll".</summary>
    private static string ExecutablePath()
    {
        var apphost = Path.Combine(AppContext.BaseDirectory, "SoundControl.exe");
        return File.Exists(apphost) ? apphost : Environment.ProcessPath ?? apphost;
    }
}
