using System.Collections.Concurrent;

namespace SoundControl.Core.Audio;

/// <summary>
/// Hilo MTA dedicado donde viven todos los objetos COM de audio. Windows solo entrega los avisos de
/// sesiones nuevas si el administrador de sesiones se usa desde un hilo MTA, y tener un único hilo
/// evita condiciones de carrera: todo el estado del motor se toca solo aquí.
/// </summary>
internal sealed class AudioThread : IDisposable
{
    private readonly BlockingCollection<Action> _queue = new();
    private readonly Thread _thread;
    private readonly Action<Exception> _onError;

    public AudioThread(Action<Exception> onError)
    {
        _onError = onError;
        _thread = new Thread(Run) { IsBackground = true, Name = "SoundControl.Audio" };
        _thread.SetApartmentState(ApartmentState.MTA);
        _thread.Start();
    }

    public bool IsCurrent => Thread.CurrentThread == _thread;

    /// <summary>Encola trabajo. Se puede llamar desde cualquier hilo, incluidos los callbacks COM.</summary>
    public void Post(Action action)
    {
        try
        {
            _queue.Add(action);
        }
        catch (InvalidOperationException)
        {
            // El hilo ya se está cerrando.
        }
    }

    public void Dispose()
    {
        _queue.CompleteAdding();
        if (!IsCurrent)
        {
            _thread.Join(TimeSpan.FromSeconds(3));
        }
    }

    private void Run()
    {
        foreach (var action in _queue.GetConsumingEnumerable())
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                _onError(ex);
            }
        }
    }
}
