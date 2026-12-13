using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using SoundControl.App.Services;
using SoundControl.Core.Audio;
using SoundControl.Core.Config;

namespace SoundControl.App.ViewModels;

/// <summary>
/// Un control de volumen con silencio y reglas: el general de un dispositivo o el de una app.
/// Volume va de 0 a 100 en pasos enteros.
/// </summary>
/// <remarks>
/// Lo que el usuario hace en SoundControl manda: mover el control de algo bloqueado cambia el valor
/// bloqueado, y silenciar algo marcado como "no se silencia" quita esa marca.
/// </remarks>
public abstract class ChannelViewModel : ObservableObject
{
    // Mientras el usuario mueve un control, se ignoran los valores que llegan del motor para que no
    // salte hacia atrás. Pasado este tiempo, el estado real vuelve a mandar (ver Reapply).
    private static readonly TimeSpan UserEditHold = TimeSpan.FromMilliseconds(600);

    private double _volume;
    private bool _isMuted;
    private double _peak;
    private DateTime _lastUserEdit = DateTime.MinValue;
    private RuleSettings _rule = RuleSettings.None;

    public double Volume
    {
        get => _volume;
        set
        {
            var rounded = Math.Clamp(Math.Round(value), 0, _rule.MaxVolume ?? 100);
            if (!Set(ref _volume, rounded))
            {
                return;
            }

            _lastUserEdit = DateTime.UtcNow;
            OnPropertyChanged(nameof(VolumeText));
            if (IsLocked)
            {
                // Primero la regla: así el motor no "corrige" el cambio que el usuario está haciendo.
                ChangeRule(r => r with { LockedVolume = (int)rounded });
            }

            SendVolume((float)(rounded / 100));
        }
    }

    public bool IsMuted
    {
        get => _isMuted;
        set
        {
            if (!Set(ref _isMuted, value))
            {
                return;
            }

            _lastUserEdit = DateTime.UtcNow;
            if (value && KeepUnmuted)
            {
                ChangeRule(r => r with { KeepUnmuted = false });
            }

            SendMute(value);
        }
    }

    public string VolumeText => _volume.ToString("0");

    /// <summary>Nivel de sonido actual, de 0 a 1.</summary>
    public double Peak
    {
        get => _peak;
        set => Set(ref _peak, value);
    }

    /// <summary>Candado: fija el volumen actual y revierte cualquier cambio externo.</summary>
    public bool IsLocked
    {
        get => _rule.LockedVolume is not null;
        set
        {
            if (value != IsLocked)
            {
                ChangeRule(r => r with { LockedVolume = value ? (int)Math.Min(_volume, r.MaxVolume ?? 100) : null });
            }
        }
    }

    public bool HasMaxLimit
    {
        get => _rule.MaxVolume is not null;
        set
        {
            if (value != HasMaxLimit)
            {
                ChangeRule(r => r with { MaxVolume = value ? DefaultMax() : null });
            }
        }
    }

    public double MaxVolume
    {
        get => _rule.MaxVolume ?? 100;
        set
        {
            var max = (int)Math.Clamp(Math.Round(value), 0, 100);
            if (HasMaxLimit && max != _rule.MaxVolume)
            {
                ChangeRule(r => r with
                {
                    MaxVolume = max,
                    LockedVolume = r.LockedVolume is { } locked ? Math.Min(locked, max) : null,
                });
            }
        }
    }

    public bool KeepUnmuted
    {
        get => _rule.KeepUnmuted;
        set
        {
            if (value != KeepUnmuted)
            {
                ChangeRule(r => r with { KeepUnmuted = value });
            }
        }
    }

    public bool HasRule => !_rule.IsEmpty;

    public string RuleSummary => Capitalize(_rule.Describe());

    public string LockToolTip => IsLocked
        ? $"Bloqueado en {_rule.LockedVolume}%: si otra app o Windows lo cambia, SoundControl lo devuelve. Clic para desbloquear."
        : "Bloquear el volumen actual";

    protected void ApplyFromEngine(float volume, bool muted)
    {
        if (DateTime.UtcNow - _lastUserEdit < UserEditHold)
        {
            return;
        }

        if (Set(ref _volume, Math.Round(volume * 100), nameof(Volume)))
        {
            OnPropertyChanged(nameof(VolumeText));
        }

        Set(ref _isMuted, muted, nameof(IsMuted));
    }

