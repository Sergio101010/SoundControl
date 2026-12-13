using System.Text;

namespace SoundControl.Core.Audio;

public static class AudioStateFormatter
{
    /// <summary>Texto legible con todos los dispositivos y apps, para el archivo de registro.</summary>
    public static string Describe(AudioSystemState state)
    {
        if (state.Devices.Count == 0)
        {
            return "  (no hay dispositivos de audio activos)";
        }

        var text = new StringBuilder();
        foreach (var device in state.Devices)
        {
            text.Append("  ")
                .Append(device.Flow == AudioFlow.Output ? "Salida" : "Entrada")
                .Append(": ")
                .Append(device.Name);
            if (device.IsDefault)
            {
                text.Append(" [predeterminado]");
            }

            if (device.IsDefaultCommunications)
            {
                text.Append(" [comunicaciones]");
            }

            text.Append(' ').Append(AudioEvent.Percent(device.Volume));
            if (device.IsMuted)
            {
                text.Append(" (silenciado)");
            }

            text.AppendLine();

            foreach (var app in device.Apps)
            {
                text.Append("      ")
                    .Append(app.DisplayName)
                    .Append(" · ")
                    .Append(AudioEvent.Percent(app.Volume));
                if (app.IsMuted)
                {
                    text.Append(" (silenciada)");
                }

                text.Append(app.IsActive ? " · sonando" : " · en pausa");
                if (!app.IsSystemSounds)
                {
                    text.Append(" · ").Append(app.ExeName);
                }

                if (app.Sessions.Count > 1)
                {
                    text.Append(" · ").Append(app.Sessions.Count).Append(" sesiones");
                }

                text.AppendLine();
            }
        }

        return text.ToString().TrimEnd();
    }
}
