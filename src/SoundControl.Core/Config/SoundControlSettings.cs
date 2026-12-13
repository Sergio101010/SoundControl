using SoundControl.Core.Audio;
using System.Text.Json.Serialization;
using SoundControl.Core.Rules;

namespace SoundControl.Core.Config;

/// <summary>Regla tal como la ve el usuario: volúmenes en porcentaje entero (0 a 100).</summary>
public sealed record RuleSettings(int? LockedVolume = null, int? MaxVolume = null, bool KeepUnmuted = false)
{
    public static RuleSettings None { get; } = new();

    [JsonIgnore]
    public bool IsEmpty => LockedVolume is null && MaxVolume is null && !KeepUnmuted;

    public RuleSettings Normalized() => this with
    {
        LockedVolume = LockedVolume is { } locked ? Math.Clamp(locked, 0, 100) : null,
        MaxVolume = MaxVolume is { } max ? Math.Clamp(max, 0, 100) : null,
    };

    public VolumeRule ToVolumeRule() => new(LockedVolume / 100f, MaxVolume / 100f, KeepUnmuted);

    /// <summary>Resumen corto, por ejemplo "fijo en 80% · máx. 90% · no se silencia".</summary>
    public string Describe()
    {
        var parts = new List<string>(3);
        if (LockedVolume is { } locked)
        {
            parts.Add($"fijo en {locked}%");
        }

        if (MaxVolume is { } max)
        {
            parts.Add($"máx. {max}%");
        }

        if (KeepUnmuted)
        {
            parts.Add("no se silencia");
        }

        return string.Join(" · ", parts);
    }
}

public sealed record AppRuleSettings(string AppKey, string DisplayName, int? LockedVolume, int? MaxVolume, bool KeepUnmuted)
{
    [JsonIgnore]
    public RuleSettings Rule => new(LockedVolume, MaxVolume, KeepUnmuted);

    public static AppRuleSettings Create(string appKey, string displayName, RuleSettings rule) =>
        new(appKey.ToLowerInvariant(), displayName, rule.LockedVolume, rule.MaxVolume, rule.KeepUnmuted);
}

public sealed record DeviceRuleSettings(string DeviceId, string DisplayName, int? LockedVolume, int? MaxVolume, bool KeepUnmuted)
{
    [JsonIgnore]
    public RuleSettings Rule => new(LockedVolume, MaxVolume, KeepUnmuted);

    public static DeviceRuleSettings Create(string deviceId, string displayName, RuleSettings rule) =>
        new(deviceId, displayName, rule.LockedVolume, rule.MaxVolume, rule.KeepUnmuted);
}

/// <summary>Colores de la ventana.</summary>
[System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter<AppTheme>))]
public enum AppTheme
{
    System,
    Dark,
    Light,
}

/// <summary>Una app enviada a una salida concreta.</summary>
public sealed record AppRouteSettings(string AppKey, string DisplayName, string DeviceId, string DeviceName);

/// <summary>Un dispositivo fijado como predeterminado.</summary>
public sealed record PinnedDevice(string DeviceId, string DisplayName);

/// <summary>Todo lo que se guarda en config.json.</summary>
public sealed record SoundControlSettings
{
    public int Version { get; init; } = 1;

    /// <summary>Con false, las reglas se guardan pero no se aplican.</summary>
    public bool RulesEnabled { get; init; } = true;

    /// <summary>Mantener en "No hacer nada" la atenuación de comunicaciones de Windows.</summary>
    public bool KeepWindowsDuckingOff { get; init; } = true;

    /// <summary>Valor que tenía Windows antes de que SoundControl lo cambiara, para devolverlo.</summary>
    public int? PreviousDuckingPreference { get; init; }

    /// <summary>Ya se avisó que cerrar la ventana deja la app en la bandeja.</summary>
    public bool TrayHintShown { get; init; }

    /// <summary>Salida que SoundControl mantiene como predeterminada mientras esté conectada.</summary>
    public PinnedDevice? PinnedOutput { get; init; }

    /// <summary>Entrada (micrófono) que SoundControl mantiene como predeterminada.</summary>
    public PinnedDevice? PinnedInput { get; init; }

    /// <summary>Al conectar audífonos, pasar el sonido a ellos; al desconectarlos, volver a la salida fijada.</summary>
    public bool FollowHeadphones { get; init; }

    /// <summary>Colores de la ventana: como Windows, oscuro o claro.</summary>
    public AppTheme Theme { get; init; }

    /// <summary>Perfiles guardados. Las reglas en uso (Apps, Devices y fijados) son las del perfil activo.</summary>
    public IReadOnlyList<ProfileSettings> Profiles { get; init; } = [];

