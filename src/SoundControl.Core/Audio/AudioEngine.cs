using System.Runtime.InteropServices;
using SoundControl.Core.Interop;
using SoundControl.Core.Rules;

namespace SoundControl.Core.Audio;

/// <summary>
/// Motor de audio: sigue en tiempo real todos los dispositivos de salida y entrada, su volumen general
/// y las sesiones de cada app, y permite cambiarlos.
/// </summary>
/// <remarks>
/// Todo el trabajo COM ocurre en un hilo MTA propio. Los eventos públicos se entregan en el
/// <see cref="SynchronizationContext"/> recibido (el hilo de la interfaz), o en el hilo de audio si es null.
/// </remarks>
public sealed class AudioEngine : IDisposable
{
    /// <summary>
    /// Marca que SoundControl pone en cada cambio que hace. Windows la devuelve en el aviso del cambio,
    /// así se distinguen los cambios propios de los externos.
    /// </summary>
    public static readonly Guid OwnChangeContext = new("6F1C4A52-5B0E-4D8E-9A8C-3C1D2B7E9F10");

    /// <summary>Marca de los cambios que hace SoundControl para cumplir una regla.</summary>
    public static readonly Guid RuleChangeContext = new("0B8E2D7A-41C6-4F55-9E3B-8A2C6D1F4E77");

    private const float VolumeEpsilon = 0.0005f;
    private const int PeakIntervalMs = 50;
    private const int CleanupIntervalMs = 5000;

    private readonly SynchronizationContext? _eventContext;
    private readonly AudioThread _thread;
    private readonly Dictionary<string, EndpointDevice> _devices = new(StringComparer.OrdinalIgnoreCase);

    private IMMDeviceEnumerator? _enumerator;
    private DeviceNotificationClient? _deviceNotifications;
    private DefaultDevices _defaults = new(null, null, null, null);
    private AppRouting? _routing;
    private readonly Dictionary<string, (ChangeSource Source, DateTime Until)> _pendingDefaults = new(StringComparer.OrdinalIgnoreCase);
    private bool _publishScheduled;
    private Timer? _peakTimer;
    private Timer? _cleanupTimer;
    private int _peakSamplePending;
    private volatile bool _peaksEnabled;
    private bool _started;
    private bool _disposed;

    private volatile RulePolicy _policy = RulePolicy.Empty;
    private volatile bool _rulesEnabled = true;
    private readonly RestoreThrottle _throttle = new();
    private readonly HashSet<string> _pendingRechecks = new(StringComparer.Ordinal);

    public AudioEngine(SynchronizationContext? eventContext)
    {
        _eventContext = eventContext;
        _thread = new AudioThread(ex => RaiseError(ex.Message));
    }

    /// <summary>Último estado publicado. Se actualiza justo antes de <see cref="StateChanged"/>.</summary>
    public AudioSystemState State { get; private set; } = AudioSystemState.Empty;

    /// <summary>Cada cosa que pasa: cambios de volumen, apps que abren o cierran audio, dispositivos.</summary>
    public event EventHandler<AudioEvent>? EventRaised;

    /// <summary>El estado completo cambió (volúmenes, sesiones o dispositivos).</summary>
    public event EventHandler<AudioSystemState>? StateChanged;

    /// <summary>Niveles de pico (0 a 1) por id de dispositivo y por id de sesión. Solo con medidores activos.</summary>
    public event EventHandler<IReadOnlyDictionary<string, float>>? PeaksUpdated;

    /// <summary>Activa la lectura de niveles. Conviene apagarla con la ventana oculta para no gastar recursos.</summary>
    public bool PeakMetersEnabled
    {
        get => _peaksEnabled;
        set
        {
            _peaksEnabled = value;
            _peakTimer?.Change(value ? 0 : Timeout.Infinite, value ? PeakIntervalMs : Timeout.Infinite);
        }
    }

    /// <summary>
    /// Con false, las reglas no se aplican (quedan guardadas). Al volver a true se aplican de inmediato.
    /// </summary>
    public bool RulesEnabled
    {
        get => _rulesEnabled;
        set
        {
            _rulesEnabled = value;
            if (value)
            {
                _thread.Post(EnforceAll);
            }
        }
    }

    /// <summary>Reemplaza las reglas y las aplica de inmediato a todo lo que está sonando.</summary>
    public void SetRules(RulePolicy policy)
    {
        _policy = policy;
        _thread.Post(EnforceAll);
    }

