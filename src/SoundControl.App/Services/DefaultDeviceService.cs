using System.Windows.Threading;
using SoundControl.Core.Audio;
using SoundControl.Core.Config;
using SoundControl.Core.Rules;

namespace SoundControl.App.Services;

/// <summary>
/// Mantiene el dispositivo predeterminado: el fijado, o los audífonos recién conectados si así se pidió.
/// Corre en el hilo de la interfaz, con cada foto nueva del audio.
/// </summary>
public sealed class DefaultDeviceService
{
    // Tras pedir un cambio, Windows tarda un poco en avisar: no se repite el pedido antes de esto.
    private static readonly TimeSpan RequestCooldown = TimeSpan.FromSeconds(2);

    private readonly AudioEngine _engine;
    private readonly RulesService _rules;
    private readonly ChangeFeed _feed;
    private readonly Dictionary<AudioFlow, FlowState> _flows = new()
    {
        [AudioFlow.Output] = new(),
        [AudioFlow.Input] = new(),
    };

    private readonly RestoreThrottle _throttle = new();
    private readonly DispatcherTimer _retry;
    private AudioSystemState _state = AudioSystemState.Empty;

    public DefaultDeviceService(AudioEngine engine, RulesService rules, ChangeFeed feed)
    {
        _engine = engine;
        _rules = rules;
        _feed = feed;
        _retry = new DispatcherTimer(DispatcherPriority.Background);
        _retry.Tick += (_, _) =>
        {
            _retry.Stop();
            Enforce();
        };
        _engine.StateChanged += (_, state) => Apply(state);
        _rules.Changed += (_, _) => Enforce();
    }

    /// <summary>
    /// El usuario eligió un dispositivo desde SoundControl. Lo que haces en SoundControl manda:
    /// si había uno fijado, ahora queda fijado este, y gana sobre los audífonos hasta que conectes otros.
    /// </summary>
    public void Choose(DeviceInfo device)
    {
        var flow = _flows[device.Flow];
        flow.ManualChoice = device.Id;
        if (_rules.PinnedFor(device.Flow) is { } pinned && !SameId(pinned.DeviceId, device.Id))
        {
            _rules.SetPinned(device.Flow, new PinnedDevice(device.Id, device.Name));
        }

        flow.LastRequestId = device.Id;
        flow.LastRequestAt = DateTime.UtcNow;
        _engine.SetDefaultDevice(device.Id);
    }

    private void Apply(AudioSystemState state)
    {
        _state = state;
        foreach (var (flowKind, flow) in _flows)
        {
            var devices = Devices(flowKind);
            if (flow.Arrivals.Update(devices).Count > 0)
            {
                // Al conectar algo nuevo, la elección manual deja de ganar sobre "seguir a los audífonos".
                flow.ManualChoice = null;
            }

            if (flow.ManualChoice is { } manual && !devices.Any(d => SameId(d.Id, manual)))
            {
                flow.ManualChoice = null;
            }
        }

        Enforce();
    }

    private void Enforce()
    {
        if (!_rules.RulesEnabled || _state.Devices.Count == 0)
        {
            return;
        }

        foreach (var (flowKind, flow) in _flows)
        {
            var devices = Devices(flowKind);
            var follow = flowKind == AudioFlow.Output && _rules.FollowHeadphones;
            // La elección manual solo importa frente a "seguir a los audífonos"; el fijado ya se actualizó al elegir.
            var desired = follow && flow.ManualChoice is { } manual && devices.FirstOrDefault(d => SameId(d.Id, manual)) is { } chosen
                ? chosen
                : DefaultDevicePolicy.Desired(devices, _rules.PinnedFor(flowKind)?.DeviceId, follow, flow.Arrivals.Order);

            if (!DefaultDevicePolicy.NeedsChange(desired))
            {
                continue;
            }

            // Si ya se pidió esto hace nada, se espera a que Windows avise.
            var now = DateTime.UtcNow;
            if (SameId(flow.LastRequestId, desired!.Id) && now - flow.LastRequestAt < RequestCooldown)
            {
                ScheduleRetry(RequestCooldown - (now - flow.LastRequestAt));
                continue;
            }

            var key = "default:" + flowKind;
            var delay = _throttle.GetDelay(key, now);
            if (delay > TimeSpan.Zero)
            {
                ScheduleRetry(delay);
                continue;
            }

            if (_throttle.RecordRestore(key, now))
            {
                _feed.Publish(new AudioEvent(DateTime.Now, AudioEventKind.Warning, desired.Name,
                    Detail: "algo cambia el dispositivo predeterminado una y otra vez; SoundControl lo seguirá devolviendo una vez por segundo"));
            }

            flow.LastRequestId = desired.Id;
            flow.LastRequestAt = now;
            _engine.SetDefaultDevice(desired.Id, byRule: true);
        }
    }

    // Si Windows no hizo caso o algo lo volvió a cambiar sin más avisos, se revisa de nuevo.
    private void ScheduleRetry(TimeSpan delay)
    {
        _retry.Stop();
        _retry.Interval = delay + TimeSpan.FromMilliseconds(50);
        _retry.Start();
    }

    private List<DeviceInfo> Devices(AudioFlow flow) => _state.Devices.Where(d => d.Flow == flow).ToList();

    private static bool SameId(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private sealed class FlowState
    {
        public DeviceArrivals Arrivals { get; } = new();

        public string? ManualChoice { get; set; }

        public string? LastRequestId { get; set; }

        public DateTime LastRequestAt { get; set; }
    }
}