    /// <summary>Muestra la regla guardada, sin volver a guardarla.</summary>
    protected void ApplyRule(RuleSettings rule)
    {
        if (_rule == rule)
        {
            return;
        }

        _rule = rule;
        OnPropertyChanged(nameof(IsLocked));
        OnPropertyChanged(nameof(HasMaxLimit));
        OnPropertyChanged(nameof(MaxVolume));
        OnPropertyChanged(nameof(KeepUnmuted));
        OnPropertyChanged(nameof(HasRule));
        OnPropertyChanged(nameof(RuleSummary));
        OnPropertyChanged(nameof(LockToolTip));
    }

    protected abstract void SendVolume(float volume);

    protected abstract void SendMute(bool muted);

    protected abstract void SaveRule(RuleSettings rule);

    private void ChangeRule(Func<RuleSettings, RuleSettings> change)
    {
        var next = change(_rule).Normalized();
        ApplyRule(next);
        SaveRule(next);
    }

    private int DefaultMax()
    {
        var current = (int)_volume;
        return current is > 0 and < 100 ? current : 80;
    }

    private static string Capitalize(string text) => text.Length == 0 ? text : char.ToUpper(text[0]) + text[1..];
}

public sealed class DeviceViewModel : ChannelViewModel
{
    private readonly AudioEngine engine;
    private readonly RulesService rules;
    private readonly DefaultDeviceService defaults;
    private readonly AppRoutingService routing;
    private DeviceInfo? _info;
    private bool _isDefault;
    private bool _isDefaultForEveryUse;
    private bool _isPinned;

    public DeviceViewModel(AudioEngine engine, RulesService rules, DefaultDeviceService defaults, AppRoutingService routing, string id)
    {
        this.engine = engine;
        this.rules = rules;
        this.defaults = defaults;
        this.routing = routing;
        Id = id;
        MakeDefaultCommand = new RelayCommand(() =>
        {
            if (_info is not null)
            {
                defaults.Choose(_info);
            }
        });
    }

    public ICommand MakeDefaultCommand { get; }

    public AudioFlow Flow { get; private set; }

    /// <summary>Predeterminado para todo uso: normal y comunicaciones.</summary>
    public bool IsDefaultForEveryUse { get => _isDefaultForEveryUse; private set => Set(ref _isDefaultForEveryUse, value); }

    /// <summary>SoundControl lo mantiene como predeterminado.</summary>
    public bool IsPinned
    {
        get => _isPinned;
        set
        {
            if (value == _isPinned)
            {
                return;
            }

            Set(ref _isPinned, value);
            rules.SetPinned(Flow, value ? new PinnedDevice(Id, Name) : null);
            if (value && _info is not null && !IsDefaultForEveryUse)
            {
                defaults.Choose(_info);
            }

            OnPropertyChanged(nameof(PinToolTip));
        }
    }

    public string PinToolTip => IsPinned
        ? "Fijado: si Windows cambia el predeterminado, SoundControl lo devuelve aquí. Clic para soltarlo."
        : Flow == AudioFlow.Output
            ? "Fijar como salida predeterminada: Windows no podrá cambiarla por su cuenta."
            : "Fijar como micrófono predeterminado: Windows no podrá cambiarlo por su cuenta.";

    public string UseLabel => Flow == AudioFlow.Output ? "Usar esta salida" : "Usar este micrófono";
    private string _name = string.Empty;
    private string _subtitle = string.Empty;
    private string _glyph = Glyphs.Speaker;
    private bool _hasApps;

    public string Id { get; }

    public ObservableCollection<AppViewModel> Apps { get; } = [];

    public string Name { get => _name; private set => Set(ref _name, value); }

    public string Subtitle { get => _subtitle; private set => Set(ref _subtitle, value); }

    public string Glyph { get => _glyph; private set => Set(ref _glyph, value); }

    public bool HasApps { get => _hasApps; private set => Set(ref _hasApps, value); }

    public bool IsDefault { get => _isDefault; private set => Set(ref _isDefault, value); }

    public void Update(DeviceInfo device)
    {
        _info = device;
        Flow = device.Flow;
        IsDefault = device.IsDefault;
        IsDefaultForEveryUse = device.IsDefault && device.IsDefaultCommunications;
        if (Set(ref _isPinned, string.Equals(rules.PinnedFor(device.Flow)?.DeviceId, Id, StringComparison.OrdinalIgnoreCase), nameof(IsPinned)))
        {
            OnPropertyChanged(nameof(PinToolTip));
        }

        Name = device.Name;
        Glyph = Glyphs.ForDevice(device);
        Subtitle = device.IsDefault && device.IsDefaultCommunications ? "Predeterminado · comunicaciones"
            : device.IsDefault ? "Predeterminado"
            : device.IsDefaultCommunications ? "Predeterminado para comunicaciones"
            : device.Flow == AudioFlow.Output ? "Salida" : "Entrada";

        ApplyRule(rules.RuleForDevice(Id));
        ApplyFromEngine(device.Volume, device.IsMuted);
        CollectionSync.Sync(Apps, device.Apps, a => a.Key, vm => vm.Key, a => new AppViewModel(engine, rules, routing, device.Id, device.Flow == AudioFlow.Output, a.Key), (vm, a) => vm.Update(a));
        HasApps = device.Apps.Count > 0;
    }

