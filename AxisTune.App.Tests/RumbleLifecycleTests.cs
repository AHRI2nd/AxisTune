using AxisTune.App.Services;

namespace AxisTune.App.Tests;

public sealed class RumbleLifecycleTests
{
    [Fact]
    public void CurrentEpochRumble_IsDeliveredOnceWithoutAllocationContractChanges()
    {
        var mailbox = new RumbleEpochMailbox();
        int epoch = mailbox.BeginEpoch();
        mailbox.Publish(epoch, 17, 231);

        Assert.True(mailbox.TryTake(out byte large, out byte small));
        Assert.Equal((byte)17, large);
        Assert.Equal((byte)231, small);
        Assert.False(mailbox.TryTake(out _, out _));
    }

    [Fact]
    public void OldEpochCallback_CannotOverwriteNewConnectionRumble()
    {
        var mailbox = new RumbleEpochMailbox();
        int oldEpoch = mailbox.BeginEpoch();
        int newEpoch = mailbox.BeginEpoch();
        mailbox.Publish(oldEpoch, 255, 255);
        mailbox.Publish(newEpoch, 12, 34);

        Assert.True(mailbox.TryTake(out byte large, out byte small));
        Assert.Equal((byte)12, large);
        Assert.Equal((byte)34, small);
    }

    [Fact]
    public void BeginningNewEpoch_ClearsPendingMotorCommand()
    {
        var mailbox = new RumbleEpochMailbox();
        int epoch = mailbox.BeginEpoch();
        mailbox.Publish(epoch, 255, 1);

        mailbox.BeginEpoch();

        Assert.False(mailbox.TryTake(out _, out _));
    }
}
