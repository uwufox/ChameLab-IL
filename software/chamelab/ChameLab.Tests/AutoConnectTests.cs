using System;
using System.Collections.Generic;
using System.Reactive.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using ChameLab.Protocol;
using ChameLab.Services;
using ChameLab.Transport;
using ChameLab.ViewModels;
using ReactiveUI;
using ReactiveUI.Primitives;
using Xunit;

namespace ChameLab.Tests;

[Collection(AppSettingsCollection.Name)]
public sealed class AutoConnectTests : IDisposable
{
    private static readonly TransportCandidate Usb1 = new(TransportKind.Serial, "COM3", "Chameleon (COM3)");
    private static readonly TransportCandidate Usb2 = new(TransportKind.Serial, "COM4", "Chameleon (COM4)");
    private static readonly TransportCandidate Ble1 = new(TransportKind.Ble, "11111111-1111-1111-1111-111111111111", "ChameleonUltra");
    private static readonly TransportCandidate Ble2 = new(TransportKind.Ble, "22222222-2222-2222-2222-222222222222", "Other Chameleon");
    private static readonly TransportCandidate Tcp1 = new(TransportKind.Tcp, "127.0.0.1:4321", "tcp:127.0.0.1:4321");

    public AutoConnectTests() => AppSettings.Set("autoConnectDevices", new JsonArray());

    public void Dispose() => AppSettings.Set("autoConnectDevices", new JsonArray());

    [Fact]
    public void SavesBleAndUsbDevicesInSettingsAndIgnoresOtherTransports()
    {
        AutoConnectDevices.Set(Usb1, true);
        AutoConnectDevices.Set(Ble1, true);
        AutoConnectDevices.Set(Tcp1, true);

        Assert.True(AutoConnectDevices.Contains(Usb1));
        Assert.True(AutoConnectDevices.Contains(Ble1));
        Assert.False(AutoConnectDevices.Contains(Tcp1));

        var saved = Assert.IsType<JsonArray>(AppSettings.Get("autoConnectDevices"));
        Assert.Equal(2, saved.Count);
        Assert.Contains(saved, n => n?.GetValue<string>() == "Ble:11111111-1111-1111-1111-111111111111");
        Assert.Contains(saved, n => n?.GetValue<string>() == "Serial:COM3");

        AutoConnectDevices.Set(Usb1, false);
        Assert.False(AutoConnectDevices.Contains(Usb1));
        Assert.True(AutoConnectDevices.Contains(Ble1));
    }

    [Fact]
    public void FindSingleMatch_ReturnsOnlyWhenExactlyOneSavedDeviceIsVisible()
    {
        AutoConnectDevices.Set(Usb1, true);
        AutoConnectDevices.Set(Ble1, true);

        Assert.Null(AutoConnectDevices.FindSingleMatch([]));
        Assert.Null(AutoConnectDevices.FindSingleMatch([Usb2]));
        Assert.Equal(Usb1, AutoConnectDevices.FindSingleMatch([Usb1, Usb2]));
        Assert.Null(AutoConnectDevices.FindSingleMatch([Usb1, Ble1]));
        Assert.Equal(Ble1, AutoConnectDevices.FindSingleMatch([Ble1]));
    }

    [Fact]
    public void ToggleReflectsSelectedDeviceAndPersistsToSettings()
    {
        var scanner = new FakeScanner();
        var device = new DeviceService([scanner]);
        var vm = new ConnectViewModel(device, new DeviceSharingService(device));

        Assert.False(vm.CanAutoConnectSelected);
        Assert.False(vm.AutoConnectSelected);

        vm.Apply([Usb1, Ble1], [TransportKind.Serial, TransportKind.Ble]);
        Assert.Equal(Usb1, vm.Selected);
        Assert.True(vm.CanAutoConnectSelected);
        Assert.False(vm.AutoConnectSelected);

        vm.AutoConnectSelected = true;
        Assert.True(AutoConnectDevices.Contains(Usb1));
        Assert.True(vm.AutoConnectSelected);

        vm.Selected = Ble1;
        Assert.False(vm.AutoConnectSelected);
        Assert.True(AutoConnectDevices.Contains(Usb1));

        vm.Selected = Usb1;
        Assert.True(vm.AutoConnectSelected);

        vm.AutoConnectSelected = false;
        Assert.False(AutoConnectDevices.Contains(Usb1));
    }

