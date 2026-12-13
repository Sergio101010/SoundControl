using SoundControl.Core.Audio;

namespace SoundControl.Core.Tests;

public class AudioStateFormatterTests
{
    [Fact]
    public void Describe_ListsDevicesAndApps()
    {
        var session = new SessionInfo("s1", "out", 10, "fortnite.exe", "Fortnite.exe", null, "Fortnite", null, false, 0.8f, false, SessionActivity.Active);
        var output = new DeviceInfo("out", "Altavoces", AudioFlow.Output, true, false, 0.45f, false, [session], AppGrouping.Group("out", [session]));
        var input = new DeviceInfo("in", "Micrófono", AudioFlow.Input, true, true, 1f, true, [], []);

        var text = AudioStateFormatter.Describe(new AudioSystemState([output, input]));

        Assert.Contains("Salida: Altavoces [predeterminado] 45%", text);
        Assert.Contains("Fortnite · 80% · sonando · Fortnite.exe", text);
        Assert.Contains("Entrada: Micrófono [predeterminado] [comunicaciones] 100% (silenciado)", text);
    }

    [Fact]
    public void Describe_EmptyState_SaysNoDevices()
    {
        Assert.Contains("no hay dispositivos", AudioStateFormatter.Describe(AudioSystemState.Empty));
    }
}
