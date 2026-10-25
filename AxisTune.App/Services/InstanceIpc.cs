using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;

namespace AxisTune.App.Services;

internal enum InstanceVerb
{
    ShowWindow,
    Quit,
}

internal enum InstanceIpcResult
{
    Completed,
    Rejected,
    Failed,
    TimedOut,
    Unavailable,
}

internal sealed record InstanceRequest(int ProtocolVersion, string Nonce, string Verb);
internal sealed record InstanceResponse(int ProtocolVersion, string Nonce, bool Accepted, bool Completed, bool TimedOut);

/// <summary>Mutual process-identity checks over a same-user named pipe. The pipe name is not an authority.</summary>
internal static class InstanceIpc
{
    private const int ProtocolVersion = 1;
    internal const int MaximumMessageBytes = 2048;

    public static async Task RunServerAsync(
        InstanceIdentity self,
        Func<InstanceVerb, Task<bool>> handler,
        Func<Task>? quitCompleted,
        CancellationToken cancellationToken)
    {
        string pipeName = GetPipeName(self);
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await using var server = new NamedPipeServerStream(
                    pipeName,
                    PipeDirection.InOut,
                    1,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly,
                    inBufferSize: MaximumMessageBytes,
                    outBufferSize: MaximumMessageBytes);
                await server.WaitForConnectionAsync(cancellationToken).ConfigureAwait(false);

                bool accepted = false;
                bool completed = false;
                bool timedOut = false;
                string nonce = string.Empty;
                InstanceVerb? requestedVerb = null;
                Task<bool>? pendingHandler = null;
                using var requestTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                requestTimeout.CancelAfter(TimeSpan.FromSeconds(3));
                try
                {
                    if (!GetNamedPipeClientProcessId(server.SafePipeHandle, out uint clientPid) ||
                        !InstanceIdentity.TryCaptureProcess(checked((int)clientPid), out var peer) ||
                        peer is null || peer.ProcessId != clientPid || !self.IsSameInstallationPeer(peer))
                        throw new InvalidDataException("IPC peer identity did not match this installation and user session.");

                    string json = await ReadBoundedLineAsync(server, requestTimeout.Token).ConfigureAwait(false);
                    var (request, verb) = ParseRequest(json);
                    nonce = request.Nonce;
                    requestedVerb = verb;
                    if (verb == InstanceVerb.Quit && !self.CanRequestQuitFrom(peer))
                        throw new UnauthorizedAccessException("Quit requires a peer with compatible elevation and integrity.");

                    accepted = true;
                    using var handlerTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    handlerTimeout.CancelAfter(TimeSpan.FromSeconds(12));
                    pendingHandler = handler(verb);
                    try
                    {
                        completed = await pendingHandler.WaitAsync(handlerTimeout.Token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && handlerTimeout.IsCancellationRequested)
                    {
                        timedOut = true;
                    }
                }
                catch { }

                var response = new InstanceResponse(ProtocolVersion, nonce, accepted, completed, timedOut);
                byte[] bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(response) + "\n");
                bool acknowledged = false;
                try
                {
                    await server.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
                    await server.FlushAsync(cancellationToken).ConfigureAwait(false);
                    acknowledged = true;
                }
                catch { }
                if (acknowledged && accepted && requestedVerb == InstanceVerb.Quit && quitCompleted is not null)
                {
                    if (completed)
                    {
                        try { await quitCompleted().ConfigureAwait(false); } catch { }
                    }
                    else if (timedOut && pendingHandler is not null)
                    {
                        _ = CompleteAfterPreparationAsync(pendingHandler, quitCompleted);
                    }
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { break; }
            catch
            {
                try { await Task.Delay(100, cancellationToken).ConfigureAwait(false); }
                catch (OperationCanceledException) { break; }
            }
        }
    }