    protected override void SendVolume(float volume) => engine.SetDeviceVolume(Id, volume);

    protected override void SendMute(bool muted) => engine.SetDeviceMute(Id, muted);

    protected override void SaveRule(RuleSettings rule) => rules.UpdateDevice(Id, Name, _ => rule);
}

public sealed class AppViewModel(AudioEngine engine, RulesService rules, AppRoutingService routing, string deviceId, bool isOutput, string key) : ChannelViewModel
{
    private string _name = string.Empty;
    private string _detail = string.Empty;
    private ImageSource? _icon;
    private string _glyph = Glyphs.App;
    private bool _isActive;
    private AppHotkeys? _hotkeys;

    public string Key { get; } = key;

    public IReadOnlyList<string> SessionIds { get; private set; } = [];

    public string Name { get => _name; private set => Set(ref _name, value); }

    public string Detail { get => _detail; private set => Set(ref _detail, value); }

    public ImageSource? Icon { get => _icon; private set => Set(ref _icon, value); }

    /// <summary>Glifo cuando no hay icono del ejecutable.</summary>
    public string Glyph { get => _glyph; private set => Set(ref _glyph, value); }

    public bool IsActive { get => _isActive; private set => Set(ref _isActive, value); }

    private AppInfo? _app;
    private string _outputsSignature = string.Empty;
    private string? _routedOutputName;

    /// <summary>Se puede elegir la salida: Windows lo permite y es una app real sonando en una salida.</summary>
    public bool SupportsRouting => isOutput && SupportsHotkeys && routing.IsSupported;

    /// <summary>Las salidas a elegir, empezando por "la predeterminada de Windows".</summary>
    public ObservableCollection<OutputOptionViewModel> OutputOptions { get; } = [];

    public string? RoutedOutputName
    {
        get => _routedOutputName;
        private set
        {
            if (Set(ref _routedOutputName, value))
            {
                OnPropertyChanged(nameof(IsRouted));
            }
        }
    }

    public bool IsRouted => _routedOutputName is not null;

    /// <summary>Rehace la lista de salidas para elegir. La llama el mezclador con cada foto nueva.</summary>
    public void UpdateOutputs(IReadOnlyList<DeviceInfo> outputs)
    {
        var routedId = _app?.RoutedOutputId;
        RoutedOutputName = routedId is null ? null : outputs.FirstOrDefault(d => SameDevice(d.Id, routedId))?.Name ?? "otra salida";

        var signature = $"{SupportsRouting}|{routedId}|" + string.Join("|", outputs.Select(d => d.Id + d.Name));
        if (signature == _outputsSignature)
        {
            return;
        }

        _outputsSignature = signature;
        OnPropertyChanged(nameof(SupportsRouting));
        OutputOptions.Clear();
        OutputOptions.Add(new OutputOptionViewModel("La predeterminada de Windows", Glyphs.App, routedId is null,
            () => routing.Choose(Key, Name, null)));
        foreach (var device in outputs)
        {
            OutputOptions.Add(new OutputOptionViewModel(device.Name, Glyphs.ForDevice(device), SameDevice(device.Id, routedId),
                () => routing.Choose(Key, Name, device)));
        }
    }

