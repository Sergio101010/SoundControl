using System.IO;
using System.Security;
using System.Windows.Threading;
using SoundControl.Core.Audio;
using SoundControl.Core.Config;
using SoundControl.Core.Rules;

namespace SoundControl.App.Services;

/// <summary>
/// Dueño de la configuración en la interfaz: cambia reglas, las pasa al motor, las guarda en config.json
/// y mantiene apagada la atenuación de comunicaciones de Windows si el usuario lo pidió.
/// </summary>
public sealed class RulesService : IDisposable
{
    private static readonly TimeSpan SaveDelay = TimeSpan.FromMilliseconds(600);
    private static readonly TimeSpan DuckingCheckInterval = TimeSpan.FromSeconds(10);

    private readonly AudioEngine _engine;
    private readonly SettingsStore _store;
    private readonly WindowsDucking _ducking;
    private readonly ChangeFeed _feed;
    private readonly DispatcherTimer _saveTimer;
    private readonly DispatcherTimer _duckingTimer;
    private SoundControlSettings _settings;

    public RulesService(AudioEngine engine, SettingsStore store, WindowsDucking ducking, ChangeFeed feed, SoundControlSettings settings)
    {
        _engine = engine;
        _store = store;
        _ducking = ducking;
        _feed = feed;
        _settings = settings.EnsureProfiles();
        _saveTimer = new DispatcherTimer(SaveDelay, DispatcherPriority.Background, (_, _) => SaveNow(), Dispatcher.CurrentDispatcher);
        _saveTimer.Stop();
        _duckingTimer = new DispatcherTimer(DuckingCheckInterval, DispatcherPriority.Background, (_, _) => EnforceDucking(), Dispatcher.CurrentDispatcher);
        _duckingTimer.Stop();
    }

    /// <summary>Las reglas o los ajustes cambiaron.</summary>
    public event EventHandler? Changed;

    public SoundControlSettings Settings => _settings;

    public string ConfigPath => _store.FilePath;

    public bool RulesEnabled
    {
        get => _settings.RulesEnabled;
        set
        {
            if (value == _settings.RulesEnabled)
            {
                return;
            }

            Update(_settings with { RulesEnabled = value });
            _engine.RulesEnabled = value;
            Info(value ? "Reglas activadas." : "Reglas en pausa: se guardan pero no se aplican.");
        }
    }

    public bool KeepWindowsDuckingOff
    {
        get => _settings.KeepWindowsDuckingOff;
        set
        {
            if (value == _settings.KeepWindowsDuckingOff)
            {
                return;
            }

            if (value)
            {
                Update(_settings with { KeepWindowsDuckingOff = true });
                EnforceDucking();
            }
            else
            {
                var previous = _settings.PreviousDuckingPreference is { } stored && Enum.IsDefined((DuckingPreference)stored)
                    ? (DuckingPreference)stored
                    : DuckingPreference.ReduceBy80;
                Update(_settings with { KeepWindowsDuckingOff = false, PreviousDuckingPreference = null });
                TrySetDucking(previous, $"Atenuación de comunicaciones de Windows devuelta a \"{WindowsDucking.Describe(previous)}\".");
            }
        }
    }