    public static async Task<InstanceIpcResult> SendAsync(InstanceIdentity self, InstanceVerb verb, CancellationToken cancellationToken = default)
    {
        string pipeName = GetPipeName(self);
        for (int attempt = 0; attempt < 10; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            bool connected = false;
            try
            {
                await using var client = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
                await client.ConnectAsync(250, cancellationToken).ConfigureAwait(false);
                connected = true;
                using var responseTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                responseTimeout.CancelAfter(TimeSpan.FromSeconds(15));
                if (!GetNamedPipeServerProcessId(client.SafePipeHandle, out uint serverPid) ||
                    !InstanceIdentity.TryCaptureProcess(checked((int)serverPid), out var server) ||
                    server is null || server.ProcessId != serverPid || !self.CanAuthenticateServerFrom(server))
                    return InstanceIpcResult.Rejected;

                string nonce = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
                var request = new InstanceRequest(ProtocolVersion, nonce, verb.ToString());
                byte[] bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(request) + "\n");
                if (bytes.Length > MaximumMessageBytes) return InstanceIpcResult.Rejected;
                await client.WriteAsync(bytes, responseTimeout.Token).ConfigureAwait(false);
                await client.FlushAsync(responseTimeout.Token).ConfigureAwait(false);

                string responseJson = await ReadBoundedLineAsync(client, responseTimeout.Token).ConfigureAwait(false);
                return ParseResponse(responseJson, nonce);
            }
            catch (TimeoutException) { }
            catch (IOException) { }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch (OperationCanceledException) when (connected) { return InstanceIpcResult.TimedOut; }
            catch { return InstanceIpcResult.Rejected; }

            if (attempt < 9)
                await Task.Delay(100, cancellationToken).ConfigureAwait(false);
        }
        return InstanceIpcResult.Unavailable;
    }

    internal static InstanceIpcResult ParseResponse(string json, string expectedNonce)
    {
        using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 2 });
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object || root.EnumerateObject().Count() != 5 ||
            !root.TryGetProperty(nameof(InstanceResponse.ProtocolVersion), out var version) ||
            !root.TryGetProperty(nameof(InstanceResponse.Nonce), out var nonceElement) ||
            !root.TryGetProperty(nameof(InstanceResponse.Accepted), out var acceptedElement) ||
            !root.TryGetProperty(nameof(InstanceResponse.Completed), out var completedElement) ||
            !root.TryGetProperty(nameof(InstanceResponse.TimedOut), out var timedOutElement) ||
            version.ValueKind != JsonValueKind.Number || version.GetInt32() != ProtocolVersion ||
            nonceElement.ValueKind != JsonValueKind.String ||
            !string.Equals(nonceElement.GetString(), expectedNonce, StringComparison.Ordinal) ||
            acceptedElement.ValueKind is not (JsonValueKind.True or JsonValueKind.False) ||
            completedElement.ValueKind is not (JsonValueKind.True or JsonValueKind.False) ||
            timedOutElement.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            return InstanceIpcResult.Rejected;

        bool accepted = acceptedElement.GetBoolean();
        bool completed = completedElement.GetBoolean();
        bool timedOut = timedOutElement.GetBoolean();
        if (!accepted || (completed && timedOut)) return InstanceIpcResult.Rejected;
        if (timedOut) return InstanceIpcResult.TimedOut;
        return completed ? InstanceIpcResult.Completed : InstanceIpcResult.Failed;
    }

    internal static async Task CompleteAfterPreparationAsync(Task<bool> preparation, Func<Task> quitCompleted)
    {
        try
        {
            if (await preparation.ConfigureAwait(false))
                await quitCompleted().ConfigureAwait(false);
        }
        catch { }
    }

    internal static (InstanceRequest Request, InstanceVerb Verb) ParseRequest(string json)
    {
        using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 2 });
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object || root.EnumerateObject().Count() != 3 ||
            !root.TryGetProperty(nameof(InstanceRequest.ProtocolVersion), out var version) ||
            !root.TryGetProperty(nameof(InstanceRequest.Nonce), out var nonceElement) ||
            !root.TryGetProperty(nameof(InstanceRequest.Verb), out var verbElement) ||
            version.ValueKind != JsonValueKind.Number || version.GetInt32() != ProtocolVersion ||
            nonceElement.ValueKind != JsonValueKind.String || verbElement.ValueKind != JsonValueKind.String)
            throw new InvalidDataException("Invalid IPC request shape or protocol version.");

        string nonce = nonceElement.GetString() ?? string.Empty;
        string verbText = verbElement.GetString() ?? string.Empty;
        InstanceVerb verb = verbText switch
        {
            nameof(InstanceVerb.ShowWindow) => InstanceVerb.ShowWindow,
            nameof(InstanceVerb.Quit) => InstanceVerb.Quit,
            _ => throw new InvalidDataException("Invalid IPC nonce or verb."),
        };
        if (nonce.Length != 32 || !nonce.All(Uri.IsHexDigit))
            throw new InvalidDataException("Invalid IPC nonce or verb.");

        return (new InstanceRequest(ProtocolVersion, nonce, verbText), verb);
    }

    internal static string GetPipeName(InstanceIdentity identity)
    {
        string sid = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity.UserSid)))[..16];
        return $"AxisTune.Instance.{identity.InstallId}.{sid}.{identity.SessionId}";
    }

    internal static async Task<string> ReadBoundedLineAsync(Stream stream, CancellationToken cancellationToken)
    {
        byte[] one = new byte[1];
        using var buffer = new MemoryStream();
        while (buffer.Length <= MaximumMessageBytes)
        {
            int read = await stream.ReadAsync(one, cancellationToken).ConfigureAwait(false);
            if (read == 0) throw new EndOfStreamException();
            if (one[0] == (byte)'\n')
                return new UTF8Encoding(false, true).GetString(buffer.GetBuffer(), 0, checked((int)buffer.Length));
            buffer.WriteByte(one[0]);
        }
        throw new InvalidDataException("IPC message exceeded the size limit.");
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe, out uint clientProcessId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint serverProcessId);
}