    [Fact]
    public async Task AutoConnectsWhenOneSavedDeviceIsSeen_AndWaitsWhenTwoAreVisible()
    {
        AutoConnectDevices.Set(Usb1, true);
        AutoConnectDevices.Set(Ble1, true);

        var serialScanner = new FakeScanner(TransportKind.Serial);
        var bleScanner = new FakeScanner(TransportKind.Ble);
        var device = new DeviceService([serialScanner, bleScanner]);
        var vm = new ConnectViewModel(device, new DeviceSharingService(device));
        try
        {
            vm.StartWatching();
            vm.Apply([Usb1, Ble1], [TransportKind.Serial, TransportKind.Ble]);
            if (vm.ActiveAutoConnectTask is { } t0) await t0;
            Assert.Equal(ConnectionState.Disconnected, device.State);
            Assert.Empty(serialScanner.ConnectAttempts);
            Assert.Empty(bleScanner.ConnectAttempts);

            vm.Apply([Ble1], [TransportKind.Serial, TransportKind.Ble]);
            Assert.NotNull(vm.ActiveAutoConnectTask);
            await vm.ActiveAutoConnectTask!;

            Assert.Equal(ConnectionState.Connected, device.State);
            Assert.Equal(Ble1, device.Candidate);
            Assert.Equal([Ble1.Id], bleScanner.ConnectAttempts);
        }
        finally
        {
            vm.StopWatching();
            await device.DisconnectAsync();
        }
    }

    [Fact]
    public async Task SuppressAutoConnectAfterUserDisconnectUntilManualConnect()
    {
        AutoConnectDevices.Set(Usb1, true);

        var scanner = new FakeScanner();
        var device = new DeviceService([scanner]);
        var vm = new ConnectViewModel(device, new DeviceSharingService(device));
        try
        {
            vm.StartWatching();
            vm.Apply([Usb1], [TransportKind.Serial]);
            await vm.ActiveAutoConnectTask!;
            Assert.Equal(ConnectionState.Connected, device.State);
            Assert.Single(scanner.ConnectAttempts);

            // User clicks Disconnect: auto-connect must stay paused when Connect sees the device again.
            vm.StopWatching();
            vm.SuppressAutoConnect();
            await device.DisconnectAsync();

            vm.StartWatching();
            vm.Apply([Usb1], [TransportKind.Serial]);
            Assert.Equal(ConnectionState.Disconnected, device.State);
            Assert.Single(scanner.ConnectAttempts);

            // User connects manually: suppression is lifted for future appearances.
            vm.Selected = Usb1;
            await ((ReactiveCommand<RxVoid, RxVoid>)vm.ConnectCommand).Execute();
            Assert.Equal(ConnectionState.Connected, device.State);
            Assert.Equal(2, scanner.ConnectAttempts.Count);

            // Simulate an unexpected link drop (not user disconnect): auto-connect works again.
            vm.StopWatching();
            await device.DisconnectAsync();

            vm.StartWatching();
            vm.Apply([Usb1], [TransportKind.Serial]);
            await vm.ActiveAutoConnectTask!;
            Assert.Equal(ConnectionState.Connected, device.State);
            Assert.Equal(3, scanner.ConnectAttempts.Count);
        }
        finally
        {
            vm.StopWatching();
            await device.DisconnectAsync();
        }
    }

