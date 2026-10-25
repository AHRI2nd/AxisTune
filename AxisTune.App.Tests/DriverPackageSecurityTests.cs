using AxisTune.App.Services;

namespace AxisTune.App.Tests;

public sealed class DriverPackageSecurityTests
{
    [Theory]
    [InlineData(DriverKind.ViGEmBus)]
    [InlineData(DriverKind.HidHide)]
    public async Task UnverifiedPackage_OpensNoDownloadOrExecutionPath(DriverKind kind)
    {
        var progress = new List<string>();

        bool installed = await DriverInstaller.DownloadAndRunAsync(kind, progress.Add, CancellationToken.None);

        Assert.False(installed);
        Assert.Empty(progress);
        Assert.StartsWith("https://github.com/nefarius/", DriverInstaller.ReleasesPage(kind), StringComparison.Ordinal);
    }

    [Fact]
    public async Task CancelledRequest_DoesNotStartAnyPackageOperation()
    {
        using var source = new CancellationTokenSource();
        source.Cancel();
        var progress = new List<string>();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => DriverInstaller.DownloadAndRunAsync(DriverKind.HidHide, progress.Add, source.Token));

        Assert.Empty(progress);
    }
}
