using System.Runtime.InteropServices;
using SoundControl.Core.Interop;

namespace SoundControl.Core.Audio;

// Estado interno del motor. Todo esto se usa solo desde el AudioThread.

internal sealed class EndpointDevice(
    string id,
    string name,
    AudioFlow flow,
    IMMDevice device,
    IAudioEndpointVolume endpointVolume,
    IAudioMeterInformation? meter,
    IAudioSessionManager2? sessionManager)
{
    public string Id { get; } = id;
    public string Name { get; } = name;
    public AudioFlow Flow { get; } = flow;
    public IMMDevice Device { get; } = device;
    public IAudioEndpointVolume EndpointVolume { get; } = endpointVolume;
    public IAudioMeterInformation? Meter { get; } = meter;
    public IAudioSessionManager2? SessionManager { get; } = sessionManager;

    public EndpointVolumeCallback? VolumeCallback { get; set; }
    public SessionNotificationClient? SessionNotification { get; set; }

    public float Volume { get; set; }
    public bool Muted { get; set; }
    public DeviceFormFactor FormFactor { get; set; } = DeviceFormFactor.Unknown;

    public Dictionary<string, SessionEntry> Sessions { get; } = new(StringComparer.Ordinal);

    /// <summary>Deja de recibir avisos. Los objetos COM los libera el recolector de basura.</summary>
    public void Detach()
    {
        foreach (var session in Sessions.Values)
        {
            session.Detach();
        }

        Sessions.Clear();

        if (VolumeCallback is not null)
        {
            TryIgnore(() => EndpointVolume.UnregisterControlChangeNotify(VolumeCallback));
            VolumeCallback = null;
        }

        if (SessionNotification is not null && SessionManager is not null)
        {
            TryIgnore(() => SessionManager.UnregisterSessionNotification(SessionNotification));
            SessionNotification = null;
        }
    }

    internal static void TryIgnore(Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            // El dispositivo o la sesión ya no existen.
        }
    }
}

internal sealed class SessionEntry
{
    public required string Id { get; init; }
    public required IAudioSessionControl2 Control { get; init; }
    public required ISimpleAudioVolume SimpleVolume { get; init; }
    public IAudioMeterInformation? Meter { get; init; }
    public SessionEventsClient? Events { get; set; }

    public required int ProcessId { get; init; }
    public required string AppKey { get; init; }
    public required string ExeName { get; init; }
    public string? ExePath { get; init; }
    public required string DisplayName { get; set; }
    public string? IconPath { get; set; }
    public required bool IsSystemSounds { get; init; }

    public float Volume { get; set; }
    public bool Muted { get; set; }
   public SessionActivity Activity { get; set; }

    /// <summary>Salida elegida para esta app en Windows (ruta por app); null si usa la predeterminada.</summary>
    public string? RoutedOutputId { get; set; }

    public SessionInfo ToInfo(string deviceId) => new(
        Id, deviceId, ProcessId, AppKey, ExeName, ExePath, DisplayName, IconPath, IsSystemSounds, Volume, Muted, Activity, RoutedOutputId);

    public void Detach()
    {
        if (Events is not null)
        {
            EndpointDevice.TryIgnore(() => Control.UnregisterAudioSessionNotification(Events));
            Events = null;
        }
    }
}

// Callbacks COM. Llegan en hilos de Windows que tienen bloqueos internos tomados:
// solo copian los datos y encolan el trabajo en el AudioThread, sin tocar la API de audio.

internal sealed class DeviceNotificationClient(AudioEngine engine) : IMMNotificationClient
{
    public void OnDeviceStateChanged(string deviceId, DeviceState newState) => engine.QueueDevicesChanged();

    public void OnDeviceAdded(string deviceId) => engine.QueueDevicesChanged();

    public void OnDeviceRemoved(string deviceId) => engine.QueueDevicesChanged();

    public void OnDefaultDeviceChanged(EDataFlow flow, ERole role, string? defaultDeviceId) => engine.QueueDefaultsChanged();

    public void OnPropertyValueChanged(string deviceId, PropertyKey key)
    {
    }
}

internal sealed class EndpointVolumeCallback(AudioEngine engine, string deviceId) : IAudioEndpointVolumeCallback
{
    public int OnNotify(IntPtr notifyData)
    {
        if (notifyData != IntPtr.Zero)
        {
            var data = Marshal.PtrToStructure<AudioVolumeNotificationData>(notifyData);
            engine.QueueDeviceVolume(deviceId, data.MasterVolume, data.Muted != 0, data.EventContext);
        }

        return 0;
    }
}

internal sealed class SessionNotificationClient(AudioEngine engine, string deviceId) : IAudioSessionNotification
{
    public int OnSessionCreated(IAudioSessionControl newSession)
    {
        engine.QueueSessionCreated(deviceId, newSession);
        return 0;
    }
}

internal sealed class SessionEventsClient(AudioEngine engine, string deviceId, string sessionId) : IAudioSessionEvents
{
    public int OnDisplayNameChanged(string newDisplayName, ref Guid eventContext)
    {
        engine.QueueSessionDisplayName(deviceId, sessionId, newDisplayName);
        return 0;
    }

    public int OnIconPathChanged(string newIconPath, ref Guid eventContext) => 0;

    public int OnSimpleVolumeChanged(float newVolume, bool newMute, ref Guid eventContext)
    {
        engine.QueueSessionVolume(deviceId, sessionId, newVolume, newMute, eventContext);
        return 0;
    }

    public int OnChannelVolumeChanged(uint channelCount, IntPtr newChannelVolumeArray, uint changedChannel, ref Guid eventContext) => 0;

    public int OnGroupingParamChanged(ref Guid newGroupingParam, ref Guid eventContext) => 0;

    public int OnStateChanged(AudioSessionState newState)
    {
        engine.QueueSessionState(deviceId, sessionId, newState);
        return 0;
    }

    public int OnSessionDisconnected(AudioSessionDisconnectReason disconnectReason)
    {
        engine.QueueSessionDisconnected(deviceId, sessionId, disconnectReason);
        return 0;
    }
}