    [Theory]
    [InlineData(TransportKind.Serial)]
    [InlineData(TransportKind.Ble)]
    public async Task FailedAutoConnectRetriesWhileDeviceRemainsVisible(TransportKind kind)
    {
        var target = kind == TransportKind.Serial ? Usb1 : Ble1;
        AutoConnectDevices.Set(target, true);

        var scanner = new FakeScanner(kind) { FailConnect = true };
        var device = new DeviceService([scanner]);
        var vm = new ConnectViewModel(device, new DeviceSharingService(device));
        try
        {
            vm.StartWatching();
            vm.Apply([target], [kind]);
            await vm.ActiveAutoConnectTask!;

            Assert.Equal(ConnectionState.Disconnected, device.State);
            Assert.Single(scanner.ConnectAttempts);

            // A new scan must not start another attempt immediately.
            vm.Apply([target], [kind]);
            Assert.Single(scanner.ConnectAttempts);

            scanner.FailConnect = false;
            await Task.Delay(TimeSpan.FromMilliseconds(2200));
            vm.Apply([target], [kind]);
            await vm.ActiveAutoConnectTask!;

            Assert.Equal(ConnectionState.Connected, device.State);
            Assert.Equal(2, scanner.ConnectAttempts.Count);
        }
        finally
        {
            vm.StopWatching();
            await device.DisconnectAsync();
        }
    }

    [Fact]
    public async Task StoppingWatchCancelsFirstAutomaticConnectionAttempt()
    {
        AutoConnectDevices.Set(Usb1, true);
        var scanner = new FakeScanner { BlockConnect = true };
        var device = new DeviceService([scanner]);
        var vm = new ConnectViewModel(device, new DeviceSharingService(device));
        vm.StartWatching();
        vm.Apply([Usb1], [TransportKind.Serial]);
        await scanner.ConnectStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        vm.StopWatching();
        await vm.ActiveAutoConnectTask!.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(ConnectionState.Disconnected, device.State);
    }

    [Fact]
    public async Task DisablingAutoConnectPreventsRetryAfterFailure()
    {
        AutoConnectDevices.Set(Usb1, true);
        var scanner = new FakeScanner { FailConnect = true };
        var device = new DeviceService([scanner]);
        var vm = new ConnectViewModel(device, new DeviceSharingService(device));
        try
        {
            vm.StartWatching();
            vm.Apply([Usb1], [TransportKind.Serial]);
            await vm.ActiveAutoConnectTask!;
            vm.AutoConnectSelected = false;
            scanner.FailConnect = false;
            await Task.Delay(TimeSpan.FromMilliseconds(2200));
            vm.Apply([Usb1], [TransportKind.Serial]);
            Assert.Single(scanner.ConnectAttempts);
            Assert.Equal(ConnectionState.Disconnected, device.State);

            vm.AutoConnectSelected = true;
            await vm.ActiveAutoConnectTask!;
            Assert.Equal(ConnectionState.Connected, device.State);
        }
        finally
        {
            vm.StopWatching();
            await device.DisconnectAsync();
        }
    }

    [Fact]
    public async Task AutomaticConnectionWaitsForBackgroundScanToFinish()
    {
        AutoConnectDevices.Set(Usb1, true);
        var scanner = new SlowScanner();
        var device = new DeviceService([scanner]);
        var vm = new ConnectViewModel(device, new DeviceSharingService(device));
        try
        {
            vm.StartWatching();
            await scanner.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            vm.Apply([Usb1], [TransportKind.Serial]);
            Assert.Empty(scanner.ConnectAttempts);
            scanner.Finish.TrySetResult();
            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (vm.ActiveAutoConnectTask is null && DateTime.UtcNow < deadline) await Task.Delay(10);
            Assert.NotNull(vm.ActiveAutoConnectTask);
            await vm.ActiveAutoConnectTask!.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(ConnectionState.Connected, device.State);
        }
        finally
        {
            scanner.Finish.TrySetResult();
            vm.StopWatching();
            await device.DisconnectAsync();
        }
    }

