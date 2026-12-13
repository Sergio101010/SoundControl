using SoundControl.Core.Audio;
using SoundControl.Core.Config;
using SoundControl.Core.Rules;

namespace SoundControl.Core.Tests;

public class DefaultDevicePolicyTests
{
    private static DeviceInfo Out(string id, DeviceFormFactor form, bool isDefault = false, bool comms = false) =>
        new(id, id, AudioFlow.Output, isDefault, comms, 0.5f, false, [], [], form);

    [Fact]
    public void Pinned_IsDesired_WhenConnected()
    {
        var speakers = Out("speakers", DeviceFormFactor.Speakers);
        var desired = DefaultDevicePolicy.Desired([Out("tv", DeviceFormFactor.DigitalAudioDisplayDevice, true, true), speakers], "SPEAKERS", false, []);

        Assert.Same(speakers, desired);
        Assert.True(DefaultDevicePolicy.NeedsChange(desired));
    }

    [Fact]
    public void Pinned_Missing_LeavesWindowsAlone()
    {
        Assert.Null(DefaultDevicePolicy.Desired([Out("tv", DeviceFormFactor.Speakers, true, true)], "speakers", false, []));
        Assert.Null(DefaultDevicePolicy.Desired([Out("tv", DeviceFormFactor.Speakers, true, true)], null, false, []));
        Assert.False(DefaultDevicePolicy.NeedsChange(null));
    }

    [Fact]
    public void AlreadyDefaultForEveryUse_NeedsNoChange()
    {
        Assert.False(DefaultDevicePolicy.NeedsChange(Out("a", DeviceFormFactor.Speakers, true, true)));
        Assert.True(DefaultDevicePolicy.NeedsChange(Out("a", DeviceFormFactor.Speakers, true, false)));
    }

    [Fact]
    public void FollowHeadphones_BeatsPinned_AndPrefersStereoOverHandsFree()
    {
        var speakers = Out("speakers", DeviceFormFactor.Speakers, true, true);
        var handsFree = Out("bt-handsfree", DeviceFormFactor.Headset);
        var stereo = Out("bt-stereo", DeviceFormFactor.Headphones);

        var desired = DefaultDevicePolicy.Desired([speakers, handsFree, stereo], "speakers", true, ["speakers", "bt-stereo", "bt-handsfree"]);

        Assert.Same(stereo, desired);
    }

    [Fact]
    public void FollowHeadphones_PicksMostRecent_AndFallsBackToPinned()
    {
        var jack = Out("jack", DeviceFormFactor.Headphones);
        var usb = Out("usb", DeviceFormFactor.Headphones);
        var speakers = Out("speakers", DeviceFormFactor.Speakers);

        Assert.Same(usb, DefaultDevicePolicy.Desired([jack, usb, speakers], "speakers", true, ["jack", "speakers", "usb"]));
        Assert.Same(speakers, DefaultDevicePolicy.Desired([speakers], "speakers", true, ["speakers"]));
        Assert.Same(jack, DefaultDevicePolicy.Desired([jack, speakers], "speakers", true, []));
    }

    [Fact]
    public void Arrivals_StartupDefaultCountsAsMostRecent_ThenTracksNewDevices()
    {
        var arrivals = new DeviceArrivals();
        var headphones = Out("headphones", DeviceFormFactor.Headphones, true, true);
        var speakers = Out("speakers", DeviceFormFactor.Speakers);

        Assert.Empty(arrivals.Update([headphones, speakers]));
        Assert.Equal(["speakers", "headphones"], arrivals.Order);

        var usb = Out("usb", DeviceFormFactor.Headphones);
        Assert.Equal(["usb"], arrivals.Update([headphones, speakers, usb]));
        Assert.Equal(["speakers", "headphones", "usb"], arrivals.Order);

        Assert.Empty(arrivals.Update([speakers]));
        Assert.Equal(["speakers"], arrivals.Order);

        Assert.Equal(["usb"], arrivals.Update([speakers, usb]));
    }

    [Fact]
    public void PinnedDevices_RoundTrip()
    {
        var settings = new SoundControlSettings()
            .WithPinned(AudioFlow.Output, new PinnedDevice("{out}", "Altavoces"))
            .WithPinned(AudioFlow.Input, new PinnedDevice("{in}", "Micrófono")) with { FollowHeadphones = true };

        Assert.Equal("Altavoces", settings.PinnedFor(AudioFlow.Output)?.DisplayName);
        Assert.Equal("{in}", settings.PinnedFor(AudioFlow.Input)?.DeviceId);
        Assert.Null(settings.WithPinned(AudioFlow.Output, null).PinnedOutput);

        var directory = Path.Combine(Path.GetTempPath(), "SoundControlTests", Guid.NewGuid().ToString("N"));
        try
        {
            var store = new SettingsStore(Path.Combine(directory, "config.json"));
            store.Save(settings);
            var loaded = store.Load().Settings;
            Assert.Equal(settings.PinnedOutput, loaded.PinnedOutput);
            Assert.Equal(settings.PinnedInput, loaded.PinnedInput);
            Assert.True(loaded.FollowHeadphones);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