    public void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_started)
        {
            return;
        }

        _started = true;
        _thread.Post(Initialize);
        _peakTimer = new Timer(_ => QueuePeakSample(), null, _peaksEnabled ? 0 : Timeout.Infinite, _peaksEnabled ? PeakIntervalMs : Timeout.Infinite);
        _cleanupTimer = new Timer(_ => _thread.Post(RemoveSessionsOfExitedProcesses), null, CleanupIntervalMs, CleanupIntervalMs);
    }

    /// <summary>
    /// Hace de <paramref name="deviceId"/> el dispositivo predeterminado de su tipo, para todo uso:
    /// normal, multimedia y comunicaciones. <paramref name="byRule"/> marca el aviso como hecho por una regla.
    /// </summary>
    public void SetDefaultDevice(string deviceId, bool byRule = false) =>
        _thread.Post(() => ApplyDefaultDevice(deviceId, byRule ? ChangeSource.Rule : ChangeSource.SoundControl));

    /// <summary>La salida por app está disponible en este Windows. Se sabe después de Start.</summary>
    public bool AppRoutingSupported { get; private set; }

    public string? AppRoutingUnsupportedReason { get; private set; }

    /// <summary>
    /// Manda una app a una salida concreta (null: la predeterminada de Windows). Windows lo recuerda;
    /// el audio que ya sonaba puede seguir por la salida anterior hasta que la app lo reabra.
    /// </summary>
    public void SetAppOutput(string appKey, string? deviceId, bool byRule = false) =>
        _thread.Post(() => ApplyAppOutput(appKey, deviceId, byRule ? ChangeSource.Rule : ChangeSource.SoundControl));

    public void SetDeviceVolume(string deviceId, float volume) => _thread.Post(() =>
    {
        if (_devices.TryGetValue(deviceId, out var device))
        {
            var context = OwnChangeContext;
            device.EndpointVolume.SetMasterVolumeLevelScalar(Clamp(volume), ref context);
        }
    });

    public void SetDeviceMute(string deviceId, bool muted) => _thread.Post(() =>
    {
        if (_devices.TryGetValue(deviceId, out var device))
        {
            var context = OwnChangeContext;
            device.EndpointVolume.SetMute(muted, ref context);
        }
    });

    public void SetSessionVolume(string sessionId, float volume) => _thread.Post(() =>
    {
        if (FindSession(sessionId) is { } session)
        {
            SetVolume(session, volume);
        }
    });

    public void SetSessionMute(string sessionId, bool muted) => _thread.Post(() =>
    {
        if (FindSession(sessionId) is { } session)
        {
            SetMute(session, muted);
        }
    });

    /// <summary>Cambia todas las sesiones de una app en un dispositivo.</summary>
    public void SetAppVolume(string deviceId, string appKey, float volume) => _thread.Post(() =>
    {
        foreach (var session in AppSessions(deviceId, appKey))
        {
            SetVolume(session, volume);
        }
    });

    public void SetAppMute(string deviceId, string appKey, bool muted) => _thread.Post(() =>
    {
        foreach (var session in AppSessions(deviceId, appKey))
        {
            SetMute(session, muted);
        }
    });

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _peakTimer?.Dispose();
        _cleanupTimer?.Dispose();

        using var done = new ManualResetEventSlim();
        _thread.Post(() =>
        {
            try
            {
                Shutdown();
            }
            finally
            {
                done.Set();
            }
        });
        done.Wait(TimeSpan.FromSeconds(3));
        _thread.Dispose();
    }

    // --- Entradas desde los callbacks COM (cualquier hilo) ---

    internal void QueueDevicesChanged() => _thread.Post(() => ReconcileDevices(raiseEvents: true));

    internal void QueueDefaultsChanged() => _thread.Post(() =>
    {
        UpdateDefaults(raiseEvents: true);
        SchedulePublish();
    });

    internal void QueueDeviceVolume(string deviceId, float volume, bool muted, Guid context) =>
        _thread.Post(() => HandleDeviceVolume(deviceId, volume, muted, context));

    internal void QueueSessionCreated(string deviceId, IAudioSessionControl control) => _thread.Post(() =>
    {
        if (_devices.TryGetValue(deviceId, out var device))
        {
            TryAddSession(device, control, raiseEvents: true);
        }
    });

    internal void QueueSessionVolume(string deviceId, string sessionId, float volume, bool muted, Guid context) =>
        _thread.Post(() => HandleSessionVolume(deviceId, sessionId, volume, muted, context));

    internal void QueueSessionState(string deviceId, string sessionId, AudioSessionState state) =>
        _thread.Post(() => HandleSessionState(deviceId, sessionId, state));

    internal void QueueSessionDisconnected(string deviceId, string sessionId, AudioSessionDisconnectReason reason) =>
        _thread.Post(() =>
        {
            if (TryGetSession(deviceId, sessionId, out var device, out var session))
            {
                RemoveSession(device, session, DescribeDisconnect(reason));
            }
        });

    internal void QueueSessionDisplayName(string deviceId, string sessionId, string displayName) => _thread.Post(() =>
    {
        if (TryGetSession(deviceId, sessionId, out _, out var session))
        {
            var resolved = NativeMethods.ResolveIndirectString(displayName);
            session.DisplayName = AppNaming.GetDisplayName(session.IsSystemSounds, resolved, null, session.ExeName, session.ProcessId);
            SchedulePublish();
        }
    });

    // --- Trabajo en el hilo de audio ---

    private void Initialize()
    {
        _routing = AppRouting.Create();
        AppRoutingSupported = _routing.IsSupported;
        AppRoutingUnsupportedReason = _routing.UnsupportedReason;
        _enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
        _deviceNotifications = new DeviceNotificationClient(this);
        _defaults = QueryDefaults();
        ReconcileDevices(raiseEvents: false);
        _enumerator.RegisterEndpointNotificationCallback(_deviceNotifications);
    }

    private void Shutdown()
    {
        if (_enumerator is not null && _deviceNotifications is not null)
        {
            EndpointDevice.TryIgnore(() => _enumerator.UnregisterEndpointNotificationCallback(_deviceNotifications));
        }

        foreach (var device in _devices.Values)
        {
            device.Detach();
        }

        _devices.Clear();
        _deviceNotifications = null;
        _enumerator = null;
        _routing?.Dispose();
        _routing = null;
    }

    // --- Salida por app ---

    private string? ReadRoute(int processId)
    {
        if (_routing is not { IsSupported: true })
        {
            return null;
        }

        try
        {
            return _routing.GetOutput(processId);
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException)
        {
            return null;
        }
    }

    private void ApplyAppOutput(string appKey, string? deviceId, ChangeSource source)
    {
        if (_routing is not { IsSupported: true })
        {
            return;
        }

        var sessions = _devices.Values
            .Where(d => d.Flow == AudioFlow.Output)
            .SelectMany(d => d.Sessions.Values)
            .Where(s => string.Equals(s.AppKey, appKey, StringComparison.OrdinalIgnoreCase) && !s.IsSystemSounds)
            .ToList();
        if (sessions.Count == 0)
        {
            return;
        }

        var appName = sessions[0].DisplayName;
        string? targetName = null;
        if (deviceId is not null)
        {
            if (!_devices.TryGetValue(deviceId, out var target) || target.Flow != AudioFlow.Output)
            {
                return;
            }

            targetName = target.Name;
        }

        try
        {
            // Windows recuerda la elección por app; basta con un proceso, pero se aplica a todos por si acaso.
            foreach (var processId in sessions.Select(s => s.ProcessId).Distinct())
            {
                _routing.SetOutput(processId, deviceId);
            }
        }
        catch (COMException ex)
        {
            Raise(new AudioEvent(DateTime.Now, AudioEventKind.Error, AppName: appName,
                Detail: $"No se pudo cambiar la salida de {appName}: {ex.Message}"));
            return;
        }
        catch (Exception ex) when (ex is InvalidCastException or InvalidOperationException or ArgumentException)
        {
            _routing.Disable("La salida por app dejó de responder: " + ex.Message);
            AppRoutingSupported = false;
            AppRoutingUnsupportedReason = _routing.UnsupportedReason;
            Raise(new AudioEvent(DateTime.Now, AudioEventKind.Error, Detail: AppRoutingUnsupportedReason));
            SchedulePublish();
            return;
        }

        foreach (var session in sessions)
        {
            session.RoutedOutputId = deviceId;
        }

        Raise(new AudioEvent(DateTime.Now, AudioEventKind.AppOutputChanged, targetName, appName, Source: source,
            Detail: targetName ?? "la predeterminada de Windows"));
        SchedulePublish();
    }

    private void ReconcileDevices(bool raiseEvents)
    {
        if (_enumerator is null)
        {
            return;
        }

        var present = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (dataFlow, flow) in new[] { (EDataFlow.Render, AudioFlow.Output), (EDataFlow.Capture, AudioFlow.Input) })
        {
            _enumerator.EnumAudioEndpoints(dataFlow, DeviceState.Active, out var collection);
            collection.GetCount(out var count);
            for (uint i = 0; i < count; i++)
            {
                collection.Item(i, out var device);
                device.GetId(out var id);
                present.Add(id);
                if (_devices.ContainsKey(id))
                {
                    continue;
                }

                if (TryOpenDevice(id, device, flow) is { } endpoint)
                {
                    _devices[id] = endpoint;
                    if (raiseEvents)
                    {
                        Raise(new AudioEvent(DateTime.Now, AudioEventKind.DeviceAdded, DeviceName: endpoint.Name));
                    }

                    EnforceDevice(endpoint);
                }
            }
        }

        foreach (var id in _devices.Keys.Where(id => !present.Contains(id)).ToList())
        {
            var endpoint = _devices[id];
            endpoint.Detach();
            _devices.Remove(id);
            if (raiseEvents)
            {
                Raise(new AudioEvent(DateTime.Now, AudioEventKind.DeviceRemoved, DeviceName: endpoint.Name));
            }
        }

        UpdateDefaults(raiseEvents);
        SchedulePublish();
    }

    private EndpointDevice? TryOpenDevice(string id, IMMDevice device, AudioFlow flow)
    {
        EndpointDevice? endpoint = null;
        try
        {
            device.OpenPropertyStore(CoreAudioIds.StgmRead, out var properties);
            var name = NativeMethods.ReadStringProperty(properties, CoreAudioIds.DeviceFriendlyName) ?? "Dispositivo sin nombre";

            var endpointVolume = (IAudioEndpointVolume)Activate(device, CoreAudioIds.IAudioEndpointVolume);
            var meter = TryActivate(device, CoreAudioIds.IAudioMeterInformation) as IAudioMeterInformation;
            var sessionManager = TryActivate(device, CoreAudioIds.IAudioSessionManager2) as IAudioSessionManager2;

            endpoint = new EndpointDevice(id, name, flow, device, endpointVolume, meter, sessionManager);
            if (NativeMethods.ReadUInt32Property(properties, CoreAudioIds.EndpointFormFactor) is { } formFactor
                && Enum.IsDefined((DeviceFormFactor)formFactor))
            {
                endpoint.FormFactor = (DeviceFormFactor)formFactor;
            }
            endpointVolume.GetMasterVolumeLevelScalar(out var volume);
            endpointVolume.GetMute(out var muted);
            endpoint.Volume = volume;
            endpoint.Muted = muted;

            endpoint.VolumeCallback = new EndpointVolumeCallback(this, id);
            endpointVolume.RegisterControlChangeNotify(endpoint.VolumeCallback);

            if (sessionManager is not null)
            {
                // Windows exige pedir el enumerador antes de registrarse para avisos de sesiones nuevas.
                sessionManager.GetSessionEnumerator(out var sessions);
                endpoint.SessionNotification = new SessionNotificationClient(this, id);
                sessionManager.RegisterSessionNotification(endpoint.SessionNotification);

                sessions.GetCount(out var sessionCount);
                for (var i = 0; i < sessionCount; i++)
                {
                    sessions.GetSession(i, out var control);
                    TryAddSession(endpoint, control, raiseEvents: false);
                }
            }

            return endpoint;
        }
        catch (Exception ex)
        {
            endpoint?.Detach();
            RaiseError($"No se pudo abrir el dispositivo de audio {id}: {ex.Message}");
            return null;
        }
    }

    private void TryAddSession(EndpointDevice device, IAudioSessionControl control, bool raiseEvents)
    {
        try
        {
            var control2 = (IAudioSessionControl2)control;
            control2.GetSessionInstanceIdentifier(out var sessionId);
            if (device.Sessions.ContainsKey(sessionId))
            {
                return;
            }

            control2.GetState(out var state);
            if (state == AudioSessionState.Expired)
            {
                return;
            }

            var isSystemSounds = control2.IsSystemSoundsSession() == 0;
            if (isSystemSounds && device.Flow == AudioFlow.Input)
            {
                // Windows crea esta sesión también en los micrófonos, pero ahí no hace nada.
                return;
            }

            var processId = control2.GetProcessId(out var rawProcessId) >= 0 ? (int)rawProcessId : 0;
            if (!isSystemSounds && processId > 0 && !ProcessInfo.IsRunning(processId))
            {
                return;
            }

            var process = isSystemSounds ? ProcessDetails.Empty : ProcessInfo.Resolve(processId);
            control2.GetDisplayName(out var rawName);
            control2.GetIconPath(out var iconPath);

            var simpleVolume = (ISimpleAudioVolume)control2;
            simpleVolume.GetMasterVolume(out var volume);
            simpleVolume.GetMute(out var muted);

            var session = new SessionEntry
            {
                Id = sessionId,
                Control = control2,
                SimpleVolume = simpleVolume,
                Meter = control2 as IAudioMeterInformation,
                ProcessId = processId,
                AppKey = AppNaming.GetAppKey(isSystemSounds, process.ExeName, processId),
                ExeName = process.ExeName,
                ExePath = process.ExePath,
                DisplayName = AppNaming.GetDisplayName(
                    isSystemSounds, NativeMethods.ResolveIndirectString(rawName), process.Description, process.ExeName, processId),
                IconPath = string.IsNullOrWhiteSpace(iconPath) ? null : iconPath,
                IsSystemSounds = isSystemSounds,
                Volume = volume,
                Muted = muted,
                Activity = state == AudioSessionState.Active ? SessionActivity.Active : SessionActivity.Inactive,
                RoutedOutputId = device.Flow == AudioFlow.Output && !isSystemSounds ? ReadRoute(processId) : null,
            };

            session.Events = new SessionEventsClient(this, device.Id, sessionId);
            control2.RegisterAudioSessionNotification(session.Events);
            device.Sessions[sessionId] = session;

            if (raiseEvents)
            {
                Raise(new AudioEvent(DateTime.Now, AudioEventKind.SessionAdded, device.Name, session.DisplayName));
            }

            // La app acaba de abrir su audio: si tiene regla se aplica ya (Windows le pone el volumen que recuerda).
            EnforceSession(device, session);
            SchedulePublish();
        }
        catch (Exception ex)
        {
            RaiseError($"No se pudo leer una sesión de audio en {device.Name}: {ex.Message}");
        }
    }

    private void RemoveSession(EndpointDevice device, SessionEntry session, string reason)
    {
        session.Detach();
        _throttle.Forget(SessionThrottleKey(session.Id));
        if (device.Sessions.Remove(session.Id))
        {
            Raise(new AudioEvent(DateTime.Now, AudioEventKind.SessionRemoved, device.Name, session.DisplayName, Detail: reason));
            SchedulePublish();
        }
    }

    private void RemoveSessionsOfExitedProcesses()
    {
        foreach (var device in _devices.Values)
        {
            var exited = device.Sessions.Values
                .Where(s => !s.IsSystemSounds && s.ProcessId > 0 && !ProcessInfo.IsRunning(s.ProcessId))
                .ToList();
            foreach (var session in exited)
            {
                RemoveSession(device, session, "el proceso terminó");
            }
        }
    }

    private void HandleDeviceVolume(string deviceId, float volume, bool muted, Guid context)
    {
        if (!_devices.TryGetValue(deviceId, out var device))
        {
            return;
        }

        var source = SourceOf(context);
        if (Math.Abs(volume - device.Volume) > VolumeEpsilon)
        {
            Raise(new AudioEvent(DateTime.Now, AudioEventKind.DeviceVolumeChanged, device.Name, null, device.Volume, volume, source));
            device.Volume = volume;
        }

        if (muted != device.Muted)
        {
            Raise(new AudioEvent(DateTime.Now, AudioEventKind.DeviceMuteChanged, device.Name, null, device.Muted ? 1 : 0, muted ? 1 : 0, source));
            device.Muted = muted;
        }

        EnforceDevice(device);
        SchedulePublish();
    }

    private void HandleSessionVolume(string deviceId, string sessionId, float volume, bool muted, Guid context)
    {
        if (!TryGetSession(deviceId, sessionId, out var device, out var session))
        {
            return;
        }

        var source = SourceOf(context);
        if (Math.Abs(volume - session.Volume) > VolumeEpsilon)
        {
            Raise(new AudioEvent(DateTime.Now, AudioEventKind.SessionVolumeChanged, device.Name, session.DisplayName, session.Volume, volume, source));
            session.Volume = volume;
        }

        if (muted != session.Muted)
        {
            Raise(new AudioEvent(DateTime.Now, AudioEventKind.SessionMuteChanged, device.Name, session.DisplayName, session.Muted ? 1 : 0, muted ? 1 : 0, source));
            session.Muted = muted;
        }

        EnforceSession(device, session);
        SchedulePublish();
    }

    private void HandleSessionState(string deviceId, string sessionId, AudioSessionState state)
    {
        if (!TryGetSession(deviceId, sessionId, out var device, out var session))
        {
            return;
        }

        if (state == AudioSessionState.Expired)
        {
            RemoveSession(device, session, "la app liberó el audio");
            return;
        }

        var activity = state == AudioSessionState.Active ? SessionActivity.Active : SessionActivity.Inactive;
        if (activity != session.Activity)
        {
            session.Activity = activity;
            Raise(new AudioEvent(DateTime.Now, AudioEventKind.SessionStateChanged, device.Name, session.DisplayName,
                Detail: activity == SessionActivity.Active ? "empezó a sonar" : "dejó de sonar"));
            SchedulePublish();
        }
    }

    // --- Reglas ---

    private void EnforceAll()
    {
        foreach (var device in _devices.Values.ToList())
        {
            EnforceDevice(device);
            foreach (var session in device.Sessions.Values.ToList())
            {
                EnforceSession(device, session);
            }
        }
    }

    private void EnforceDevice(EndpointDevice device)
    {
        if (!_rulesEnabled)
        {
            return;
        }

        var correction = RuleEvaluator.Evaluate(_policy.ForDevice(device.Id), device.Volume, device.Muted);
        if (correction is not { } fix
            || !PassThrottle(DeviceThrottleKey(device.Id), device.Name, null, () =>
            {
                if (_devices.TryGetValue(device.Id, out var current))
                {
                    EnforceDevice(current);
                }
            }))
        {
            return;
        }

        var context = RuleChangeContext;
        EndpointDevice.TryIgnore(() =>
        {
            if (fix.Volume is { } volume)
            {
                device.EndpointVolume.SetMasterVolumeLevelScalar(volume, ref context);
            }

            if (fix.Unmute)
            {
                device.EndpointVolume.SetMute(false, ref context);
            }
        });
    }

    private void EnforceSession(EndpointDevice device, SessionEntry session)
    {
        if (!_rulesEnabled)
        {
            return;
        }

        var correction = RuleEvaluator.Evaluate(_policy.ForApp(session.AppKey), session.Volume, session.Muted);
        if (correction is not { } fix
            || !PassThrottle(SessionThrottleKey(session.Id), device.Name, session.DisplayName, () =>
            {
                if (TryGetSession(device.Id, session.Id, out var currentDevice, out var currentSession))
                {
                    EnforceSession(currentDevice, currentSession);
                }
            }))
        {
            return;
        }

        var context = RuleChangeContext;
        EndpointDevice.TryIgnore(() =>
        {
            if (fix.Volume is { } volume)
            {
                session.SimpleVolume.SetMasterVolume(volume, ref context);
            }

            if (fix.Unmute)
            {
                session.SimpleVolume.SetMute(false, ref context);
            }
        });
    }

    /// <summary>
    /// Decide si se puede restaurar ya. Si una app insiste demasiado, programa una revisión más tarde
    /// en lugar de entrar en un bucle, y avisa una vez.
    /// </summary>
    private bool PassThrottle(string key, string deviceName, string? appName, Action recheck)
    {
        var now = DateTime.UtcNow;
        var delay = _throttle.GetDelay(key, now);
        if (delay > TimeSpan.Zero)
        {
            if (_pendingRechecks.Add(key))
            {
                _ = Task.Delay(delay).ContinueWith(_ => _thread.Post(() =>
                {
                    _pendingRechecks.Remove(key);
                    recheck();
                }), TaskScheduler.Default);
            }

            return false;
        }

        if (_throttle.RecordRestore(key, now))
        {
            Raise(new AudioEvent(DateTime.Now, AudioEventKind.Warning, deviceName, appName,
                Detail: "cambia su volumen una y otra vez; SoundControl lo seguirá restaurando una vez por segundo"));
        }

        return true;
    }

    private void UpdateDefaults(bool raiseEvents)
    {
        var next = QueryDefaults();
        if (raiseEvents)
        {
            RaiseDefaultChanges(_defaults.Output, next.Output, _defaults.OutputCommunications, next.OutputCommunications, "salida");
            RaiseDefaultChanges(_defaults.Input, next.Input, _defaults.InputCommunications, next.InputCommunications, "entrada");
        }

        _defaults = next;
    }

    // Si el predeterminado normal y el de comunicaciones pasan juntos al mismo dispositivo, es un solo aviso.
    private void RaiseDefaultChanges(string? previous, string? next, string? previousComms, string? nextComms, string flowName)
    {
        var changed = next is not null && !SameId(previous, next);
        var commsChanged = nextComms is not null && !SameId(previousComms, nextComms);
        if (changed && commsChanged && SameId(next, nextComms))
        {
            RaiseDefaultChange(next!, $"{flowName} (también para comunicaciones)");
            return;
        }

        if (changed)
        {
            RaiseDefaultChange(next!, flowName);
        }

        if (commsChanged)
        {
            RaiseDefaultChange(nextComms!, $"{flowName} para comunicaciones");
        }
    }

    private void RaiseDefaultChange(string deviceId, string role)
    {
        if (!_devices.TryGetValue(deviceId, out var device))
        {
            return;
        }

        var source = _pendingDefaults.TryGetValue(deviceId, out var pending) && pending.Until > DateTime.UtcNow
            ? pending.Source
            : ChangeSource.External;
        Raise(new AudioEvent(DateTime.Now, AudioEventKind.DefaultDeviceChanged, device.Name, Source: source, Detail: role));
    }

    private void ApplyDefaultDevice(string deviceId, ChangeSource source)
    {
        if (!_devices.TryGetValue(deviceId, out var device))
        {
            return;
        }

        _pendingDefaults[deviceId] = (source, DateTime.UtcNow.AddSeconds(3));
        try
        {
            var policy = (IPolicyConfig)new PolicyConfigComObject();
            try
            {
                foreach (var role in new[] { ERole.Console, ERole.Multimedia, ERole.Communications })
                {
                    var hr = policy.SetDefaultEndpoint(deviceId, role);
                    if (hr != 0)
                    {
                        Marshal.ThrowExceptionForHR(hr);
                    }
                }
            }
            finally
            {
                Marshal.ReleaseComObject(policy);
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or UnauthorizedAccessException)
        {
            _pendingDefaults.Remove(deviceId);
            Raise(new AudioEvent(DateTime.Now, AudioEventKind.Error, device.Name,
                Detail: "No se pudo cambiar el dispositivo predeterminado: " + ex.Message));
        }
    }

    private DefaultDevices QueryDefaults() => new(
        GetDefaultId(EDataFlow.Render, ERole.Multimedia),
        GetDefaultId(EDataFlow.Render, ERole.Communications),
        GetDefaultId(EDataFlow.Capture, ERole.Multimedia),
        GetDefaultId(EDataFlow.Capture, ERole.Communications));

    private string? GetDefaultId(EDataFlow flow, ERole role)
    {
        if (_enumerator is null || _enumerator.GetDefaultAudioEndpoint(flow, role, out var device) != 0 || device is null)
        {
            return null;
        }

        device.GetId(out var id);
        return id;
    }

    private void QueuePeakSample()
    {
        if (!_peaksEnabled || Interlocked.Exchange(ref _peakSamplePending, 1) == 1)
        {
            return;
        }

        _thread.Post(() =>
        {
            Interlocked.Exchange(ref _peakSamplePending, 0);
            var levels = new Dictionary<string, float>(StringComparer.Ordinal);
            foreach (var device in _devices.Values)
            {
                if (device.Meter is not null && device.Meter.GetPeakValue(out var devicePeak) == 0)
                {
                    levels[device.Id] = devicePeak;
                }

                foreach (var session in device.Sessions.Values)
                {
                    if (session.Meter is not null && session.Meter.GetPeakValue(out var sessionPeak) == 0)
                    {
                        levels[session.Id] = sessionPeak;
                    }
                }
            }

            PostToSubscribers(() => PeaksUpdated?.Invoke(this, levels));
        });
    }

    private void SchedulePublish()
    {
        if (_publishScheduled)
        {
            return;
        }

        // Se publica una sola vez al final de la tanda de trabajo pendiente.
        _publishScheduled = true;
        _thread.Post(() =>
        {
            _publishScheduled = false;
            var state = BuildState();
            PostToSubscribers(() =>
            {
                State = state;
                StateChanged?.Invoke(this, state);
            });
        });
    }

    private AudioSystemState BuildState()
    {
        var devices = _devices.Values
            .Select(device =>
            {
                var sessions = device.Sessions.Values.Select(s => s.ToInfo(device.Id)).ToList();
                var isOutput = device.Flow == AudioFlow.Output;
                return new DeviceInfo(
                    device.Id,
                    device.Name,
                    device.Flow,
                    IsDefault: SameId(device.Id, isOutput ? _defaults.Output : _defaults.Input),
                    IsDefaultCommunications: SameId(device.Id, isOutput ? _defaults.OutputCommunications : _defaults.InputCommunications),
                    device.Volume,
                    device.Muted,
                    sessions,
                    AppGrouping.Group(device.Id, sessions),
                    device.FormFactor);
            })
            .OrderBy(d => d.Flow)
            .ThenByDescending(d => d.IsDefault)
            .ThenByDescending(d => d.IsDefaultCommunications)
            .ThenBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        return new AudioSystemState(devices);
    }

    private void SetVolume(SessionEntry session, float volume)
    {
        var context = OwnChangeContext;
        session.SimpleVolume.SetMasterVolume(Clamp(volume), ref context);
    }

    private void SetMute(SessionEntry session, bool muted)
    {
        var context = OwnChangeContext;
        session.SimpleVolume.SetMute(muted, ref context);
    }

    private IEnumerable<SessionEntry> AppSessions(string deviceId, string appKey) =>
        _devices.TryGetValue(deviceId, out var device)
            ? device.Sessions.Values.Where(s => string.Equals(s.AppKey, appKey, StringComparison.OrdinalIgnoreCase)).ToList()
            : [];

    private SessionEntry? FindSession(string sessionId)
    {
        foreach (var device in _devices.Values)
        {
            if (device.Sessions.TryGetValue(sessionId, out var session))
            {
                return session;
            }
        }

        return null;
    }

    private bool TryGetSession(string deviceId, string sessionId, out EndpointDevice device, out SessionEntry session)
    {
        if (_devices.TryGetValue(deviceId, out device!) && device.Sessions.TryGetValue(sessionId, out session!))
        {
            return true;
        }

        session = null!;
        return false;
    }

    private void Raise(AudioEvent audioEvent) => PostToSubscribers(() => EventRaised?.Invoke(this, audioEvent));

    private void RaiseError(string message) => Raise(new AudioEvent(DateTime.Now, AudioEventKind.Error, Detail: message));

    private void PostToSubscribers(Action action)
    {
        if (_eventContext is null)
        {
            action();
        }
        else
        {
            _eventContext.Post(_ => action(), null);
        }
    }

    private static object Activate(IMMDevice device, Guid iid)
    {
        device.Activate(ref iid, CoreAudioIds.ClsCtxAll, IntPtr.Zero, out var instance);
        return instance;
    }

    private static object? TryActivate(IMMDevice device, Guid iid)
    {
        try
        {
            return Activate(device, iid);
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidCastException)
        {
            return null;
        }
    }

    private static ChangeSource SourceOf(Guid context) =>
        context == OwnChangeContext ? ChangeSource.SoundControl
        : context == RuleChangeContext ? ChangeSource.Rule
        : ChangeSource.External;

    private static string SessionThrottleKey(string sessionId) => "s:" + sessionId;

    private static string DeviceThrottleKey(string deviceId) => "d:" + deviceId;

    private static bool SameId(string? id, string? other) => string.Equals(id, other, StringComparison.OrdinalIgnoreCase);

    private static float Clamp(float volume) => Math.Clamp(volume, 0f, 1f);

    private static string DescribeDisconnect(AudioSessionDisconnectReason reason) => reason switch
    {
        AudioSessionDisconnectReason.DeviceRemoval => "se desconectó el dispositivo",
        AudioSessionDisconnectReason.ServerShutdown => "se detuvo el servicio de audio de Windows",
        AudioSessionDisconnectReason.FormatChanged => "cambió el formato del dispositivo",
        AudioSessionDisconnectReason.SessionLogoff => "se cerró la sesión de Windows",
        AudioSessionDisconnectReason.SessionDisconnected => "se desconectó la sesión remota",
        AudioSessionDisconnectReason.ExclusiveModeOverride => "otra app tomó el dispositivo en modo exclusivo",
        _ => "desconectada",
    };

    private sealed record DefaultDevices(string? Output, string? OutputCommunications, string? Input, string? InputCommunications);
}