    private static bool SameDevice(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>Las apps tienen atajos propios; los dispositivos no.</summary>
    public bool SupportsHotkeys => Key != AppNaming.SystemSoundsKey && !Key.StartsWith('#');

    public string? HotkeyUp
    {
        get => _hotkeys?.VolumeUp;
        set => rules.SetAppHotkeys(Key, Name, a => a with { VolumeUp = value }, value);
    }

    public string? HotkeyDown
    {
        get => _hotkeys?.VolumeDown;
        set => rules.SetAppHotkeys(Key, Name, a => a with { VolumeDown = value }, value);
    }

    public string? HotkeyMute
    {
        get => _hotkeys?.Mute;
        set => rules.SetAppHotkeys(Key, Name, a => a with { Mute = value }, value);
    }

    public void Update(AppInfo app)
    {
        var hotkeys = rules.HotkeysForApp(Key);
        if (hotkeys != _hotkeys)
        {
            _hotkeys = hotkeys;
            OnPropertyChanged(nameof(HotkeyUp));
            OnPropertyChanged(nameof(HotkeyDown));
            OnPropertyChanged(nameof(HotkeyMute));
        }

        _app = app;
        Name = app.DisplayName;
        SessionIds = app.Sessions.Select(s => s.Id).ToList();
        IsActive = app.IsActive;
        Glyph = app.IsSystemSounds ? Glyphs.System : Glyphs.App;
        Icon ??= app.IsSystemSounds ? null : AppIconCache.Get(app.ExePath);

        var parts = new List<string>();
        if (!app.IsSystemSounds && !string.IsNullOrEmpty(app.ExeName))
        {
            parts.Add(app.ExeName);
        }

        if (app.Sessions.Count > 1)
        {
            parts.Add($"{app.Sessions.Count} sesiones");
        }

        if (RoutedOutputName is { } routedName)
        {
            parts.Add("sale por " + routedName);
        }

        Detail = string.Join(" · ", parts);
        ApplyRule(rules.RuleForApp(Key));
        ApplyFromEngine(app.Volume, app.IsMuted);
    }

    protected override void SendVolume(float volume) => engine.SetAppVolume(deviceId, Key, volume);

    protected override void SendMute(bool muted) => engine.SetAppMute(deviceId, Key, muted);

    // La regla de una app vale en todos los dispositivos.
    protected override void SaveRule(RuleSettings rule) => rules.UpdateApp(Key, Name, _ => rule);
}

public enum LogFilter
{
    All,
    External,
    Rules,
    Warnings,
}

public sealed class EventItemViewModel(AudioEvent audioEvent)
{
    public DateTime Timestamp { get; } = audioEvent.Timestamp;

    public string Time { get; } = audioEvent.Timestamp.ToString("HH:mm:ss");

    public string Text { get; } = audioEvent.Describe();

    public string Source { get; } = audioEvent.SourceLabel == "-" ? string.Empty : audioEvent.SourceLabel;

    /// <summary>Cambio de volumen o silencio que no hizo SoundControl: se resalta.</summary>
    public bool IsExternalChange { get; } = audioEvent.IsExternalChange;

    /// <summary>Corrección hecha por una regla.</summary>
    public bool IsRuleAction { get; } = audioEvent.IsRuleAction;

    public bool IsWarning { get; } = audioEvent.Kind == AudioEventKind.Warning;

    public bool IsError { get; } = audioEvent.Kind == AudioEventKind.Error;

    public bool Matches(LogFilter filter, string search) =>
        (filter switch
        {
            LogFilter.External => IsExternalChange,
            LogFilter.Rules => IsRuleAction,
            LogFilter.Warnings => IsWarning || IsError,
            _ => true,
        })
        && (search.Length == 0 || Text.Contains(search, StringComparison.CurrentCultureIgnoreCase));

    public string ToLogLine() => $"{Timestamp:yyyy-MM-dd HH:mm:ss} | {(Source.Length == 0 ? "-" : Source),-12} | {Text}";
}

/// <summary>Una regla guardada, aunque la app no esté sonando ahora.</summary>
public sealed class SavedRuleViewModel(string title, string kind, string summary, Action remove)
{
    public string Title { get; } = title;

    public string Kind { get; } = kind;

    public string Summary { get; } = summary;

    public ICommand RemoveCommand { get; } = new RelayCommand(remove);
}

public sealed class MixerViewModel : ObservableObject
{
    private const int MaxEvents = 500;

    private readonly AudioEngine _engine;
    private readonly RulesService _rules;
    private readonly StartupRegistration _startup;
    private readonly DefaultDeviceService _defaults;
    private readonly AppRoutingService _routing;
    private readonly string _exePath;
    private AudioSystemState _lastState = AudioSystemState.Empty;
    private DeviceViewModel? _defaultOutput;
    private bool _showInputs;
    private bool _isLogVisible = true;
    private string _summary = "Leyendo dispositivos de audio…";
    private string _newProfileName = string.Empty;
    private IReadOnlyList<AppChoice> _runningApps = [];
    private LogFilter _logFilter;
    private string _logSearch = string.Empty;
    private bool _hasVisibleEvents;

    public MixerViewModel(AudioEngine engine, RulesService rules, DefaultDeviceService defaults, AppRoutingService routing, StartupRegistration startup, string exePath)
    {
        _engine = engine;
        _rules = rules;
        _defaults = defaults;
        _routing = routing;
        _startup = startup;
        _exePath = exePath;
        _offerShortcut = StartMenuShortcut.ShouldOffer(exePath, System.IO.File.Exists(StartMenuShortcut.DefaultPath));
        _rules.Changed += (_, _) =>
        {
            Reapply();
            RefreshSettings();
        };
        RefreshSettings();

        AddProfileCommand = new RelayCommand(() =>
        {
            _rules.AddProfile(string.IsNullOrWhiteSpace(NewProfileName) ? "Perfil" : NewProfileName);
            NewProfileName = string.Empty;
        });

        EventsView = CollectionViewSource.GetDefaultView(Events);
        EventsView.Filter = item => ((EventItemViewModel)item).Matches(_logFilter, _logSearch);
        ClearEventsCommand = new RelayCommand(() =>
        {
            Events.Clear();
            UpdateHasVisibleEvents();
        });
    }

