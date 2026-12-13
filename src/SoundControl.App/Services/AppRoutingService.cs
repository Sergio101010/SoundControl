using System.Windows.Threading;
using SoundControl.Core.Audio;

namespace SoundControl.App.Services;

/// <summary>
/// Mantiene la salida elegida para cada app. Windows la recuerda por su cuenta, pero se revisa cada vez
/// que una app abre audio: por si algo la cambió, o porque cambiaste de perfil.
/// </summary>
public sealed class AppRoutingService
{
    private static readonly TimeSpan RequestCooldown = TimeSpan.FromSeconds(3);
    private const int MaxAttempts = 3;

    private readonly Dictionary<string, int> _attempts = new(StringComparer.OrdinalIgnoreCase);

    private readonly AudioEngine _engine;
    private readonly RulesService _rules;
    private readonly Dictionary<string, (string? DeviceId, DateTime At)> _lastRequests = new(StringComparer.OrdinalIgnoreCase);
    private readonly DispatcherTimer _retry;
    private AudioSystemState _state = AudioSystemState.Empty;

    public AppRoutingService(AudioEngine engine, RulesService rules)
    {
        _engine = engine;
        _rules = rules;
        _retry = new DispatcherTimer(DispatcherPriority.Background) { Interval = RequestCooldown };
        _retry.Tick += (_, _) =>
        {
            _retry.Stop();
            Enforce();
        };
        _engine.StateChanged += (_, state) =>
        {
            _state = state;
            Enforce();
        };
        _rules.Changed += (_, _) =>
        {
            _attempts.Clear();
            Enforce();
        };
    }

    public bool IsSupported => _engine.AppRoutingSupported;

    /// <summary>El usuario eligió la salida de una app desde SoundControl: se guarda y se aplica ya.</summary>
    public void Choose(string appKey, string appName, DeviceInfo? device)
    {
        // Se marca antes de guardar: guardar avisa a Enforce, que si no pediría lo mismo otra vez como "regla".
        _lastRequests[appKey] = (device?.Id, DateTime.UtcNow);
        _rules.SetRoute(appKey, appName, device?.Id, device?.Name);
        _engine.SetAppOutput(appKey, device?.Id);
    }

    private void Enforce()
    {
        if (!_engine.AppRoutingSupported || !_rules.RulesEnabled)
        {
            return;
        }

        var outputs = _state.Outputs.ToList();
        var apps = outputs.SelectMany(d => d.Apps).Where(a => !a.IsSystemSounds).GroupBy(a => a.Key, StringComparer.OrdinalIgnoreCase);
        var now = DateTime.UtcNow;
        var waiting = false;

        foreach (var app in apps)
        {
            var (manage, desired) = _rules.DesiredRoute(app.Key);
            if (!manage)
            {
                continue;
            }

            // Si la salida elegida no está conectada, Windows usa la predeterminada: no hay nada que hacer.
            if (desired is not null && !outputs.Any(d => SameId(d.Id, desired)))
            {
                continue;
            }

            var sessions = app.SelectMany(a => a.Sessions).ToList();
            if (sessions.All(s => SameId(s.RoutedOutputId, desired)))
            {
                _attempts.Remove(app.Key);
                continue;
            }

            if (_lastRequests.TryGetValue(app.Key, out var last) && SameId(last.DeviceId, desired) && now - last.At < RequestCooldown)
            {
                waiting = true;
                continue;
            }

            // Si Windows no lo acepta tras varios intentos, se deja de insistir hasta que cambien las reglas.
            var attempts = _attempts.GetValueOrDefault(app.Key) + 1;
            if (attempts > MaxAttempts)
            {
                continue;
            }

            _attempts[app.Key] = attempts;
            _lastRequests[app.Key] = (desired, now);
            _engine.SetAppOutput(app.Key, desired, byRule: true);
        }

        if (waiting && !_retry.IsEnabled)
        {
            _retry.Start();
        }
    }

    private static bool SameId(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
