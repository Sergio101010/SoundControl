using SoundControl.Core.Audio;
using SoundControl.Core.Config;

namespace SoundControl.Core.Tests;

public class AppRouteTests
{
    private const string Discord = "discord.exe";
    private const string Speakers = "{0.0.0.00000000}.{3135df6a-46d8-479d-b04b-452eab5eb4d0}";

    [Fact]
    public void InterfaceId_PacksAndUnpacks()
    {
        var packed = DeviceInterfaceId.Pack(Speakers, AudioFlow.Output);

        Assert.Equal(@"\\?\SWD#MMDEVAPI#" + Speakers + "#{e6327cad-dcec-4949-ae8a-991e976a79d2}", packed);
        Assert.Equal(Speakers, DeviceInterfaceId.Unpack(packed));
        Assert.Equal(Speakers, DeviceInterfaceId.Unpack(DeviceInterfaceId.Pack(Speakers, AudioFlow.Input)));
        Assert.Equal(Speakers, DeviceInterfaceId.Unpack(Speakers));
        Assert.Null(DeviceInterfaceId.Unpack(""));
        Assert.Null(DeviceInterfaceId.Unpack(null));
    }

    [Fact]
    public void UntouchedApps_AreLeftAlone()
    {
        Assert.Equal((false, null), new SoundControlSettings().DesiredRoute(Discord));
    }

    [Fact]
    public void Route_IsDesired_AndClearingReturnsToDefaultButStaysManaged()
    {
        var routed = new SoundControlSettings().WithRoute(Discord, "Discord", Speakers, "Altavoces");
        Assert.Equal((true, Speakers), routed.DesiredRoute("DISCORD.EXE"));

        var cleared = routed.WithRoute(Discord, "Discord", null, null);
        Assert.Empty(cleared.Routes);
        Assert.Equal((true, null), cleared.DesiredRoute(Discord));
        Assert.Single(cleared.ManagedRouteApps);
    }

    [Fact]
    public void Routes_BelongToProfiles()
    {
        var settings = new SoundControlSettings().EnsureProfiles().AddProfile("Juego", out var game);
        var normal = settings.ActiveProfileId!;

        settings = settings.ActivateProfile(game).WithRoute(Discord, "Discord", Speakers, "Altavoces");
        settings = settings.ActivateProfile(normal);

        Assert.Empty(settings.Routes);
        Assert.Equal((true, null), settings.DesiredRoute(Discord));
        Assert.Equal(Speakers, settings.ActivateProfile(game).RouteFor(Discord)?.DeviceId);
    }
}
