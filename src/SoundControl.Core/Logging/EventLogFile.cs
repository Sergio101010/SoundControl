using System.Globalization;
using System.Text;
using SoundControl.Core.Audio;

namespace SoundControl.Core.Logging;

/// <summary>Registro diario en texto plano: un archivo por día, se borran los más viejos que la retención.</summary>
public sealed class EventLogFile : IDisposable
{
    private const string FilePrefix = "soundcontrol-";
    private const string FileExtension = ".log";

    private readonly object _lock = new();
    private readonly Func<DateTime> _clock;
    private StreamWriter? _writer;
    private DateOnly _currentDay;

    public EventLogFile(string directoryPath, int retentionDays = 14, Func<DateTime>? clock = null)
    {
        DirectoryPath = directoryPath;
        _clock = clock ?? (() => DateTime.Now);
        Directory.CreateDirectory(directoryPath);
        DeleteOlderThan(retentionDays);
    }

    public static string DefaultDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SoundControl", "logs");

    public string DirectoryPath { get; }

    public string CurrentFilePath => PathFor(DateOnly.FromDateTime(_clock()));

    public void Write(AudioEvent audioEvent) => WriteLine(audioEvent.ToLogLine());

    public void WriteLine(string text)
    {
        lock (_lock)
        {
            var today = DateOnly.FromDateTime(_clock());
            if (_writer is null || today != _currentDay)
            {
                _writer?.Dispose();
                var stream = new FileStream(PathFor(today), FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
                _writer = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true };
                _currentDay = today;
            }

            _writer.WriteLine(text);
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _writer?.Dispose();
            _writer = null;
        }
    }

    private string PathFor(DateOnly day) =>
        Path.Combine(DirectoryPath, FilePrefix + day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + FileExtension);

    private void DeleteOlderThan(int retentionDays)
    {
        var oldestKept = DateOnly.FromDateTime(_clock()).AddDays(-retentionDays);
        foreach (var file in Directory.EnumerateFiles(DirectoryPath, FilePrefix + "*" + FileExtension))
        {
            var datePart = Path.GetFileNameWithoutExtension(file)[FilePrefix.Length..];
            if (DateOnly.TryParseExact(datePart, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
                && day < oldestKept)
            {
                try
                {
                    File.Delete(file);
                }
                catch (IOException)
                {
                    // Abierto por otro programa: se intenta en el próximo arranque.
                }
            }
        }
    }
}
