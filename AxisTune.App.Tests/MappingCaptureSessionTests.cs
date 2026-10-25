using AxisTune.App.Services;

namespace AxisTune.App.Tests;

public sealed class MappingCaptureSessionTests
{
    [Fact]
    public void SwitchProfileWhileCapturing_IgnoresOldResult()
    {
        var session = new MappingCaptureSession();
        var oldEditor = new object();
        var newEditor = new object();
        var row = new object();
        var oldTicket = session.Begin(oldEditor, row);
        session.Invalidate();
        var newTicket = session.Begin(newEditor, row);

        Assert.False(session.TryComplete(oldTicket, oldEditor, row, newEditor));
        Assert.True(session.TryComplete(newTicket, newEditor, row, newEditor));
    }

    [Fact]
    public void DisableMappingWhileCapturing_StaleCompletionCannotReactivateSession()
    {
        var session = new MappingCaptureSession();
        var editor = new object();
        var row = new object();
        var ticket = session.Begin(editor, row);

        // Disabling manual mapping invalidates the UI-owned session before queuing engine changes.
        Assert.Equal(ticket, session.Invalidate());

        Assert.False(session.TryComplete(ticket, editor, row, editor));
    }

    [Fact]
    public void OldCancel_DoesNotClearNewCapture()
    {
        var session = new MappingCaptureSession();
        var editor = new object();
        var oldRow = new object();
        var newRow = new object();
        var oldTicket = session.Begin(editor, oldRow);
        session.Invalidate();
        var newTicket = session.Begin(editor, newRow);

        Assert.False(session.TryComplete(oldTicket, editor, oldRow, editor));
        Assert.True(session.TryComplete(newTicket, editor, newRow, editor));
    }
}