    /// <summary>Lo que Windows hace ahora durante las llamadas.</summary>
    public string DuckingStatus
    {
        get
        {
            try
            {
                return "Windows durante llamadas: " + WindowsDucking.Describe(_ducking.Get());
            }
            catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException)
            {
                return "No se pudo leer la atenuación de Windows.";
            }
        }
    }

    public void Start()
    {
        _engine.RulesEnabled = _settings.RulesEnabled;
        _engine.SetRules(RulePolicy.From(_settings));
        if (_settings.KeepWindowsDuckingOff)
        {
            EnforceDucking();
        }

        _duckingTimer.Start();
    }

    public (bool Manage, string? DeviceId) DesiredRoute(string appKey) => _settings.DesiredRoute(appKey);

    public AppRouteSettings? RouteFor(string appKey) => _settings.RouteFor(appKey);

    /// <summary>Guarda la salida elegida para una app (null: la predeterminada de Windows).</summary>
    public void SetRoute(string appKey, string displayName, string? deviceId, string? deviceName)
    {
        var current = _settings.RouteFor(appKey);
        if (string.Equals(current?.DeviceId, deviceId, StringComparison.OrdinalIgnoreCase)
            && _settings.ManagedRouteApps.Contains(appKey, StringComparer.OrdinalIgnoreCase))
        {
            return;
        }

        Update(_settings.WithRoute(appKey, displayName, deviceId, deviceName));
    }

    public PinnedDevice? PinnedFor(AudioFlow flow) => _settings.PinnedFor(flow);

    /// <summary>Fija (o suelta, con null) el dispositivo predeterminado de un tipo.</summary>
    public void SetPinned(AudioFlow flow, PinnedDevice? pinned)
    {
        var current = _settings.PinnedFor(flow);
        if (current == pinned)
        {
            return;
        }

        Update(_settings.WithPinned(flow, pinned));
        var kind = flow == AudioFlow.Output ? "salida" : "entrada";
        Info(pinned is null
            ? $"{current?.DisplayName} ya no está fijado como {kind} predeterminada."
            : $"{pinned.DisplayName} fijado como {kind} predeterminada: si Windows cambia de dispositivo, SoundControl lo devuelve.");
    }

    public bool FollowHeadphones
    {
        get => _settings.FollowHeadphones;
        set
        {
            if (value == _settings.FollowHeadphones)
            {
                return;
            }

            Update(_settings with { FollowHeadphones = value });
            Info(value
                ? "Al conectar audífonos, el sonido pasará a ellos; al desconectarlos, volverá a la salida fijada."
                : "SoundControl ya no cambiará a los audífonos al conectarlos.");
        }
    }

    public AppTheme Theme
    {
        get => _settings.Theme;
        set
        {
            if (value != _settings.Theme)
            {
                Update(_settings with { Theme = value });
            }
        }
    }

    /// <summary>Se activó un perfil. El bool dice si fue automático (al abrir una app).</summary>
    public event EventHandler<(ProfileSettings Profile, bool Automatic)>? ProfileActivated;

    public IReadOnlyList<ProfileSettings> Profiles => _settings.Profiles;

    public ProfileSettings? ActiveProfile => _settings.ActiveProfile;

    public void ActivateProfile(string profileId, bool automatic = false, string? reason = null)
    {
        if (_settings.FindProfile(profileId) is not { } profile)
        {
            return;
        }

        if (profile.Id != _settings.ActiveProfileId)
        {
            UpdateRules(_settings.ActivateProfile(profileId));
            Info($"Perfil \"{profile.Name}\" activado{(reason is null ? string.Empty : $" ({reason})")}.");
        }

        ProfileActivated?.Invoke(this, (profile, automatic));
    }

    /// <summary>Crea un perfil copiando las reglas en uso y lo activa.</summary>
    public string AddProfile(string name)
    {
        Update(_settings.AddProfile(name, out var id));
        Info($"Perfil \"{_settings.FindProfile(id)!.Name}\" creado con las reglas de ahora.");
        ActivateProfile(id);
        return id;
    }

    public void RenameProfile(string profileId, string name) => Update(_settings.RenameProfile(profileId, name));

    public void RemoveProfile(string profileId)
    {
        if (_settings.FindProfile(profileId) is not { } profile || _settings.Profiles.Count <= 1)
        {
            return;
        }

        UpdateRules(_settings.RemoveProfile(profileId));
        Info($"Perfil \"{profile.Name}\" borrado.");
    }

    public void SetProfileHotkey(string profileId, string? hotkey) => Update(_settings.WithProfileHotkey(profileId, hotkey));

    public void AddProfileTrigger(string profileId, AppTrigger trigger) =>
        Update(_settings.UpdateProfile(profileId, p => p.TriggerApps.Any(t => string.Equals(t.AppKey, trigger.AppKey, StringComparison.OrdinalIgnoreCase))
            ? p
            : p with { TriggerApps = [.. p.TriggerApps, trigger] }));

    public void RemoveProfileTrigger(string profileId, string appKey) =>
        Update(_settings.UpdateProfile(profileId, p => p with
        {
            TriggerApps = p.TriggerApps.Where(t => !string.Equals(t.AppKey, appKey, StringComparison.OrdinalIgnoreCase)).ToList(),
        }));

    public GlobalHotkeys Hotkeys => _settings.Hotkeys;

    public void SetGlobalHotkey(Func<GlobalHotkeys, string?, GlobalHotkeys> change, string? hotkey) =>
        Update(_settings.WithGlobalHotkeys(change, hotkey));

    public AppHotkeys? HotkeysForApp(string appKey) =>
        _settings.AppHotkeys.FirstOrDefault(a => string.Equals(a.AppKey, appKey, StringComparison.OrdinalIgnoreCase));

    public IReadOnlyList<AppHotkeys> AllAppHotkeys => _settings.AppHotkeys;

    public void SetAppHotkeys(string appKey, string displayName, Func<AppHotkeys, AppHotkeys> change, string? assigned) =>
        Update(_settings.WithAppHotkeys(appKey, displayName, change, assigned));

    /// <summary>Recuerda que ya se avisó que la app sigue en la bandeja al cerrar la ventana.</summary>
    public void MarkTrayHintShown()
    {
        if (!_settings.TrayHintShown)
        {
            Update(_settings with { TrayHintShown = true });
        }
    }

    public RuleSettings RuleForApp(string appKey) => _settings.ForApp(appKey) ?? RuleSettings.None;

    public RuleSettings RuleForDevice(string deviceId) => _settings.ForDevice(deviceId) ?? RuleSettings.None;

    public void UpdateApp(string appKey, string displayName, Func<RuleSettings, RuleSettings> change) =>
        UpdateRules(_settings.WithApp(appKey, displayName, change(RuleForApp(appKey))));

    public void UpdateDevice(string deviceId, string displayName, Func<RuleSettings, RuleSettings> change) =>
        UpdateRules(_settings.WithDevice(deviceId, displayName, change(RuleForDevice(deviceId))));

    public void RemoveApp(string appKey)
    {
        var rule = _settings.Apps.FirstOrDefault(a => string.Equals(a.AppKey, appKey, StringComparison.OrdinalIgnoreCase));
        UpdateRules(_settings.WithApp(appKey, rule?.DisplayName ?? appKey, RuleSettings.None));
        Info($"Regla quitada: {rule?.DisplayName ?? appKey}.");
    }

    public void RemoveDevice(string deviceId)
    {
        var rule = _settings.Devices.FirstOrDefault(d => string.Equals(d.DeviceId, deviceId, StringComparison.OrdinalIgnoreCase));
        UpdateRules(_settings.WithDevice(deviceId, rule?.DisplayName ?? deviceId, RuleSettings.None));
        Info($"Regla quitada: {rule?.DisplayName ?? deviceId}.");
    }

    public void Dispose()
    {
        _duckingTimer.Stop();
        if (_saveTimer.IsEnabled)
        {
            SaveNow();
        }
    }

    /// <summary>Copia la configuración actual a un archivo.</summary>
    public void Export(string path)
    {
        SettingsStore.Export(_settings, path);
        Info($"Configuración exportada a {path}");
    }

    /// <summary>Carga una configuración exportada. Antes guarda una copia de la actual junto a config.json.</summary>
    public void Import(string path)
    {
        var imported = SettingsStore.Import(path);
        var backup = _store.BackupBeforeReplace(_settings, "importar");
        Replace(imported, $"Configuración importada de {path}. La anterior quedó en {backup}");
    }

    /// <summary>Vuelve a la configuración inicial. Antes guarda una copia de la actual junto a config.json.</summary>
    public void RestoreDefaults()
    {
        var backup = _store.BackupBeforeReplace(_settings, "restaurar");
        Replace(new SoundControlSettings(), $"Configuración restaurada a los valores por defecto. La anterior quedó en {backup}");
    }

    private void Replace(SoundControlSettings next, string message)
    {
        var previous = _settings;
        next = next.EnsureProfiles() with
        {
            // Las apps que SoundControl mandó a otra salida vuelven a la predeterminada si la nueva configuración no las enruta.
            ManagedRouteApps = previous.ManagedRouteApps.Union(next.ManagedRouteApps, StringComparer.OrdinalIgnoreCase).ToList(),
            PreviousDuckingPreference = next.PreviousDuckingPreference ?? previous.PreviousDuckingPreference,
            TrayHintShown = previous.TrayHintShown || next.TrayHintShown,
        };

        // La atenuación de Windows se pasa por su propio ajuste, que sabe devolverla o mantenerla apagada.
        var duckingOff = next.KeepWindowsDuckingOff;
        UpdateRules(next with { KeepWindowsDuckingOff = previous.KeepWindowsDuckingOff });
        KeepWindowsDuckingOff = duckingOff;
        SaveNow();
        Info(message);
    }

    private void UpdateRules(SoundControlSettings next)
    {
        Update(next);
        _engine.SetRules(RulePolicy.From(next));
    }

    private void Update(SoundControlSettings next)
    {
        _settings = next;
        _saveTimer.Stop();
        _saveTimer.Start();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void SaveNow()
    {
        _saveTimer.Stop();
        try
        {
            // El perfil activo guarda una copia de las reglas en uso.
            _settings = _settings.CaptureActive();
            _store.Save(_settings);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _feed.Publish(new AudioEvent(DateTime.Now, AudioEventKind.Error, Detail: $"No se pudo guardar config.json: {ex.Message}"));
        }
    }

    private void EnforceDucking()
    {
        if (!_settings.KeepWindowsDuckingOff)
        {
            return;
        }

        DuckingPreference current;
        try
        {
            current = _ducking.Get();
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException)
        {
            return;
        }

        if (current == DuckingPreference.DoNothing)
        {
            return;
        }

        if (_settings.PreviousDuckingPreference is null)
        {
            Update(_settings with { PreviousDuckingPreference = (int)current });
        }

        TrySetDucking(DuckingPreference.DoNothing,
            $"Atenuación de comunicaciones de Windows desactivada (estaba en \"{WindowsDucking.Describe(current)}\"). Aplica a las llamadas que empiecen desde ahora.");
    }

    private void TrySetDucking(DuckingPreference preference, string message)
    {
        try
        {
            _ducking.Set(preference);
            Info(message);
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException)
        {
            _feed.Publish(new AudioEvent(DateTime.Now, AudioEventKind.Error, Detail: $"No se pudo cambiar la atenuación de Windows: {ex.Message}"));
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void Info(string message) => _feed.Publish(new AudioEvent(DateTime.Now, AudioEventKind.Info, Detail: message));
}
