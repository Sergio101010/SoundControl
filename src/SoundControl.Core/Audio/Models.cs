namespace SoundControl.Core.Audio;

public enum AudioFlow
{
    Output,
    Input,
}

public enum SessionActivity
{
    Inactive,
    Active,
}

/// <summary>Una sesión de audio: un flujo de una app sobre un dispositivo. Una app puede tener varias.</summary>
public sealed record SessionInfo(
    string Id,
    string DeviceId,
    int ProcessId,
    string AppKey,
    string ExeName,
    string? ExePath,
    string DisplayName,
    string? IconPath,
    bool IsSystemSounds,
    float Volume,
    bool IsMuted,
    SessionActivity Activity,
    string? RoutedOutputId = null);

/// <summary>Las sesiones de un mismo ejecutable en un dispositivo, agrupadas como una sola app.</summary>
public sealed record AppInfo(
    string Key,
    string DeviceId,
    string DisplayName,
    string ExeName,
    string? ExePath,
    bool IsSystemSounds,
    float Volume,
    bool IsMuted,
    bool IsActive,
    IReadOnlyList<SessionInfo> Sessions)
{
    /// <summary>Salida elegida para la app en Windows; null si usa la predeterminada.</summary>
    public string? RoutedOutputId => Sessions.Select(s => s.RoutedOutputId).FirstOrDefault(id => id is not null);
}

/// <summary>Qué tipo de aparato es, según lo declara el driver (PKEY_AudioEndpoint_FormFactor).</summary>
public enum DeviceFormFactor
{
    RemoteNetworkDevice = 0,
    Speakers = 1,
    LineLevel = 2,
    Headphones = 3,
    Microphone = 4,
    Headset = 5,
    Handset = 6,
    UnknownDigitalPassthrough = 7,
    Spdif = 8,
    DigitalAudioDisplayDevice = 9,
    Unknown = 10,
}

public sealed record DeviceInfo(
    string Id,
    string Name,
    AudioFlow Flow,
    bool IsDefault,
    bool IsDefaultCommunications,
    float Volume,
    bool IsMuted,
    IReadOnlyList<SessionInfo> Sessions,
    IReadOnlyList<AppInfo> Apps,
    DeviceFormFactor FormFactor = DeviceFormFactor.Unknown)
{
    /// <summary>Audífonos o diadema: lo que sigue la opción "cambiar a los audífonos cuando se conecten".</summary>
    public bool IsHeadphones => FormFactor is DeviceFormFactor.Headphones or DeviceFormFactor.Headset;
}

/// <summary>Foto inmutable de todo el audio del PC en un instante.</summary>
public sealed record AudioSystemState(IReadOnlyList<DeviceInfo> Devices)
{
    public static AudioSystemState Empty { get; } = new([]);

    public IEnumerable<DeviceInfo> Outputs => Devices.Where(d => d.Flow == AudioFlow.Output);

    public IEnumerable<DeviceInfo> Inputs => Devices.Where(d => d.Flow == AudioFlow.Input);
}
