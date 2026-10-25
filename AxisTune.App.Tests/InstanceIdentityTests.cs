using AxisTune.App.Services;
using System.Collections.Concurrent;

namespace AxisTune.App.Tests;

public sealed class InstanceIdentityTests
{
    private const string Nonce = "0123456789ABCDEF0123456789ABCDEF";

    [Theory]
    [InlineData("0")]
    [InlineData("1")]
    [InlineData("Unknown")]
    public void ParseRequest_RejectsAnythingExceptNamedVerbs(string verb)
    {
        string json = $$"""{"ProtocolVersion":1,"Nonce":"{{Nonce}}","Verb":"{{verb}}"}""";

        Assert.Throws<InvalidDataException>(() => InstanceIpc.ParseRequest(json));
    }

    [Theory]
    [InlineData("{\"ProtocolVersion\":2,\"Nonce\":\"0123456789ABCDEF0123456789ABCDEF\",\"Verb\":\"ShowWindow\"}")]
    [InlineData("{\"ProtocolVersion\":1,\"Nonce\":\"short\",\"Verb\":\"ShowWindow\"}")]
    [InlineData("{\"ProtocolVersion\":1,\"Nonce\":\"0123456789ABCDEF0123456789ABCDEF\",\"Verb\":\"ShowWindow\",\"Extra\":true}")]
    public void ParseRequest_RejectsUnsupportedOrAmbiguousMessages(string json)
    {
        Assert.ThrowsAny<Exception>(() => InstanceIpc.ParseRequest(json));
    }

    [Theory]
    [InlineData("{\"ProtocolVersion\":1,\"Nonce\":\"0123456789ABCDEF0123456789ABCDEF\",\"Accepted\":true,\"Completed\":true,\"TimedOut\":false}", "Completed")]
    [InlineData("{\"ProtocolVersion\":1,\"Nonce\":\"0123456789ABCDEF0123456789ABCDEF\",\"Accepted\":true,\"Completed\":false,\"TimedOut\":false}", "Failed")]
    [InlineData("{\"ProtocolVersion\":1,\"Nonce\":\"0123456789ABCDEF0123456789ABCDEF\",\"Accepted\":true,\"Completed\":false,\"TimedOut\":true}", "TimedOut")]
    public void ParseResponse_DistinguishesCompletionFailureAndTimeout(string json, string expected)
    {
        Assert.Equal(Enum.Parse<InstanceIpcResult>(expected), InstanceIpc.ParseResponse(json, Nonce));
    }

    [Fact]
    public void ParseResponse_RejectsWrongNonceAndUnexpectedFields()
    {
        const string wrongNonce = "{\"ProtocolVersion\":1,\"Nonce\":\"FFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFF\",\"Accepted\":true,\"Completed\":true,\"TimedOut\":false}";
        const string extra = "{\"ProtocolVersion\":1,\"Nonce\":\"0123456789ABCDEF0123456789ABCDEF\",\"Accepted\":true,\"Completed\":true,\"TimedOut\":false,\"Extra\":1}";

        Assert.Equal(InstanceIpcResult.Rejected, InstanceIpc.ParseResponse(wrongNonce, Nonce));
        Assert.Equal(InstanceIpcResult.Rejected, InstanceIpc.ParseResponse(extra, Nonce));
    }

    [Fact]
    public void IsSameInstallationPeer_RequiresMatchingInstallUserAndSession()
    {
        var baseline = Identity("install-a", "S-1-5-21-1", 4);

        Assert.True(baseline.IsSameInstallationPeer(Identity("install-a", "S-1-5-21-1", 4)));
        Assert.False(baseline.IsSameInstallationPeer(Identity("install-b", "S-1-5-21-1", 4)));
        Assert.False(baseline.IsSameInstallationPeer(Identity("install-a", "S-1-5-21-2", 4)));
        Assert.False(baseline.IsSameInstallationPeer(Identity("install-a", "S-1-5-21-1", 5)));
    }

    [Fact]
    public void CanAuthenticateServerFrom_RejectsLowerIntegrityPeer()
    {
        var caller = Identity("install-a", "S-1-5-21-1", 4, 0x2000);

        Assert.False(caller.CanAuthenticateServerFrom(Identity("install-a", "S-1-5-21-1", 4, 0x1000)));
        Assert.True(caller.CanAuthenticateServerFrom(Identity("install-a", "S-1-5-21-1", 4, 0x2000)));
        Assert.False(caller.CanAuthenticateServerFrom(Identity("other", "S-1-5-21-1", 4, 0x3000)));
    }

