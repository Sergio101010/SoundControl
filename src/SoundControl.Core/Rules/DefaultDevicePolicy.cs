using SoundControl.Core.Audio;

namespace SoundControl.Core.Rules;

/// <summary>
/// Decide qué dispositivo debe ser el predeterminado de un tipo (salida o entrada):
/// 1. Si se sigue a los audífonos y hay audífonos conectados, los últimos que se conectaron
///    (los estéreo antes que el modo "manos libres" de una diadema Bluetooth).
/// 2. Si no, el dispositivo fijado, si está conectado.
/// 3. Si no, nada: Windows decide.
/// </summary>
public static class DefaultDevicePolicy
{
    /// <param name="devices">Los dispositivos conectados de un mismo tipo.</param>
    /// <param name="pinnedId">El dispositivo fijado, o null.</param>
    /// <param name="followHeadphones">Si los audífonos ganan cuando están conectados.</param>
    /// <param name="arrivalOrder">Ids en el orden en que aparecieron; el último es el más reciente.</param>
    public static DeviceInfo? Desired(
        IReadOnlyList<DeviceInfo> devices,
        string? pinnedId,
        bool followHeadphones,
        IReadOnlyList<string> arrivalOrder)
    {
        if (followHeadphones)
        {
            var headphones = devices
                .Where(d => d.IsHeadphones)
                .OrderByDescending(d => d.FormFactor == DeviceFormFactor.Headphones)
                .ThenByDescending(d => IndexOf(arrivalOrder, d.Id))
                .FirstOrDefault();
            if (headphones is not null)
            {
                return headphones;
            }
        }

        return pinnedId is null
            ? null
            : devices.FirstOrDefault(d => string.Equals(d.Id, pinnedId, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Si el dispositivo deseado no es ya el predeterminado para todo uso, hay que cambiarlo.</summary>
    public static bool NeedsChange(DeviceInfo? desired) =>
        desired is not null && !(desired.IsDefault && desired.IsDefaultCommunications);

    private static int IndexOf(IReadOnlyList<string> ids, string id)
    {
        for (var i = 0; i < ids.Count; i++)
        {
            if (string.Equals(ids[i], id, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return -1;
    }
}

/// <summary>
/// Recuerda en qué orden aparecieron los dispositivos. Los que ya estaban al arrancar cuentan como
/// conectados antes, con el predeterminado de ese momento como el más reciente: así no se cambia
/// nada al abrir SoundControl si ya estabas usando unos audífonos.
/// </summary>
public sealed class DeviceArrivals
{
    private readonly List<string> _order = [];
    private bool _initialized;

    public IReadOnlyList<string> Order => _order;

    /// <summary>Actualiza con el estado actual. Devuelve los ids que aparecieron ahora (vacío la primera vez).</summary>
    public IReadOnlyList<string> Update(IEnumerable<DeviceInfo> devices)
    {
        var current = devices.ToList();
        var ids = new HashSet<string>(current.Select(d => d.Id), StringComparer.OrdinalIgnoreCase);
        _order.RemoveAll(id => !ids.Contains(id));

        if (!_initialized)
        {
            _initialized = true;
            _order.AddRange(current.OrderBy(d => d.IsDefault).ThenBy(d => d.IsDefaultCommunications).Select(d => d.Id));
            return [];
        }

        var known = new HashSet<string>(_order, StringComparer.OrdinalIgnoreCase);
        var arrived = current.Where(d => !known.Contains(d.Id)).Select(d => d.Id).ToList();
        _order.AddRange(arrived);
        return arrived;
    }
}
