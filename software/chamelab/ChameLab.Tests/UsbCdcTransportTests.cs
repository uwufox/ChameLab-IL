using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using ChameLab.Mobile;
using ChameLab.Protocol;
using ChameLab.Transport;
using Xunit;

namespace ChameLab.Tests;

public class UsbCdcTransportTests
{
    [Fact]
    public async Task DiscoveryFiltersOtherDevicesAndBootloadersWithoutOpeningOrRequestingPermission()
    {
        var host = new Host
        {
            Devices = [new("usb1", "Chameleon", 0x6868, true), new("usb2", "Other serial", 0x1234, true),
                new("usb3", "Not CDC", 0x6868, false), new("usb4", "DFU", 0x1915, true)],
        };
        var scanner = new UsbCdcScanner(host);
        var found = Assert.Single(await scanner.ScanAsync());
        Assert.Equal("usb1", found.Id);
        Assert.Equal(TransportKind.Serial, found.Kind);
        Assert.Equal(AutoScan.Poll, scanner.AutoScan);
        Assert.Equal(0, host.Opens);
    }

    [Fact]
    public async Task PartialWritesAndLargeFramesPreserveEveryByteInOrder()
    {
        var host = new Host();
        host.Connection.MaxWrite = 37;
        await using var transport = new UsbCdcTransport(host, "usb1", "Chameleon");
        await transport.ConnectAsync();
        var bytes = Enumerable.Range(0, 40000).Select(i => (byte)i).ToArray();
        await transport.WriteAsync(bytes);
        Assert.Equal(bytes, host.Connection.Written.ToArray());
        Assert.All(host.Connection.WriteSizes, size => Assert.InRange(size, 1, 16384));
    }

    [Fact]
    public async Task SmallReadsPreserveRemainderOfUsbPacket()
    {
        var host = new Host();
        host.Connection.Reads.Enqueue([1, 2, 3, 4, 5]);
        await using var transport = new UsbCdcTransport(host, "usb1", "Chameleon");
        await transport.ConnectAsync();
        var buffer = new byte[2];
        var result = new List<byte>();
        for (var i = 0; i < 3; i++)
            result.AddRange(buffer.Take(await transport.ReadAsync(buffer)));
        Assert.Equal(new byte[] { 1, 2, 3, 4, 5 }, result);
        Assert.Equal(1, host.Connection.ReadCalls);
    }

    [Fact]
    public async Task IdleReadTimesOutWithoutDisconnecting()
    {
        var host = new Host();
        await using var transport = new UsbCdcTransport(host, "usb1", "Chameleon");
        await transport.ConnectAsync();
        Assert.Equal(0, await transport.ReadAsync(new byte[64]));
        Assert.True(transport.IsConnected);
    }

    [Fact]
    public async Task UnplugFailsAndClosesProtocolConnection()
    {
        var host = new Host();
        var unplugged = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var transport = new UsbCdcTransport(host, "usb1", "Chameleon");
        await using var protocol = new ChameleonConnection(transport);
        protocol.Disconnected += _ => unplugged.TrySetResult();
        await protocol.OpenAsync();
        host.Connection.IsAttached = false;
        await unplugged.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(protocol.IsClosed);
        Assert.False(transport.IsConnected);
        await Assert.ThrowsAsync<ChameleonDisconnectedException>(() => protocol.SendAsync(Command.GetAppVersion));
    }

    [Fact]
    public async Task UnplugUnblocksCommandEvenWhenTransportWriteDoesNotReturn()
    {
        var transport = new BlockingWriteTransport();
        await using var protocol = new ChameleonConnection(transport);
        await protocol.OpenAsync();
        var command = protocol.SendAsync(Command.GetAppVersion);
        await transport.WriteStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        transport.Unplug();
        try
        {
            Assert.Same(command, await Task.WhenAny(command, Task.Delay(TimeSpan.FromSeconds(2))));
            await Assert.ThrowsAsync<ChameleonDisconnectedException>(() => command);
        }
        finally { transport.FinishWrite(); }
    }

    [Fact]
    public async Task CommandTimeoutDoesNotWaitForStuckTransportWrite()
    {
        var transport = new BlockingWriteTransport();
        await using var protocol = new ChameleonConnection(transport);
        await protocol.OpenAsync();
        var command = protocol.SendAsync(Command.GetAppVersion, timeoutMs: 100);
        try
        {
            Assert.Same(command, await Task.WhenAny(command, Task.Delay(TimeSpan.FromSeconds(2))));
            await Assert.ThrowsAsync<TimeoutException>(() => command);
        }
        finally { transport.FinishWrite(); }
    }

