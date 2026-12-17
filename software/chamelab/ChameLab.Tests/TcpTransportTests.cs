using System;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;
using ChameLab.Protocol;
using ChameLab.Transport;
using Xunit;

namespace ChameLab.Tests;

public class TcpTransportTests
{
    [Fact]
    public async Task PeerClosingConnectionReportsDisconnect()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            await using var connection = new ChameleonConnection(new TcpTransport("127.0.0.1", port));
            var disconnected = new TaskCompletionSource<Exception?>(TaskCreationOptions.RunContinuationsAsynchronously);
            connection.Disconnected += ex => disconnected.TrySetResult(ex);
            var accepting = listener.AcceptTcpClientAsync();
            await connection.OpenAsync();
            using var peer = await accepting;
            peer.Close();

            var error = await disconnected.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.IsType<System.IO.EndOfStreamException>(error);
            Assert.True(connection.IsClosed);
            await Assert.ThrowsAsync<ChameleonDisconnectedException>(() => connection.SendAsync(Command.GetAppVersion));
        }
        finally
        {
            listener.Stop();
        }
    }
}
