namespace SoundControl.Core.Rules;

/// <summary>
/// Regla de volumen de una app o un dispositivo. Volúmenes de 0 a 1.
/// </summary>
/// <param name="LockedVolume">Volumen fijo: cualquier otro valor se corrige.</param>
/// <param name="MaxVolume">Tope: lo que pase de aquí se baja.</param>
/// <param name="KeepUnmuted">Si se silencia, se quita el silencio.</param>
public sealed record VolumeRule(float? LockedVolume = null, float? MaxVolume = null, bool KeepUnmuted = false)
{
    public bool IsEmpty => LockedVolume is null && MaxVolume is null && !KeepUnmuted;
}

/// <summary>Lo que hay que cambiar para cumplir una regla.</summary>
public readonly record struct Correction(float? Volume, bool Unmute);

public static class RuleEvaluator
{
    public const float Epsilon = 0.0005f;

    /// <summary>Devuelve la corrección necesaria, o null si el estado actual ya cumple la regla.</summary>
    public static Correction? Evaluate(VolumeRule? rule, float volume, bool muted)
    {
        if (rule is null || rule.IsEmpty)
        {
            return null;
        }

        var target = volume;
        if (rule.LockedVolume is { } locked)
        {
            target = locked;
        }

        if (rule.MaxVolume is { } max && target > max)
        {
            target = max;
        }

        float? volumeFix = Math.Abs(target - volume) > Epsilon ? Math.Clamp(target, 0f, 1f) : null;
        var unmute = rule.KeepUnmuted && muted;

        return volumeFix is null && !unmute ? null : new Correction(volumeFix, unmute);
    }
}