    public string? ActiveProfileId { get; init; }

    [JsonIgnore]
    public ProfileSettings? ActiveProfile => Profiles.FirstOrDefault(p => string.Equals(p.Id, ActiveProfileId, StringComparison.Ordinal));

    public GlobalHotkeys Hotkeys { get; init; } = new();

    public IReadOnlyList<AppHotkeys> AppHotkeys { get; init; } = [];

    public IReadOnlyList<AppRuleSettings> Apps { get; init; } = [];

    public IReadOnlyList<DeviceRuleSettings> Devices { get; init; } = [];

    /// <summary>Por qué salida suena cada app (las que no están, usan la predeterminada).</summary>
    public IReadOnlyList<AppRouteSettings> Routes { get; init; } = [];

    /// <summary>
    /// Apps cuya salida ha cambiado SoundControl alguna vez. Windows recuerda la elección por su cuenta:
    /// si una de estas apps no tiene ruta en las reglas actuales, se devuelve a la predeterminada.
    /// </summary>
    public IReadOnlyList<string> ManagedRouteApps { get; init; } = [];

    public AppRouteSettings? RouteFor(string appKey) =>
        Routes.FirstOrDefault(r => string.Equals(r.AppKey, appKey, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Qué hacer con la salida de una app: <c>Manage</c> false si SoundControl nunca la tocó (se deja como esté);
    /// si no, <c>DeviceId</c> es la salida que debe tener (null = la predeterminada).
    /// </summary>
    public (bool Manage, string? DeviceId) DesiredRoute(string appKey) =>
        RouteFor(appKey) is { } route ? (true, (string?)route.DeviceId)
        : ManagedRouteApps.Contains(appKey, StringComparer.OrdinalIgnoreCase) ? (true, null)
        : (false, null);

    /// <summary>Envía una app a una salida, o (con null) la devuelve a la predeterminada.</summary>
    public SoundControlSettings WithRoute(string appKey, string displayName, string? deviceId, string? deviceName)
    {
        var others = Routes.Where(r => !string.Equals(r.AppKey, appKey, StringComparison.OrdinalIgnoreCase));
        var managed = ManagedRouteApps.Contains(appKey, StringComparer.OrdinalIgnoreCase)
            ? ManagedRouteApps
            : [.. ManagedRouteApps, appKey.ToLowerInvariant()];
        return this with
        {
            Routes = deviceId is null
                ? others.ToList()
                : others.Append(new AppRouteSettings(appKey, displayName, deviceId, deviceName ?? deviceId))
                    .OrderBy(r => r.DisplayName, StringComparer.CurrentCultureIgnoreCase).ToList(),
            ManagedRouteApps = managed,
        };
    }

    public PinnedDevice? PinnedFor(AudioFlow flow) => flow == AudioFlow.Output ? PinnedOutput : PinnedInput;

    public SoundControlSettings WithPinned(AudioFlow flow, PinnedDevice? pinned) =>
        flow == AudioFlow.Output ? this with { PinnedOutput = pinned } : this with { PinnedInput = pinned };

    public RuleSettings? ForApp(string appKey) =>
        Apps.FirstOrDefault(a => string.Equals(a.AppKey, appKey, StringComparison.OrdinalIgnoreCase))?.Rule;

    public RuleSettings? ForDevice(string deviceId) =>
        Devices.FirstOrDefault(d => string.Equals(d.DeviceId, deviceId, StringComparison.OrdinalIgnoreCase))?.Rule;

    /// <summary>Guarda o quita (si queda vacía) la regla de una app.</summary>
    public SoundControlSettings WithApp(string appKey, string displayName, RuleSettings rule)
    {
        var others = Apps.Where(a => !string.Equals(a.AppKey, appKey, StringComparison.OrdinalIgnoreCase));
        var normalized = rule.Normalized();
        return this with
        {
            Apps = normalized.IsEmpty
                ? others.ToList()
                : others.Append(AppRuleSettings.Create(appKey, displayName, normalized)).OrderBy(a => a.DisplayName, StringComparer.CurrentCultureIgnoreCase).ToList(),
        };
    }

    public SoundControlSettings WithDevice(string deviceId, string displayName, RuleSettings rule)
    {
        var others = Devices.Where(d => !string.Equals(d.DeviceId, deviceId, StringComparison.OrdinalIgnoreCase));
        var normalized = rule.Normalized();
        return this with
        {
            Devices = normalized.IsEmpty
                ? others.ToList()
                : others.Append(DeviceRuleSettings.Create(deviceId, displayName, normalized)).OrderBy(d => d.DisplayName, StringComparer.CurrentCultureIgnoreCase).ToList(),
        };
    }
}
