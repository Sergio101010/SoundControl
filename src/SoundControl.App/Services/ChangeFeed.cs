using System.Windows.Threading;
using SoundControl.Core.Audio;
using SoundControl.Core.Logging;

namespace SoundControl.App.Services;

/// <summary>
/// Eventos del motor ya agrupados, listos para el registro en archivo y la lista de la ventana.
/// Vive en el hilo de la interfaz.
/// </summary>
public sealed class ChangeFeed : IDisposable
{
    private readonly AudioEngine _engine;
    private readonly EventCoalescer _coalescer = EventCoalescer.Default();
    private readonly DispatcherTimer _flushTimer;

    public ChangeFeed(AudioEngine engine)
    {
        _engine = engine;
        _engine.EventRaised += OnEngineEvent;
        _flushTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(300), DispatcherPriority.Background, (_, _) => Emit(_coalescer.Flush(DateTime.Now)), Dispatcher.CurrentDispatcher);
        _flushTimer.Start();
    }

    public event EventHandler<AudioEvent>? EventLogged;

    /// <summary>Agrega un evento que no viene del motor (ajustes, atenuación de Windows).</summary>
    public void Publish(AudioEvent audioEvent) => Emit(_coalescer.Push(audioEvent));

    public void Dispose()
    {
        _flushTimer.Stop();
        _engine.EventRaised -= OnEngineEvent;
        Emit(_coalescer.FlushAll());
    }

    private void OnEngineEvent(object? sender, AudioEvent audioEvent) => Emit(_coalescer.Push(audioEvent));

    private void Emit(IReadOnlyList<AudioEvent> events)
    {
        foreach (var audioEvent in events)
        {
            EventLogged?.Invoke(this, audioEvent);
        }
    }
}
