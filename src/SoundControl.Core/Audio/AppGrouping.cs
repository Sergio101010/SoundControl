namespace SoundControl.Core.Audio;

public static class AppGrouping
{
    /// <summary>
    /// Agrupa las sesiones de un dispositivo por ejecutable (Chrome o Discord abren varias).
    /// El volumen de la app es el de su sesión activa principal; está silenciada solo si lo están todas.
    /// </summary>
    public static IReadOnlyList<AppInfo> Group(string deviceId, IEnumerable<SessionInfo> sessions)
    {
        return sessions
            .GroupBy(s => s.AppKey, StringComparer.OrdinalIgnoreCase)
            .Select(group =>
            {
                var ordered = group
                    .OrderByDescending(s => s.Activity == SessionActivity.Active)
                    .ThenBy(s => s.ProcessId)
                    .ThenBy(s => s.Id, StringComparer.Ordinal)
                    .ToList();
                var lead = ordered[0];

                return new AppInfo(
                    Key: group.Key,
                    DeviceId: deviceId,
                    DisplayName: lead.DisplayName,
                    ExeName: lead.ExeName,
                    ExePath: lead.ExePath ?? ordered.Select(s => s.ExePath).FirstOrDefault(p => p is not null),
                    IsSystemSounds: lead.IsSystemSounds,
                    Volume: lead.Volume,
                    IsMuted: ordered.All(s => s.IsMuted),
                    IsActive: ordered.Any(s => s.Activity == SessionActivity.Active),
                    Sessions: ordered);
            })
            .OrderByDescending(a => a.IsSystemSounds)
            .ThenBy(a => a.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }
}
