namespace SoundControl.Core.Config;

/// <summary>App que, al empezar a sonar, activa un perfil.</summary>
public sealed record AppTrigger(string AppKey, string DisplayName);

/// <summary>
/// Un perfil guarda un juego completo de reglas: candados y topes por app y por dispositivo, y el
/// dispositivo fijado. Activarlo reemplaza las reglas actuales por las suyas.
/// </summary>
public sealed record ProfileSettings(string Id, string Name)
{
    public IReadOnlyList<AppRuleSettings> Apps { get; init; } = [];

    public IReadOnlyList<DeviceRuleSettings> Devices { get; init; } = [];

    public PinnedDevice? PinnedOutput { get; init; }

    public PinnedDevice? PinnedInput { get; init; }

    public IReadOnlyList<AppRouteSettings> Routes { get; init; } = [];

    /// <summary>Atajo global que activa el perfil.</summary>
    public string? Hotkey { get; init; }

    /// <summary>Apps que activan el perfil al abrirse; al cerrarse, se vuelve al perfil anterior.</summary>
    public IReadOnlyList<AppTrigger> TriggerApps { get; init; } = [];

    [System.Text.Json.Serialization.JsonIgnore]
    public int RuleCount => Apps.Count + Devices.Count + Routes.Count + (PinnedOutput is null ? 0 : 1) + (PinnedInput is null ? 0 : 1);
}

/// <summary>Atajos para una app concreta.</summary>
public sealed record AppHotkeys(string AppKey, string DisplayName, string? VolumeUp = null, string? VolumeDown = null, string? Mute = null)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsEmpty => VolumeUp is null && VolumeDown is null && Mute is null;
}

/// <summary>Atajos generales.</summary>
public sealed record GlobalHotkeys
{
    public string? ToggleRules { get; init; }

    public string? ForegroundVolumeUp { get; init; }

    public string? ForegroundVolumeDown { get; init; }

    public string? ForegroundMute { get; init; }

    public string? NextOutput { get; init; }
}

/// <summary>Operaciones sobre los perfiles. Las reglas en uso son las de la raíz de la configuración;
/// el perfil activo guarda una copia que se actualiza al guardar y al cambiar de perfil.</summary>
public static class ProfileOperations
{
    public const string DefaultProfileName = "Normal";

    /// <summary>Con la configuración de antes de los perfiles: crea "Normal" con las reglas actuales.</summary>
    public static SoundControlSettings EnsureProfiles(this SoundControlSettings settings)
    {
        if (settings.Profiles.Count == 0)
        {
            var normal = Capture(new ProfileSettings(NewId(), DefaultProfileName), settings);
            return settings with { Profiles = [normal], ActiveProfileId = normal.Id };
        }

        return settings.ActiveProfile is null ? settings with { ActiveProfileId = settings.Profiles[0].Id } : settings;
    }

    /// <summary>Copia las reglas en uso al perfil activo.</summary>
    public static SoundControlSettings CaptureActive(this SoundControlSettings settings) =>
        settings.ActiveProfile is { } active ? settings.ReplaceProfile(Capture(active, settings)) : settings;

    public static SoundControlSettings ActivateProfile(this SoundControlSettings settings, string profileId)
    {
        var captured = settings.CaptureActive();
        if (captured.FindProfile(profileId) is not { } target)
        {
            return captured;
        }

        return captured with
        {
            ActiveProfileId = target.Id,
            Apps = target.Apps,
            Devices = target.Devices,
            PinnedOutput = target.PinnedOutput,
            PinnedInput = target.PinnedInput,
            Routes = target.Routes,
        };
    }

    /// <summary>Crea un perfil nuevo copiando las reglas en uso. No lo activa.</summary>
    public static SoundControlSettings AddProfile(this SoundControlSettings settings, string name, out string profileId)
    {
        var captured = settings.CaptureActive();
        var profile = Capture(new ProfileSettings(NewId(), CleanName(name, captured)), captured);
        profileId = profile.Id;
        return captured with { Profiles = [.. captured.Profiles, profile] };
    }

    public static SoundControlSettings RenameProfile(this SoundControlSettings settings, string profileId, string name) =>
        settings.UpdateProfile(profileId, p => string.IsNullOrWhiteSpace(name) ? p : p with { Name = name.Trim() });

    /// <summary>Borra un perfil. El último no se puede borrar; si se borra el activo, se activa otro.</summary>
    public static SoundControlSettings RemoveProfile(this SoundControlSettings settings, string profileId)
    {
        if (settings.Profiles.Count <= 1 || settings.FindProfile(profileId) is null)
        {
            return settings;
        }

        var next = settings;
        if (string.Equals(settings.ActiveProfileId, profileId, StringComparison.Ordinal))
        {
            next = settings.ActivateProfile(settings.Profiles.First(p => p.Id != profileId).Id);
        }

        return next with { Profiles = next.Profiles.Where(p => p.Id != profileId).ToList() };
    }

