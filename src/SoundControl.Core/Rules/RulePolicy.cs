using SoundControl.Core.Config;

namespace SoundControl.Core.Rules;

/// <summary>Foto inmutable de las reglas activas, lista para consultarse desde el hilo de audio.</summary>
public sealed class RulePolicy
{
    private readonly Dictionary<string, VolumeRule> _apps;
    private readonly Dictionary<string, VolumeRule> _devices;

    public RulePolicy(IEnumerable<KeyValuePair<string, VolumeRule>> apps, IEnumerable<KeyValuePair<string, VolumeRule>> devices)
    {
        _apps = new Dictionary<string, VolumeRule>(apps, StringComparer.OrdinalIgnoreCase);
        _devices = new Dictionary<string, VolumeRule>(devices, StringComparer.OrdinalIgnoreCase);
    }

    public static RulePolicy Empty { get; } = new([], []);

    public int Count => _apps.Count + _devices.Count;

    public static RulePolicy From(SoundControlSettings settings) => new(
        settings.Apps.Where(a => !a.Rule.IsEmpty).Select(a => KeyValuePair.Create(a.AppKey, a.Rule.Normalized().ToVolumeRule())),
        settings.Devices.Where(d => !d.Rule.IsEmpty).Select(d => KeyValuePair.Create(d.DeviceId, d.Rule.Normalized().ToVolumeRule())));

    public VolumeRule? ForApp(string appKey) => _apps.GetValueOrDefault(appKey);

    public VolumeRule? ForDevice(string deviceId) => _devices.GetValueOrDefault(deviceId);
}