    public ObservableCollection<DeviceViewModel> Outputs { get; } = [];

    public ObservableCollection<DeviceViewModel> Inputs { get; } = [];

    public ObservableCollection<EventItemViewModel> Events { get; } = [];

    /// <summary>Los eventos que pasan el filtro del registro.</summary>
    public ICollectionView EventsView { get; }

    public ICommand ClearEventsCommand { get; }

    public LogFilter LogFilter
    {
        get => _logFilter;
        set
        {
            if (Set(ref _logFilter, value))
            {
                OnPropertyChanged(nameof(FilterAll));
                OnPropertyChanged(nameof(FilterExternal));
                OnPropertyChanged(nameof(FilterRules));
                OnPropertyChanged(nameof(FilterWarnings));
                RefreshEventsView();
            }
        }
    }

    public bool FilterAll { get => _logFilter == LogFilter.All; set { if (value) LogFilter = LogFilter.All; } }

    public bool FilterExternal { get => _logFilter == LogFilter.External; set { if (value) LogFilter = LogFilter.External; } }

    public bool FilterRules { get => _logFilter == LogFilter.Rules; set { if (value) LogFilter = LogFilter.Rules; } }

    public bool FilterWarnings { get => _logFilter == LogFilter.Warnings; set { if (value) LogFilter = LogFilter.Warnings; } }

    public string LogSearch
    {
        get => _logSearch;
        set
        {
            if (Set(ref _logSearch, (value ?? string.Empty).Trim()))
            {
                RefreshEventsView();
            }
        }
    }

    public bool HasVisibleEvents
    {
        get => _hasVisibleEvents;
        private set => Set(ref _hasVisibleEvents, value);
    }

    public string NoEventsMessage => Events.Count == 0
        ? "Aquí aparecerá cada cambio de volumen, quién lo hizo y lo que corrigieron tus reglas."
        : "Ningún cambio coincide con el filtro.";

    /// <summary>Los eventos visibles, del más antiguo al más reciente, listos para guardar en un archivo.</summary>
    public IReadOnlyList<string> VisibleEventLines() =>
        EventsView.Cast<EventItemViewModel>().Reverse().Select(e => e.ToLogLine()).ToList();

    public ObservableCollection<SavedRuleViewModel> SavedRules { get; } = [];

    public ObservableCollection<DeviceViewModel> VisibleDevices => _showInputs ? Inputs : Outputs;

    public bool ShowInputs
    {
        get => _showInputs;
        set
        {
            if (Set(ref _showInputs, value))
            {
                OnPropertyChanged(nameof(ShowOutputs));
                OnPropertyChanged(nameof(VisibleDevices));
                OnPropertyChanged(nameof(EmptyMessage));
                OnPropertyChanged(nameof(HasVisibleDevices));
            }
        }
    }

    public bool ShowOutputs
    {
        get => !_showInputs;
        set => ShowInputs = !value;
    }

    public bool HasVisibleDevices => VisibleDevices.Count > 0;

    public string EmptyMessage => _showInputs
        ? "No hay micrófonos activos."
        : "No hay dispositivos de salida activos.";

    public bool IsLogVisible
    {
        get => _isLogVisible;
        set => Set(ref _isLogVisible, value);
    }

    public string Summary
    {
        get => _summary;
        private set => Set(ref _summary, value);
    }

    public bool RulesEnabled
    {
        get => _rules.RulesEnabled;
        set => _rules.RulesEnabled = value;
    }

    public bool KeepWindowsDuckingOff
    {
        get => _rules.KeepWindowsDuckingOff;
        set => _rules.KeepWindowsDuckingOff = value;
    }

    public string DuckingStatus => _rules.DuckingStatus;

    public void ExportSettings(string path) => _rules.Export(path);

    public void ImportSettings(string path) => _rules.Import(path);

    public void RestoreDefaults() => _rules.RestoreDefaults();

    public bool ThemeSystem { get => _rules.Theme == AppTheme.System; set { if (value) SetTheme(AppTheme.System); } }

    public bool ThemeDark { get => _rules.Theme == AppTheme.Dark; set { if (value) SetTheme(AppTheme.Dark); } }

