using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using PcStats;

namespace SensorHelper;

/// <summary>
/// Sends readings to one program at a time, and reads the sensors only while there is one. The pipe goes one way,
/// so there is nothing that a program could ask or tell this one.
/// </summary>
public sealed class SensorServer(string pipeName, PipeSecurity security, Func<byte[]> read, TimeSpan interval, TimeSpan idleLimit)
{
    private static readonly TimeSpan WriteLimit = TimeSpan.FromSeconds(10);

    /// <summary>Only this account may read, and only on this PC.</summary>
    public static PipeSecurity SecurityFor(SecurityIdentifier reader)
    {
        var security = new PipeSecurity();
        var self = WindowsIdentity.GetCurrent().User!;
        security.SetOwner(self);
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null), PipeAccessRights.FullControl, AccessControlType.Deny));
        security.AddAccessRule(new PipeAccessRule(self, PipeAccessRights.FullControl, AccessControlType.Allow));
        if (reader != self)
        {
            security.AddAccessRule(new PipeAccessRule(reader, PipeAccessRights.Read, AccessControlType.Allow));
        }

        return security;
    }

    /// <summary>Returns when cancelled, or when nobody has connected for a while.</summary>
    /// <exception cref="IOException">Another program has already taken the pipe's name.</exception>
    public async Task Run(CancellationToken stop)
    {
        using var pipe = NamedPipeServerStreamAcl.Create(
            pipeName, PipeDirection.Out, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.FirstPipeInstance, 0, SensorFeed.MaxLineBytes, security);
        while (await WaitForReader(pipe, stop))
        {
            try
            {
                while (true)
                {
                    byte[] line = [.. read(), (byte)'\n'];
                    using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
                    limit.CancelAfter(WriteLimit);
                    await pipe.WriteAsync(line, limit.Token);
                    await Task.Delay(interval, stop);
                }
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException && !stop.IsCancellationRequested)
            {
                // It has gone, or stopped reading.
            }
            catch (OperationCanceledException)
            {
                return;
            }

            pipe.Disconnect();
        }
    }

    private async Task<bool> WaitForReader(NamedPipeServerStream pipe, CancellationToken stop)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
        limit.CancelAfter(idleLimit);
        try
        {
            await pipe.WaitForConnectionAsync(limit.Token);
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }
}
