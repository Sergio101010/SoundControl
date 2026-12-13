namespace SoundControl.Core.Rules;

/// <summary>
/// Evita pelear sin fin con una app que insiste en cambiar su volumen. Si un mismo control necesita
/// muchas restauraciones seguidas, pasa a restaurarse como mucho una vez por intervalo, hasta que
/// la app se calme.
/// </summary>
public sealed class RestoreThrottle(
    int burstCount = 5,
    TimeSpan? burstWindow = null,
    TimeSpan? throttledInterval = null,
    TimeSpan? calmAfter = null)
{
    private readonly TimeSpan _burstWindow = burstWindow ?? TimeSpan.FromSeconds(2);
    private readonly TimeSpan _interval = throttledInterval ?? TimeSpan.FromSeconds(1);
    private readonly TimeSpan _calmAfter = calmAfter ?? TimeSpan.FromSeconds(10);
    private readonly Dictionary<string, State> _states = new(StringComparer.Ordinal);

    /// <summary>Cuánto esperar antes de restaurar; cero si se puede restaurar ya.</summary>
    public TimeSpan GetDelay(string key, DateTime now)
    {
        if (!_states.TryGetValue(key, out var state))
        {
            return TimeSpan.Zero;
        }

        if (state.Throttled && now - state.Last > _calmAfter)
        {
            state.Throttled = false;
            state.Recent.Clear();
        }

        if (!state.Throttled)
        {
            return TimeSpan.Zero;
        }

        var since = now - state.Last;
        return since >= _interval ? TimeSpan.Zero : _interval - since;
    }

    /// <summary>Anota una restauración. Devuelve true si con ella el control pasa a modo limitado.</summary>
    public bool RecordRestore(string key, DateTime now)
    {
        if (!_states.TryGetValue(key, out var state))
        {
            state = new State();
            _states[key] = state;
        }

        state.Last = now;
        state.Recent.Enqueue(now);
        while (state.Recent.Count > 0 && now - state.Recent.Peek() > _burstWindow)
        {
            state.Recent.Dequeue();
        }

        if (!state.Throttled && state.Recent.Count >= burstCount)
        {
            state.Throttled = true;
            return true;
        }

        return false;
    }

    public void Forget(string key) => _states.Remove(key);

    private sealed class State
    {
        public Queue<DateTime> Recent { get; } = new();

        public DateTime Last { get; set; }

        public bool Throttled { get; set; }
    }
}
