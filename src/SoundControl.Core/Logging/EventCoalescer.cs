using SoundControl.Core.Audio;

namespace SoundControl.Core.Logging;

/// <summary>
/// Junta en una sola línea los cambios de volumen seguidos sobre lo mismo: arrastrar un control o un
/// desvanecimiento del juego generan decenas de avisos, y en el registro basta con "80% → 2%".
/// </summary>
/// <remarks>
/// Se agrupan los cambios de volumen (no de silencio) del mismo dispositivo o app, con el mismo origen,
/// separados por menos de <c>window</c>. Si el resultado final queda igual al inicial, se descarta.
/// </remarks>
public sealed class EventCoalescer(TimeSpan window)
{
    private AudioEvent? _pending;
    private DateTime _lastAt;

    public static EventCoalescer Default() => new(TimeSpan.FromMilliseconds(1200));

    /// <summary>Recibe un evento y devuelve los que ya están listos para mostrarse, en orden.</summary>
    public IReadOnlyList<AudioEvent> Push(AudioEvent audioEvent)
    {
        if (IsMergeable(audioEvent)
            && _pending is not null
            && SameTarget(_pending, audioEvent)
            && audioEvent.Timestamp - _lastAt <= window)
        {
            _pending = _pending with { NewValue = audioEvent.NewValue };
            _lastAt = audioEvent.Timestamp;
            return [];
        }

        var ready = new List<AudioEvent>(2);
        AddPending(ready);

        if (IsMergeable(audioEvent))
        {
            _pending = audioEvent;
            _lastAt = audioEvent.Timestamp;
        }
        else
        {
            ready.Add(audioEvent);
        }

        return ready;
    }

    /// <summary>Entrega el grupo pendiente si ya pasó la ventana sin cambios nuevos.</summary>
    public IReadOnlyList<AudioEvent> Flush(DateTime now)
    {
        if (_pending is null || now - _lastAt <= window)
        {
            return [];
        }

        var ready = new List<AudioEvent>(1);
        AddPending(ready);
        return ready;
    }

    /// <summary>Entrega lo pendiente sin esperar, por ejemplo al cerrar la app.</summary>
    public IReadOnlyList<AudioEvent> FlushAll()
    {
        var ready = new List<AudioEvent>(1);
        AddPending(ready);
        return ready;
    }

    private void AddPending(List<AudioEvent> ready)
    {
        if (_pending is null)
        {
            return;
        }

        if (_pending.OldValue is not { } oldValue
            || _pending.NewValue is not { } newValue
            || AudioEvent.Percent(oldValue) != AudioEvent.Percent(newValue))
        {
            ready.Add(_pending);
        }

        _pending = null;
    }

    private static bool IsMergeable(AudioEvent audioEvent) =>
        audioEvent.Kind is AudioEventKind.DeviceVolumeChanged or AudioEventKind.SessionVolumeChanged;

    private static bool SameTarget(AudioEvent a, AudioEvent b) =>
        a.Kind == b.Kind
        && a.Source == b.Source
        && a.DeviceName == b.DeviceName
        && a.AppName == b.AppName;
}