    [Fact]
    public async Task DisconnectUnblocksCommandBeforeSlowTransportDisposal()
    {
        var transport = new BlockingWriteTransport { HoldDispose = true };
        var protocol = new ChameleonConnection(transport);
        await protocol.OpenAsync();
        var command = protocol.SendAsync(Command.GetAppVersion);
        await transport.WriteStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var disposal = protocol.DisposeAsync().AsTask();
        try
        {
            Assert.Same(command, await Task.WhenAny(command, Task.Delay(TimeSpan.FromSeconds(2))));
            await Assert.ThrowsAsync<ChameleonDisconnectedException>(() => command);
        }
        finally
        {
            transport.FinishWrite();
            transport.FinishDispose();
            await disposal;
        }
    }

    [Fact]
    public async Task CancellationWhileWaitingForWriteLockDoesNotBlockLaterCommands()
    {
        var transport = new FirstWriteBlockedTransport();
        await using var protocol = new ChameleonConnection(transport);
        await protocol.OpenAsync();
        var first = protocol.SendAsync(Command.GetAppVersion);
        await transport.WriteStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

        using var cts = new CancellationTokenSource();
        var cancelled = protocol.SendAsync(Command.GetBatteryInfo, ct: cts.Token);
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled);
        transport.FinishWrite();
        await first.WaitAsync(TimeSpan.FromSeconds(5));
        await protocol.SendAsync(Command.GetDeviceModel).WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task FailedWritesThrowAndDisposeReleasesTheConnectionOnce()
    {
        var host = new Host();
        host.Connection.MaxWrite = -1;
        var transport = new UsbCdcTransport(host, "usb1", "Chameleon");
        await transport.ConnectAsync();
        await Assert.ThrowsAsync<IOException>(() => transport.WriteAsync(new byte[] { 1 }));
        await transport.DisposeAsync();
        await transport.DisposeAsync();
        Assert.Equal(1, host.Connection.Disposals);
        Assert.False(transport.IsConnected);
    }

    [Fact]
    public async Task DeniedPermissionAndCanceledPermissionWaitLeaveNoConnection()
    {
        var host = new Host { Open = _ => throw new UnauthorizedAccessException("Denied") };
        await using var transport = new UsbCdcTransport(host, "usb1", "Chameleon");
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => transport.ConnectAsync());
        Assert.False(transport.IsConnected);