    public static SoundControlSettings UpdateProfile(this SoundControlSettings settings, string profileId, Func<ProfileSettings, ProfileSettings> change) =>
        settings.FindProfile(profileId) is { } profile ? settings.ReplaceProfile(change(profile)) : settings;

    public static SoundControlSettings WithProfileHotkey(this SoundControlSettings settings, string profileId, string? hotkey)
    {
        var normalized = Hotkey.Normalize(hotkey);
        return settings.ClearHotkey(normalized).UpdateProfile(profileId, p => p with { Hotkey = normalized });
    }

    public static SoundControlSettings WithGlobalHotkeys(this SoundControlSettings settings, Func<GlobalHotkeys, string?, GlobalHotkeys> change, string? hotkey)
    {
        var normalized = Hotkey.Normalize(hotkey);
        var cleared = settings.ClearHotkey(normalized);
        return cleared with { Hotkeys = change(cleared.Hotkeys, normalized) };
    }

    /// <summary>Guarda o quita (si quedan vacíos) los atajos de una app.</summary>
    public static SoundControlSettings WithAppHotkeys(this SoundControlSettings settings, string appKey, string displayName, Func<AppHotkeys, AppHotkeys> change, string? assignedHotkey)
    {
        var cleared = settings.ClearHotkey(Hotkey.Normalize(assignedHotkey));
        var current = cleared.AppHotkeys.FirstOrDefault(a => SameKey(a.AppKey, appKey)) ?? new AppHotkeys(appKey, displayName);
        var changed = change(current with { DisplayName = displayName });
        var updated = changed with
        {
            VolumeUp = Hotkey.Normalize(changed.VolumeUp),
            VolumeDown = Hotkey.Normalize(changed.VolumeDown),
            Mute = Hotkey.Normalize(changed.Mute),
        };
        var others = cleared.AppHotkeys.Where(a => !SameKey(a.AppKey, appKey));
        return cleared with { AppHotkeys = updated.IsEmpty ? others.ToList() : [.. others, updated] };
    }

    /// <summary>Un atajo hace una sola cosa: al asignarlo se quita de donde estuviera.</summary>
    public static SoundControlSettings ClearHotkey(this SoundControlSettings settings, string? hotkey)
    {
        if (hotkey is null)
        {
            return settings;
        }

        string? Keep(string? existing) => Hotkey.SameHotkey(existing, hotkey) ? null : existing;

        var global = settings.Hotkeys;
        return settings with
        {
            Profiles = settings.Profiles.Select(p => p with { Hotkey = Keep(p.Hotkey) }).ToList(),
            Hotkeys = global with
            {
                ToggleRules = Keep(global.ToggleRules),
                ForegroundVolumeUp = Keep(global.ForegroundVolumeUp),
                ForegroundVolumeDown = Keep(global.ForegroundVolumeDown),
                ForegroundMute = Keep(global.ForegroundMute),
                NextOutput = Keep(global.NextOutput),
            },
            AppHotkeys = settings.AppHotkeys
                .Select(a => a with { VolumeUp = Keep(a.VolumeUp), VolumeDown = Keep(a.VolumeDown), Mute = Keep(a.Mute) })
                .Where(a => !a.IsEmpty)
                .ToList(),
        };
    }

    public static ProfileSettings? FindProfile(this SoundControlSettings settings, string? profileId) =>
        settings.Profiles.FirstOrDefault(p => string.Equals(p.Id, profileId, StringComparison.Ordinal));

    private static SoundControlSettings ReplaceProfile(this SoundControlSettings settings, ProfileSettings profile) =>
        settings with { Profiles = settings.Profiles.Select(p => p.Id == profile.Id ? profile : p).ToList() };

    private static ProfileSettings Capture(ProfileSettings profile, SoundControlSettings settings) => profile with
    {
        Apps = settings.Apps,
        Devices = settings.Devices,
        PinnedOutput = settings.PinnedOutput,
        PinnedInput = settings.PinnedInput,
        Routes = settings.Routes,
    };

    private static string CleanName(string name, SoundControlSettings settings)
    {
        var baseName = string.IsNullOrWhiteSpace(name) ? "Perfil" : name.Trim();
        var candidate = baseName;
        for (var i = 2; settings.Profiles.Any(p => string.Equals(p.Name, candidate, StringComparison.CurrentCultureIgnoreCase)); i++)
        {
            candidate = $"{baseName} {i}";
        }

        return candidate;
    }

    private static bool SameKey(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static string NewId() => Guid.NewGuid().ToString("N")[..12];
}
