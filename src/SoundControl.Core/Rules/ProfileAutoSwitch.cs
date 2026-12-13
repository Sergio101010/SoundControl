namespace SoundControl.Core.Rules;

using SoundControl.Core.Config;

/// <summary>
/// Activa un perfil cuando empieza a sonar una de sus apps (abrir Fortnite activa "Juego") y, cuando
/// esa app se cierra, vuelve al perfil que había antes. Si cambias de perfil a mano, se olvida la vuelta.
/// </summary>
public sealed class ProfileAutoSwitch
{
    private readonly HashSet<string> _running = new(StringComparer.OrdinalIgnoreCase);
    private AutoActivation? _auto;

    /// <summary>El usuario eligió un perfil: ya no hay que volver a ningún otro.</summary>
    public void Reset() => _auto = null;

    /// <summary>Devuelve el id del perfil a activar, o null si no hay que cambiar.</summary>
    public string? Update(IEnumerable<string> runningAppKeys, IReadOnlyList<ProfileSettings> profiles, string? activeProfileId)
    {
        var current = new HashSet<string>(runningAppKeys, StringComparer.OrdinalIgnoreCase);
        var started = current.Where(k => !_running.Contains(k)).ToList();
        _running.Clear();
        _running.UnionWith(current);

        foreach (var key in started)
        {
            var profile = profiles.FirstOrDefault(p => p.TriggerApps.Any(t => string.Equals(t.AppKey, key, StringComparison.OrdinalIgnoreCase)));
            if (profile is null)
            {
                continue;
            }

            if (string.Equals(profile.Id, activeProfileId, StringComparison.Ordinal))
            {
                return null;
            }

            _auto = new AutoActivation(profile.Id, key, activeProfileId);
            return profile.Id;
        }

        if (_auto is { } auto && !current.Contains(auto.AppKey))
        {
            _auto = null;
            if (string.Equals(activeProfileId, auto.ProfileId, StringComparison.Ordinal)
                && profiles.Any(p => string.Equals(p.Id, auto.PreviousProfileId, StringComparison.Ordinal)))
            {
                return auto.PreviousProfileId;
            }
        }

        return null;
    }

    private sealed record AutoActivation(string ProfileId, string AppKey, string? PreviousProfileId);
}
