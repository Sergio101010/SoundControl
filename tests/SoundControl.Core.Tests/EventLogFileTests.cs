using SoundControl.Core.Audio;
using SoundControl.Core.Logging;

namespace SoundControl.Core.Tests;

public sealed class EventLogFileTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "SoundControlTests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    [Fact]
    public void Write_AppendsLineToTodaysFile()
    {
        var now = new DateTime(2026, 12, 12, 10, 0, 0);
        using (var log = new EventLogFile(_directory, clock: () => now))
        {
            log.WriteLine("inicio");
            log.Write(new AudioEvent(now, AudioEventKind.DeviceAdded, "Audífonos"));
        }

        var lines = File.ReadAllLines(Path.Combine(_directory, "soundcontrol-2026-12-12.log"));
        Assert.Equal("inicio", lines[0]);
        Assert.EndsWith("Dispositivo conectado: Audífonos", lines[1]);
    }

    [Fact]
    public void Write_StartsNewFileWhenDayChanges()
    {
        var now = new DateTime(2026, 12, 12, 23, 59, 59);
        using (var log = new EventLogFile(_directory, clock: () => now))
        {
            log.WriteLine("antes");
            now = now.AddSeconds(2);
            log.WriteLine("después");
        }

        Assert.True(File.Exists(Path.Combine(_directory, "soundcontrol-2026-12-12.log")));
        Assert.Equal("después", File.ReadAllText(Path.Combine(_directory, "soundcontrol-2026-12-13.log")).Trim());
    }

    [Fact]
    public void OldFiles_AreDeletedOnStartup()
    {
        Directory.CreateDirectory(_directory);
        var old = Path.Combine(_directory, "soundcontrol-2026-11-01.log");
        var recent = Path.Combine(_directory, "soundcontrol-2026-12-10.log");
        var unrelated = Path.Combine(_directory, "notas.log");
        File.WriteAllText(old, "x");
        File.WriteAllText(recent, "x");
        File.WriteAllText(unrelated, "x");

        using var log = new EventLogFile(_directory, retentionDays: 14, clock: () => new DateTime(2026, 12, 12));

        Assert.False(File.Exists(old));
        Assert.True(File.Exists(recent));
        Assert.True(File.Exists(unrelated));
    }
}