    public bool ThemeLight { get => _rules.Theme == AppTheme.Light; set { if (value) SetTheme(AppTheme.Light); } }

    private void SetTheme(AppTheme theme)
    {
        _rules.Theme = theme;
        OnPropertyChanged(nameof(ThemeSystem));
        OnPropertyChanged(nameof(ThemeDark));
        OnPropertyChanged(nameof(ThemeLight));
    }

    public bool FollowHeadphones
    {
        get => _rules.FollowHeadphones;
        set => _rules.FollowHeadphones = value;
    }

    public string ConfigPath => _rules.ConfigPath;

    public bool HasSavedRules => SavedRules.Count > 0;

    public ObservableCollection<ProfileViewModel> Profiles { get; } = [];

    public string ActiveProfileName => _rules.ActiveProfile?.Name ?? ProfileOperations.DefaultProfileName;

    public ICommand AddProfileCommand { get; }

    public string NewProfileName
    {
        get => _newProfileName;
        set => Set(ref _newProfileName, value ?? string.Empty);
    }

    /// <summary>Apps que suenan ahora: las opciones para "activar al abrir".</summary>
    public IReadOnlyList<AppChoice> RunningApps
    {
        get => _runningApps;
        private set => Set(ref _runningApps, value);
    }

    public string? HotkeyToggleRules
    {
        get => _rules.Hotkeys.ToggleRules;
        set => _rules.SetGlobalHotkey((h, k) => h with { ToggleRules = k }, value);
    }

    public string? HotkeyForegroundUp
    {
        get => _rules.Hotkeys.ForegroundVolumeUp;
        set => _rules.SetGlobalHotkey((h, k) => h with { ForegroundVolumeUp = k }, value);
    }

    public string? HotkeyForegroundDown
    {
        get => _rules.Hotkeys.ForegroundVolumeDown;
        set => _rules.SetGlobalHotkey((h, k) => h with { ForegroundVolumeDown = k }, value);
    }

    public string? HotkeyForegroundMute
    {
        get => _rules.Hotkeys.ForegroundMute;
        set => _rules.SetGlobalHotkey((h, k) => h with { ForegroundMute = k }, value);
    }

    public string? HotkeyNextOutput
    {
        get => _rules.Hotkeys.NextOutput;
        set => _rules.SetGlobalHotkey((h, k) => h with { NextOutput = k }, value);
    }

    /// <summary>Sube o baja una app en todas las salidas donde suena, como si se moviera su control.</summary>
    public AppVolumeResult? AdjustApp(string appKey, double delta)
    {
        var apps = AppsWithKey(appKey);
        if (apps.Count == 0)
        {
            return null;
        }

        foreach (var app in apps)
        {
            if (app.IsMuted && delta > 0)
            {
                app.IsMuted = false;
            }

            app.Volume = Math.Clamp(Math.Round(app.Volume + delta), 0, 100);
        }

        return Result(apps[0]);
    }

    public AppVolumeResult? ToggleAppMute(string appKey)
    {
        var apps = AppsWithKey(appKey);
        if (apps.Count == 0)
        {
            return null;
        }

        var mute = !apps[0].IsMuted;
        foreach (var app in apps)
        {
            app.IsMuted = mute;
        }

        return Result(apps[0]);
    }

    /// <summary>Pasa el sonido a la siguiente salida, en orden alfabético.</summary>
    public DeviceViewModel? SwitchToNextOutput()
    {
        var outputs = Outputs.OrderBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        if (outputs.Count < 2)
        {
            return null;
        }

        var current = outputs.FindIndex(d => d.IsDefault);
        var next = outputs[(current + 1) % outputs.Count];
        next.MakeDefaultCommand.Execute(null);
        return next;
    }

    private List<AppViewModel> AppsWithKey(string appKey) =>
        Outputs.SelectMany(d => d.Apps).Where(a => string.Equals(a.Key, appKey, StringComparison.OrdinalIgnoreCase)).ToList();

    private static AppVolumeResult Result(AppViewModel app) => new(app.Name, app.Volume, app.IsMuted, app.IsLocked);

    /// <summary>La salida predeterminada: lo que muestra el mini mezclador de la bandeja.</summary>
    public DeviceViewModel? DefaultOutput
    {
        get => _defaultOutput;
        private set
        {
            if (Set(ref _defaultOutput, value))
            {
                OnPropertyChanged(nameof(HasDefaultOutput));
            }
        }
    }

    public bool HasDefaultOutput => _defaultOutput is not null;