    [Theory]
    [InlineData(TransportKind.Serial)]
    [InlineData(TransportKind.Ble)]
    public async Task WizardReconnectRequiresThePreviousDeviceToBeEnabled(TransportKind kind)
    {
        var target = kind == TransportKind.Serial ? Usb1 : Ble1;
        var other = kind == TransportKind.Serial ? Usb2 : Ble2;
        var scanner = new FakeScanner(kind);
        var device = new DeviceService([scanner]);
        var vm = new ConnectViewModel(device, new DeviceSharingService(device));
        try
        {
            AutoConnectDevices.Set(other, true);
            vm.StartWatching(target);
            vm.Apply([target], [kind]);
            Assert.Empty(scanner.ConnectAttempts);
            AutoConnectDevices.Set(target, true);
            vm.Apply([other], [kind]);
            Assert.Empty(scanner.ConnectAttempts);
            vm.Apply([other, target], [kind]);
            await vm.ActiveAutoConnectTask!;
            Assert.Equal(ConnectionState.Connected, device.State);
            Assert.Equal(target, device.Candidate);
            Assert.Equal([target.Id], scanner.ConnectAttempts);
            Assert.True(AutoConnectDevices.Contains(target));
        }
        finally
        {
            vm.StopWatching();
            await device.DisconnectAsync();
        }
    }

    [Fact]
    public async Task WizardReconnectRetriesAfterFailureAndRespectsManualDisconnect()
    {
        AutoConnectDevices.Set(Usb1, true);
        var scanner = new FakeScanner { FailConnect = true };
        var device = new DeviceService([scanner]);
        var vm = new ConnectViewModel(device, new DeviceSharingService(device));
        try
        {
            vm.StartWatching(Usb1);
            vm.Apply([Usb1], [TransportKind.Serial]);
            await vm.ActiveAutoConnectTask!;
            Assert.Equal(ConnectionState.Disconnected, device.State);
            vm.Apply([Usb1], [TransportKind.Serial]);
            Assert.Single(scanner.ConnectAttempts);

            scanner.FailConnect = false;
            await Task.Delay(TimeSpan.FromMilliseconds(2200));
            vm.Apply([Usb1], [TransportKind.Serial]);
            await vm.ActiveAutoConnectTask!;
            Assert.Equal(ConnectionState.Connected, device.State);
            Assert.Equal(2, scanner.ConnectAttempts.Count);

            vm.StopWatching();
            vm.SuppressAutoConnect();
            await device.DisconnectAsync();
            vm.StartWatching(Usb1);
            vm.Apply([Usb1], [TransportKind.Serial]);
            Assert.Equal(ConnectionState.Disconnected, device.State);
            Assert.Equal(2, scanner.ConnectAttempts.Count);
        }
        finally
        {
            vm.StopWatching();
            await device.DisconnectAsync();
        }
    }

    [Fact]
    public async Task LeavingWizardCancelsItsPendingReconnect()
    {
        AutoConnectDevices.Set(Usb1, true);
        var scanner = new FakeScanner { BlockConnect = true };
        var device = new DeviceService([scanner]);
        var vm = new ConnectViewModel(device, new DeviceSharingService(device));
        vm.StartWatching(Usb1);
        vm.Apply([Usb1], [TransportKind.Serial]);
        await scanner.ConnectStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        vm.StopWatching();
        await vm.ActiveAutoConnectTask!.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(ConnectionState.Disconnected, device.State);
        vm.Apply([Usb1], [TransportKind.Serial]);
        Assert.Single(scanner.ConnectAttempts);
    }

    [Fact]
    public async Task ManualConnectionDoesNotOverlapAnAutomaticAttempt()
    {
        AutoConnectDevices.Set(Usb1, true);
        var serial = new FakeScanner { BlockConnect = true };
        var tcp = new FakeScanner(TransportKind.Tcp);
        var device = new DeviceService([serial, tcp]);
        var vm = new ConnectViewModel(device, new DeviceSharingService(device));
        vm.StartWatching(Usb1);
        vm.Apply([Usb1], [TransportKind.Serial]);
        await serial.ConnectStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

        await ((ReactiveCommand<RxVoid, RxVoid>)vm.ConnectManualCommand).Execute();
        Assert.Empty(tcp.ConnectAttempts);
        vm.StopWatching();
        await vm.ActiveAutoConnectTask!.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task CancelledBackgroundScanDoesNotStartLaterScanners()
    {
        var blocking = new BlockingScanner();
        var later = new FakeScanner { AutoScan = AutoScan.Poll };
        var device = new DeviceService([blocking, later]);
        using var cts = new CancellationTokenSource();
        var scan = device.ScanAsync(AutoScan.Poll, cts.Token);
        await blocking.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => scan);
        Assert.Equal(0, later.ScanCalls);
    }

