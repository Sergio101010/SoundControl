using System.Globalization;

namespace SoundControl.Core.Audio;

public enum AudioEventKind
{
    DeviceAdded,
    DeviceRemoved,
    DefaultDeviceChanged,
    DeviceVolumeChanged,
    DeviceMuteChanged,
    SessionAdded,
    SessionRemoved,
    SessionVolumeChanged,
    SessionMuteChanged,
    SessionStateChanged,
    Info,
    Warning,
    Error,
    AppOutputChanged,
}

/// <summary>Quién hizo un cambio de volumen o silencio.</summary>
public enum ChangeSource
{
    /// <summary>Otra app, Windows o el usuario desde otro control.</summary>
    External,

    /// <summary>SoundControl mismo, por una acción del usuario en la app.</summary>
    SoundControl,

    /// <summary>SoundControl al hacer cumplir una regla (bloqueo, límite o silencio).</summary>
    Rule,
}

/// <summary>
/// Algo que pasó en el audio del PC. En volumen, OldValue y NewValue van de 0 a 1;
/// en silencio valen 1 (silenciado) o 0.
/// </summary>
public sealed record AudioEvent(
    DateTime Timestamp,
    AudioEventKind Kind,
    string? DeviceName = null,
    string? AppName = null,
    float? OldValue = null,
    float? NewValue = null,
    ChangeSource Source = ChangeSource.External,
    string? Detail = null)
{
    public bool IsVolumeOrMuteChange => Kind is AudioEventKind.DeviceVolumeChanged or AudioEventKind.DeviceMuteChanged
        or AudioEventKind.SessionVolumeChanged or AudioEventKind.SessionMuteChanged;

    /// <summary>Cambio de volumen o silencio que no hizo SoundControl: lo que vigilan las reglas.</summary>
    public bool IsExternalChange => IsVolumeOrMuteChange && Source == ChangeSource.External;

    /// <summary>Corrección que hizo una regla.</summary>
    public bool IsRuleAction => IsVolumeOrMuteChange && Source == ChangeSource.Rule;

    public string Describe()
    {
        var device = DeviceName ?? "?";
        var app = AppName ?? "?";
        return Kind switch
        {
            AudioEventKind.DeviceAdded => $"Dispositivo conectado: {device}",
            AudioEventKind.DeviceRemoved => $"Dispositivo desconectado: {device}",
            AudioEventKind.DefaultDeviceChanged => $"Nuevo dispositivo predeterminado de {Detail ?? "audio"}: {device}",
            AudioEventKind.DeviceVolumeChanged => $"Volumen general · {device}: {Transition()}",
            AudioEventKind.DeviceMuteChanged => $"Silencio general · {device}: {MuteText()}",
            AudioEventKind.SessionAdded => $"Audio abierto · {app} en {device}",
            AudioEventKind.SessionRemoved => $"Audio cerrado · {app} en {device}" + (Detail is null ? "" : $" ({Detail})"),
            AudioEventKind.SessionVolumeChanged => $"Volumen de app · {app} en {device}: {Transition()}",
            AudioEventKind.SessionMuteChanged => $"Silencio de app · {app} en {device}: {MuteText()}",
            AudioEventKind.SessionStateChanged => $"{app} en {device}: {Detail}",
            AudioEventKind.Info => Detail ?? string.Empty,
            AudioEventKind.Warning => (AppName is null ? DeviceName is null ? "" : $"{device}: " : $"{app} en {device}: ") + Detail,
            AudioEventKind.Error => $"Error: {Detail}",
            AudioEventKind.AppOutputChanged => $"Salida de {app}: {Detail ?? device}",
            _ => Kind.ToString(),
        };
    }

    /// <summary>Cambios en los que importa quién los hizo.</summary>
    public bool HasSource => IsVolumeOrMuteChange || Kind is AudioEventKind.DefaultDeviceChanged or AudioEventKind.AppOutputChanged;

    public string SourceLabel => !HasSource ? "-" : Source switch
    {
        ChangeSource.SoundControl => "SoundControl",
        ChangeSource.Rule => "regla",
        _ => "externo",
    };

    public string ToLogLine() =>
        $"{Timestamp.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture)} | {SourceLabel,-12} | {Describe()}";

    public static string Percent(float value) =>
        ((int)Math.Round(value * 100, MidpointRounding.AwayFromZero)).ToString(CultureInfo.InvariantCulture) + "%";

    private string Transition() =>
        $"{(OldValue is { } oldValue ? Percent(oldValue) : "?")} → {(NewValue is { } newValue ? Percent(newValue) : "?")}";

    private string MuteText() => NewValue >= 0.5f ? "activado" : "desactivado";
}