    /// <summary>Texto del icono de la bandeja.</summary>
    public string TrayToolTip
    {
        get
        {
            var text = _defaultOutput is { } device
                ? $"SoundControl · {device.Name}: {(device.IsMuted ? "silenciado" : device.VolumeText + "%")}"
                : "SoundControl";
            return RulesEnabled ? text : text + Environment.NewLine + "Reglas en pausa";
        }
    }

    private string? _shortcutStatus;
    private bool _offerShortcut;

    /// <summary>Mostrar el aviso para crear el acceso directo en el menú Inicio (como hace un instalador).</summary>
    public bool OfferStartMenuShortcut
    {
        get => _offerShortcut;
        private set => Set(ref _offerShortcut, value);
    }

    /// <summary>Resultado tras pulsar el aviso; mientras sea null se muestra el enlace.</summary>
    public string? StartMenuShortcutStatus
    {
        get => _shortcutStatus;
        private set
        {
            if (Set(ref _shortcutStatus, value))
            {
                OnPropertyChanged(nameof(HasStartMenuShortcutStatus));
            }
        }
    }

    public bool HasStartMenuShortcutStatus => _shortcutStatus is not null;

    public ICommand CreateStartMenuShortcutCommand => _createShortcutCommand ??= new RelayCommand(CreateStartMenuShortcut);

    private ICommand? _createShortcutCommand;

    private void CreateStartMenuShortcut()
    {
        try
        {
            StartMenuShortcut.Create(StartMenuShortcut.DefaultPath, _exePath);
            StartMenuShortcutStatus = "✓ Acceso directo creado: busca «SoundControl» en el menú Inicio.";
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or InvalidOperationException
            or System.Runtime.InteropServices.COMException)
        {
            StartMenuShortcutStatus = "No se pudo crear el acceso directo: " + ex.Message;
        }
    }

    public bool StartWithWindows
    {
        get
        {
            try
            {
                return _startup.IsEnabled;
            }
            catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or System.IO.IOException)
            {
                return false;
            }
        }
        set
        {
            try
            {
                if (value)
                {
                    _startup.Enable(_exePath);
                }
                else
                {
                    _startup.Disable();
                }

                AddEvent(new AudioEvent(DateTime.Now, AudioEventKind.Info,
                    Detail: value ? "SoundControl arrancará con Windows, directo en la bandeja." : "SoundControl ya no arrancará con Windows."));
            }
            catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or System.IO.IOException)
            {
                AddEvent(new AudioEvent(DateTime.Now, AudioEventKind.Error, Detail: "No se pudo cambiar el inicio con Windows: " + ex.Message));
            }