    private sealed class BlockingScanner : ITransportScanner
    {
        public TransportKind Kind => TransportKind.Serial;
        public string DisplayName => "Blocking";
        public AutoScan AutoScan => AutoScan.Poll;
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task<IReadOnlyList<TransportCandidate>> ScanAsync(CancellationToken ct = default)
        {
            Started.TrySetResult();
            await Task.Delay(Timeout.Infinite, ct);
            return [];
        }
        public ITransport Create(TransportCandidate candidate) => throw new NotSupportedException();
    }

    private sealed class SlowScanner : ITransportScanner
    {
        private readonly FakeScanner _inner = new();
        public TransportKind Kind => TransportKind.Serial;
        public string DisplayName => "Slow scanner";
        public AutoScan AutoScan => AutoScan.Poll;
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Finish { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public List<string> ConnectAttempts => _inner.ConnectAttempts;
        public async Task<IReadOnlyList<TransportCandidate>> ScanAsync(CancellationToken ct = default)
        {
            Started.TrySetResult();
            await Finish.Task.WaitAsync(ct);
            return [Usb1];
        }
        public ITransport Create(TransportCandidate candidate) => _inner.Create(candidate);
    }

    private sealed class FakeScanner(TransportKind kind = TransportKind.Serial) : ITransportScanner
    {
        public TransportKind Kind => kind;
        public string DisplayName => "Fake";
        public AutoScan AutoScan { get; set; } = AutoScan.Never;
        public int ScanCalls { get; private set; }
        public bool FailConnect { get; set; }
        public bool BlockConnect { get; set; }
        public TaskCompletionSource ConnectStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public List<string> ConnectAttempts { get; } = [];

        public Task<IReadOnlyList<TransportCandidate>> ScanAsync(CancellationToken ct = default)
        {
            ScanCalls++;
            return Task.FromResult<IReadOnlyList<TransportCandidate>>([]);
        }

        public ITransport Create(TransportCandidate candidate)
        {
            ConnectAttempts.Add(candidate.Id);
            return new FakeTransport(candidate, FailConnect, BlockConnect, ConnectStarted);
        }
    }

    private sealed class FakeTransport(TransportCandidate candidate, bool failConnect,
        bool blockConnect, TaskCompletionSource connectStarted) : ITransport
    {
        private readonly Channel<byte[]> _replies = Channel.CreateUnbounded<byte[]>();
        private readonly FrameParser _parser = new();

        public TransportKind Kind => candidate.Kind;
        public string DisplayName => candidate.DisplayName;
        public bool IsConnected { get; private set; }

        public async Task ConnectAsync(CancellationToken ct = default)
        {
            connectStarted.TrySetResult();
            if (blockConnect) await Task.Delay(Timeout.Infinite, ct);
            if (failConnect) throw new InvalidOperationException("Simulated connection failure");
            IsConnected = true;
        }

        public Task WriteAsync(ReadOnlyMemory<byte> data, CancellationToken ct = default)
        {
            foreach (var request in _parser.Push(data))
            {
                byte[] payload = request.Command switch
                {
                    Command.GetAppVersion => [2, 0],
                    Command.GetDeviceModel => [0],
                    Command.GetDeviceChipId => [1, 2, 3, 4, 5, 6, 7, 8],
                    Command.GetDeviceAddress => [1, 2, 3, 4, 5, 6],
                    Command.GetDeviceMode => [(byte)DeviceMode.Tag],
                    _ => [],
                };
                _replies.Writer.TryWrite(FrameCodec.Encode(request.Command, payload, (ushort)Status.Success));
            }
            return Task.CompletedTask;
        }

        public async Task<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            var reply = await _replies.Reader.ReadAsync(ct);
            reply.CopyTo(buffer);
            return reply.Length;
        }

        public ValueTask DisposeAsync()
        {
            IsConnected = false;
            _replies.Writer.TryComplete();
            return ValueTask.CompletedTask;
        }
    }
}
