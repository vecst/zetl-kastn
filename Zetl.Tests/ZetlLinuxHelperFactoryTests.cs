extern alias ZetlApp;
using Xunit;
using ZETL.KeyHelper;
using PlatformServices = ZetlApp::ZETL.ZetlPlatformServices;

namespace ZETL.Tests;

public sealed class ZetlLinuxHelperFactoryTests
{
    [LinuxHelperFact]
    public void NormalLinuxFactoryAlwaysChoosesTheHelperEvenWithLegacyDevicePermissions()
    {
        var rawHandlerRequested = false;
        using var source = PlatformServices.CreateGestures(KeyHelperGestureEngine.CreateConfiguration(353, 33),
            new FakeClipboard(null, 0), _ => { }, allowInjectedInputForTesting: false,
            handler => { rawHandlerRequested = true; return handler; });
        Assert.IsType<ZetlReconnectableGestureSource>(source);
        Assert.False(rawHandlerRequested);
    }
}