    [Fact]
    public void CanRequestQuitFrom_RequiresSameElevationAndNoLowerIntegrity()
    {
        var caller = Identity("install-a", "S-1-5-21-1", 4, 0x2000);

        Assert.True(caller.CanRequestQuitFrom(Identity("install-a", "S-1-5-21-1", 4, 0x2000)));
        Assert.False(caller.CanRequestQuitFrom(Identity("install-a", "S-1-5-21-1", 4, 0x1000)));
        Assert.False(caller.CanRequestQuitFrom(Identity("install-a", "S-1-5-21-1", 4, 0x3000, elevated: true)));
    }

    [Fact]
    public void CaptureCurrent_AndCaptureByPidAgreeOnOsProcessIdentity()
    {
        var current = InstanceIdentity.CaptureCurrent();

        Assert.Equal(Environment.ProcessId, current.ProcessId);
        Assert.True(current.StartTimeUtcTicks > 0);
        Assert.False(string.IsNullOrWhiteSpace(current.FinalExePath));
        Assert.False(current.FinalExePath.StartsWith(@"\\?\", StringComparison.Ordinal));
        Assert.False(string.IsNullOrWhiteSpace(current.FileId));
        Assert.False(string.IsNullOrWhiteSpace(current.UserSid));
        Assert.True(current.IntegrityLevel > 0);
        var captured = InstanceIdentity.CaptureProcess(Environment.ProcessId);
        Assert.NotNull(captured);
        Assert.Equal(current.StartTimeUtcTicks, captured.StartTimeUtcTicks);
        Assert.True(current.IsSameInstallationPeer(captured));
        Assert.True(InstanceIdentity.TryCaptureProcess(Environment.ProcessId, out var tryCaptured));
        Assert.NotNull(tryCaptured);
        Assert.Equal(current.StartTimeUtcTicks, tryCaptured.StartTimeUtcTicks);
    }

    [Fact]
    public async Task SendAsync_AuthenticatesPeerAndAcknowledgesQuitBeforeFinalShutdown()
    {
        var identity = InstanceIdentity.CaptureCurrent();
        using var cancellation = new CancellationTokenSource();
        var received = new ConcurrentQueue<InstanceVerb>();
        var quitCompleted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task server = InstanceIpc.RunServerAsync(identity, verb =>
        {
            received.Enqueue(verb);
            return Task.FromResult(true);
        }, () =>
        {
            quitCompleted.TrySetResult();
            return Task.CompletedTask;
        }, cancellation.Token);

        try
        {
            Assert.Equal(InstanceIpcResult.Completed, await InstanceIpc.SendAsync(identity, InstanceVerb.ShowWindow));
            Assert.Equal(InstanceIpcResult.Completed, await InstanceIpc.SendAsync(identity, InstanceVerb.Quit));
            await quitCompleted.Task.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.Equal([InstanceVerb.ShowWindow, InstanceVerb.Quit], received.ToArray());
        }
        finally
        {
            cancellation.Cancel();
            await server.WaitAsync(TimeSpan.FromSeconds(2));
        }
    }

    [Fact]
    public void InstanceRegistration_AllowsOnlyOnePrimaryForSameUserInstallAndSession()
    {
        var identity = Identity("mutex-test-" + Guid.NewGuid().ToString("N"), "S-1-5-21-1", 4);

        using var primary = new InstanceRegistration(identity);
        using var secondary = new InstanceRegistration(identity);

        Assert.True(primary.IsPrimary);
        Assert.False(secondary.IsPrimary);
    }

    [Fact]
    public void PipeName_IsSeparatedByUserAndSession()
    {
        var identity = Identity("install-a", "S-1-5-21-1", 4);

        Assert.NotEqual(InstanceIpc.GetPipeName(identity), InstanceIpc.GetPipeName(Identity("install-a", "S-1-5-21-2", 4)));
        Assert.NotEqual(InstanceIpc.GetPipeName(identity), InstanceIpc.GetPipeName(Identity("install-a", "S-1-5-21-1", 5)));
    }

    [Fact]
    public async Task ReadBoundedLineAsync_RejectsOversizedRequest()
    {
        byte[] oversized = new byte[InstanceIpc.MaximumMessageBytes + 1];

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            InstanceIpc.ReadBoundedLineAsync(new MemoryStream(oversized), CancellationToken.None));
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public async Task DeferredQuitCompletion_RunsOnlyAfterSuccessfulPreparation(bool prepared, bool expectQuit)
    {
        var preparation = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var quit = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task continuation = InstanceIpc.CompleteAfterPreparationAsync(preparation.Task, () =>
        {
            quit.TrySetResult();
            return Task.CompletedTask;
        });

        Assert.False(quit.Task.IsCompleted);
        preparation.SetResult(prepared);
        await continuation;

        Assert.Equal(expectQuit, quit.Task.IsCompleted);
    }

    private static InstanceIdentity Identity(string installId, string sid, int sessionId, uint integrityLevel = 0x2000, bool elevated = false)
        => new(10, 123, @"C:\AxisTune\AxisTune.exe", "00000001:0000000000000001", sid, sessionId, installId, elevated, integrityLevel);
}