            OnPropertyChanged();
        }
    }

    /// <summary>El inicio con Windows vive en el registro y se puede cambiar por fuera: se relee al mostrarlo.</summary>
    public void RefreshStartWithWindows() => OnPropertyChanged(nameof(StartWithWindows));

    public void Apply(AudioSystemState state)
    {
        _lastState = state;
        Sync(Outputs, state.Outputs.ToList());
        Sync(Inputs, state.Inputs.ToList());
        OnPropertyChanged(nameof(HasVisibleDevices));
        DefaultOutput = Outputs.FirstOrDefault(d => d.IsDefault) ?? Outputs.FirstOrDefault();
        var outputInfos = state.Outputs.ToList();
        foreach (var app in Outputs.SelectMany(d => d.Apps))
        {
            app.UpdateOutputs(outputInfos);
        }
        var running = state.Outputs.SelectMany(d => d.Apps)
            .Where(a => !a.IsSystemSounds && !a.Key.StartsWith('#'))
            .GroupBy(a => a.Key, StringComparer.OrdinalIgnoreCase)
            .Select(g => new AppChoice(g.Key, g.First().DisplayName))
            .OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        if (!running.SequenceEqual(RunningApps))
        {
            RunningApps = running;
            foreach (var profile in Profiles)
            {
                profile.SetRunningApps(running);
            }
        }
        OnPropertyChanged(nameof(TrayToolTip));

        var apps = state.Devices.SelectMany(d => d.Apps).Where(a => !a.IsSystemSounds).Select(a => a.Key).Distinct().Count();
        Summary = $"{Outputs.Count} de salida · {Inputs.Count} de entrada · {apps} apps con audio";
    }

    /// <summary>Vuelve a aplicar el último estado, para recoger lo que se ignoró mientras el usuario movía un control.</summary>
    public void Reapply() => Apply(_lastState);

    public void ApplyPeaks(IReadOnlyDictionary<string, float> peaks)
    {
        foreach (var device in Outputs.Concat(Inputs))
        {
            device.Peak = Scale(peaks.GetValueOrDefault(device.Id));
            foreach (var app in device.Apps)
            {
                app.Peak = Scale(app.SessionIds.Select(id => peaks.GetValueOrDefault(id)).DefaultIfEmpty(0).Max());
            }
        }
    }

    public void AddEvent(AudioEvent audioEvent)
    {
        Events.Insert(0, new EventItemViewModel(audioEvent));
        if (Events.Count > MaxEvents)
        {
            Events.RemoveAt(Events.Count - 1);
        }

        UpdateHasVisibleEvents();
    }

    private void RefreshEventsView()
    {
        EventsView.Refresh();
        UpdateHasVisibleEvents();
    }

    private void UpdateHasVisibleEvents()
    {
        HasVisibleEvents = !EventsView.IsEmpty;
        OnPropertyChanged(nameof(NoEventsMessage));
    }

    private void RefreshSettings()
    {
        var settings = _rules.Settings;
        var pinned = new[] { (Pinned: settings.PinnedOutput, Flow: AudioFlow.Output, Text: "Salida predeterminada fija"), (Pinned: settings.PinnedInput, Flow: AudioFlow.Input, Text: "Micrófono predeterminado fijo") }
            .Where(p => p.Pinned is not null)
            .Select(p => new SavedRuleViewModel(p.Pinned!.DisplayName, "Dispositivo", p.Text, () => _rules.SetPinned(p.Flow, null)));
        var saved = pinned.Concat(settings.Apps
            .Select(a => new SavedRuleViewModel(a.DisplayName, "App", Capitalize(a.Rule.Describe()), () => _rules.RemoveApp(a.AppKey)))
            .Concat(settings.Devices
                .Select(d => new SavedRuleViewModel(d.DisplayName, "Dispositivo", Capitalize(d.Rule.Describe()), () => _rules.RemoveDevice(d.DeviceId)))))
            .ToList();

        SavedRules.Clear();
        foreach (var rule in saved)
        {
            SavedRules.Add(rule);
        }

        OnPropertyChanged(nameof(HasSavedRules));
        OnPropertyChanged(nameof(RulesEnabled));
        OnPropertyChanged(nameof(KeepWindowsDuckingOff));
        OnPropertyChanged(nameof(DuckingStatus));
        OnPropertyChanged(nameof(FollowHeadphones));
        OnPropertyChanged(nameof(ThemeSystem));
        OnPropertyChanged(nameof(ThemeDark));
        OnPropertyChanged(nameof(ThemeLight));
        OnPropertyChanged(nameof(ActiveProfileName));
        OnPropertyChanged(nameof(HotkeyToggleRules));
        OnPropertyChanged(nameof(HotkeyForegroundUp));
        OnPropertyChanged(nameof(HotkeyForegroundDown));
        OnPropertyChanged(nameof(HotkeyForegroundMute));
        OnPropertyChanged(nameof(HotkeyNextOutput));

        var profiles = _rules.Profiles;
        var activeId = _rules.ActiveProfile?.Id;
        CollectionSync.Sync(Profiles, profiles, p => p.Id, vm => vm.Id, p =>
            {
                var vm = new ProfileViewModel(_rules, p.Id);
                vm.SetRunningApps(RunningApps);
                return vm;
            },
            (vm, p) => vm.Update(p, p.Id == activeId, profiles.Count > 1));
        OnPropertyChanged(nameof(TrayToolTip));
    }

    private void Sync(ObservableCollection<DeviceViewModel> target, IReadOnlyList<DeviceInfo> devices) =>
        CollectionSync.Sync(target, devices, d => d.Id, vm => vm.Id, d => new DeviceViewModel(_engine, _rules, _defaults, _routing, d.Id), (vm, d) => vm.Update(d));

    // La raíz cuadrada hace visibles los sonidos suaves en la barra.
    private static double Scale(float peak) => Math.Sqrt(Math.Clamp(peak, 0f, 1f));

    private static string Capitalize(string text) => text.Length == 0 ? text : char.ToUpper(text[0]) + text[1..];
}

/// <summary>Glifos de Segoe Fluent Icons / Segoe MDL2 Assets.</summary>
public static class Glyphs
{
    public const string Speaker = "";
    public const string Headphones = "";
    public const string Microphone = "";
    public const string System = "";
    public const string App = "";

    private static readonly string[] HeadphoneWords = ["auricular", "headphone", "headset", "audífono", "audifono", "cascos", "earbud", "buds"];

    public static string ForDevice(DeviceInfo device)
    {
        if (device.Flow == AudioFlow.Input)
        {
            return Microphone;
        }

        return device.IsHeadphones || HeadphoneWords.Any(w => device.Name.Contains(w, StringComparison.CurrentCultureIgnoreCase))
            ? Headphones
            : Speaker;
    }
}
