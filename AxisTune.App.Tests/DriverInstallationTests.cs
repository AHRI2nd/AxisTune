using AxisTune.App.Services;
using AxisTune.App.ViewModels;

namespace AxisTune.App.Tests;

public sealed class DriverInstallationTests
{
    [Theory]
    [InlineData(DriverKind.ViGEmBus)]
    [InlineData(DriverKind.HidHide)]
    public void OfficialReleaseCommand_UsesInjectedPageAction(DriverKind kind)
    {
        DriverKind? opened = null;
        var viewModel = new DriverStatusViewModel(kind, "driver", "Drv_Intro", static () => false, value => opened = value);

        viewModel.OpenPageCommand.Execute(null);

        Assert.Equal(kind, opened);
        Assert.False(viewModel.IsInstalled);
    }
}