        using var canceled = new CancellationTokenSource();
        host.Open = async ct => { await Task.Delay(Timeout.Infinite, ct); return host.Connection; };
        var pending = transport.ConnectAsync(canceled.Token);
        canceled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        Assert.False(transport.IsConnected);
    }

    [Fact]
    public async Task DisposingWhilePermissionIsPendingCancelsOpen()
    {
        var host = new Host();
        host.Open = async ct => { await Task.Delay(Timeout.Infinite, ct); return host.Connection; };
        var transport = new UsbCdcTransport(host, "usb1", "Chameleon");
        var pending = transport.ConnectAsync();
        await transport.DisposeAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        Assert.False(transport.IsConnected);
    }

    [Fact]
    public async Task CanceledWriteDoesNotSendRemainingBytes()
    {
        var host = new Host();
        using var canceled = new CancellationTokenSource();
        host.Connection.MaxWrite = 1;
        host.Connection.AfterWrite = canceled.Cancel;
        await using var transport = new UsbCdcTransport(host, "usb1", "Chameleon");
        await transport.ConnectAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => transport.WriteAsync(new byte[] { 1, 2, 3 }, canceled.Token));
        Assert.Equal(new byte[] { 1 }, host.Connection.Written);
    }

    [Fact]
    public async Task NextRequestWaitsUntilTheReplyToThePreviousOneIsRead()
    {
        // The firmware resets if a second USB reply comes while the first is still uncollected.
        var host = new Host();
        await using var protocol = new ChameleonConnection(new UsbCdcTransport(host, "usb1", "Chameleon"));
        await protocol.OpenAsync();
        var first = FrameCodec.Encode(Command.GetAppVersion);
        var version = protocol.SendAsync(Command.GetAppVersion);
        var battery = protocol.SendAsync(Command.GetBatteryInfo);
        await Task.Delay(200);
        lock (host.Connection.Written) Assert.Equal(first, host.Connection.Written.ToArray());

        host.Connection.Reads.Enqueue(FrameCodec.Encode(Command.GetAppVersion, [1, 2]));
        await version.WaitAsync(TimeSpan.FromSeconds(5));
        var second = FrameCodec.Encode(Command.GetBatteryInfo);
        for (var i = 0; i < 500; i++)
        {
            lock (host.Connection.Written)
                if (host.Connection.Written.Count == first.Length + second.Length) break;
            await Task.Delay(10);
        }
        lock (host.Connection.Written) Assert.Equal(first.Concat(second), host.Connection.Written);
        host.Connection.Reads.Enqueue(FrameCodec.Encode(Command.GetBatteryInfo, [3]));
        await battery.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task DfuLocatorOpensTheBootloaderPortOnceItAppears()
    {
        var host = new Host { Devices = [new("usb1", "Chameleon", 0x6868, true)] };
        var locator = new UsbCdcDfuLocator(host);
        Assert.Equal(TransportKind.Serial, locator.Kind);
        var target = locator.Prepare(new TransportCandidate(TransportKind.Serial, "usb1", "Chameleon", ""));
        Assert.Null(await target.TryOpenAsync(CancellationToken.None));
        Assert.Equal(0, host.Opens);

        // After the restart the application is gone and the bootloader enumerates with its own USB id.
        host.Devices = [new("usb2", "Chameleon", 0x1915, true, 0x521F)];
        host.Connection.Reads.Enqueue([0x60, SecureDfu.OpPing, 0x01, 0x01, 0xC0]);
        host.Connection.Reads.Enqueue([0x60, SecureDfu.OpMtu, 0x01, 0x83, 0x00, 0xC0]);
        await using var channel = await target.TryOpenAsync(CancellationToken.None);
        Assert.NotNull(channel);
        Assert.Equal(1, host.Opens);
        Assert.Equal((0x83 - 1) / 2 - 1, channel.MaxDataSize);
    }

    private sealed class BlockingWriteTransport : ITransport
    {
        private readonly TaskCompletionSource _write = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _read = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _dispose = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool HoldDispose { get; init; }
        public TaskCompletionSource WriteStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TransportKind Kind => TransportKind.Serial;
        public string DisplayName => "Blocking test transport";
        public bool IsConnected => !_read.Task.IsCompleted;
        public Task ConnectAsync(CancellationToken ct = default) => Task.CompletedTask;
        public Task WriteAsync(ReadOnlyMemory<byte> data, CancellationToken ct = default)
        {
            WriteStarted.TrySetResult();
            return _write.Task;
        }
        public async Task<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            await _read.Task.WaitAsync(ct);
            throw new IOException("Unplugged");
        }
        public void Unplug() => _read.TrySetResult();
        public void FinishWrite() => _write.TrySetResult();
        public void FinishDispose() => _dispose.TrySetResult();
        public async ValueTask DisposeAsync()
        {
            _read.TrySetResult();
            if (HoldDispose) await _dispose.Task;
        }
    }

    private sealed class FirstWriteBlockedTransport : ITransport
    {
        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly Channel<byte[]> _replies = Channel.CreateUnbounded<byte[]>();
        private readonly FrameParser _parser = new();
        private int _writes;
        public TaskCompletionSource WriteStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TransportKind Kind => TransportKind.Serial;
        public string DisplayName => "Blocked first write";
        public bool IsConnected => true;
        public Task ConnectAsync(CancellationToken ct = default) => Task.CompletedTask;
        public async Task WriteAsync(ReadOnlyMemory<byte> data, CancellationToken ct = default)
        {
            if (Interlocked.Increment(ref _writes) == 1)
            {
                WriteStarted.TrySetResult();
                await _release.Task.WaitAsync(ct);
            }
            foreach (var request in _parser.Push(data))
                _replies.Writer.TryWrite(FrameCodec.Encode(request.Command, [], (ushort)Status.Success));
        }
        public async Task<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            var reply = await _replies.Reader.ReadAsync(ct);
            reply.CopyTo(buffer);
            return reply.Length;
        }
        public void FinishWrite() => _release.TrySetResult();
        public ValueTask DisposeAsync()
        {
            _release.TrySetResult();
            return ValueTask.CompletedTask;
        }
    }

    private sealed class Host : IUsbCdcHost
    {
        public IReadOnlyList<UsbCdcDevice> Devices = [];
        public readonly Connection Connection = new();
        public Func<CancellationToken, Task<IUsbCdcConnection>>? Open;
        public int Opens;
        public IReadOnlyList<UsbCdcDevice> GetDevices() => Devices;
        public Task<IUsbCdcConnection> OpenAsync(string id, CancellationToken ct)
        {
            Opens++;
            return Open?.Invoke(ct) ?? Task.FromResult<IUsbCdcConnection>(Connection);
        }
    }

    private sealed class Connection : IUsbCdcConnection
    {
        public bool IsAttached { get; set; } = true;
        public int MaxWrite = int.MaxValue, ReadCalls, Disposals;
        public readonly ConcurrentQueue<byte[]> Reads = new();
        public readonly List<byte> Written = [];
        public readonly List<int> WriteSizes = [];
        public Action? AfterWrite;
        public int Read(byte[] buffer, int timeoutMs)
        {
            ReadCalls++;
            if (!Reads.TryDequeue(out var bytes)) { Thread.Sleep(1); return -1; }
            bytes.CopyTo(buffer, 0);
            return bytes.Length;
        }
        public int Write(byte[] buffer, int offset, int count, int timeoutMs)
        {
            var n = Math.Min(count, MaxWrite);
            lock (Written)
            {
                WriteSizes.Add(count);
                if (n > 0) Written.AddRange(buffer.AsSpan(offset, n).ToArray());
            }
            AfterWrite?.Invoke();
            return n;
        }
        public void Dispose() { IsAttached = false; Disposals++; }
    }
}
