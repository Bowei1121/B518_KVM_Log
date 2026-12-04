using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace Monitor.Common.Tests;

public class StatusClientTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private static TaskCompletionSource Signal() => new(TaskCreationOptions.RunContinuationsAsynchronously);
    private static async Task Wait(Task task) => await task.WaitAsync(TimeSpan.FromSeconds(8));
    private static void AssertOffline(StatusClient client, CoreSnapshot? original)
    {
        var view = client.View;
        Assert.False(view.Live); Assert.Same(original, view.SuccessfulSnapshot);
        Assert.All(view.Rows, row => { Assert.Equal("未連線", row.State); Assert.Equal("N/A", row.KvmLight); Assert.Equal("#ECEFF1", row.Background); Assert.Null(row.Current); });
    }
    [Fact]
    public async Task RequestsUseOnlyAllowedCommonFieldsAndUniqueIds()
    {
        await using var core = new FakeCore(); await using var client = new StatusClient(core.Settings);
        Assert.True(await client.PollOnceAsync()); Assert.True(await client.TestConnectionAsync()); Assert.True(await client.PollOnceAsync());
        var ids = new HashSet<string>();
        foreach (var (_, bytes) in core.Transcript)
        {
            Assert.All(bytes, b => Assert.InRange((int)b, 0, 127));
            var req = JsonNode.Parse(bytes)!.AsObject();
            Assert.Equal(new[] { "cmd", "device", "protocol_version", "req_id" }, req.Select(p => p.Key).OrderBy(k => k).ToArray());
            Assert.Equal("1.0", req["protocol_version"]!.GetValue<string>()); Assert.Equal("", req["device"]!.GetValue<string>());
            Assert.Contains(req["cmd"]!.GetValue<string>(), new[] { "ping", "core_status" });
            var id = req["req_id"]!.GetValue<string>(); Assert.InRange(id.Length, 1, 64); Assert.True(ids.Add(id));
        }
        Assert.Throws<ArgumentException>(() => StatusProtocol.Request("status", "id"));
    }
    [Fact]
    public async Task RequestsAreUtf8WithoutBomAndLfTerminated()
    {
        await using var core = new FakeCore(); await using var client = new StatusClient(core.Settings);
        Assert.True(await client.PollOnceAsync());
        var bytes = Assert.Single(core.Transcript).Bytes;
        Assert.Equal((byte)'{', bytes[0]); Assert.Equal(10, bytes[^1]); Assert.DoesNotContain((byte)13, bytes);
        Assert.Equal(bytes, new UTF8Encoding(false, true).GetBytes(Encoding.UTF8.GetString(bytes)));
    }
    [Fact]
    public async Task FragmentedReplyIsAppliedOnlyAfterLf()
    {
        await using var core = new FakeCore(); var fragment = Signal(); var release = Signal();
        core.Reply = async (req, stream, token) =>
        {
            var bytes = FakeCore.Bytes(FakeCore.Envelope(req));
            foreach (var b in bytes[..^1]) await stream.WriteAsync(new[] { b }, token);
            fragment.SetResult(); await release.Task.WaitAsync(token); await stream.WriteAsync(bytes.AsMemory(bytes.Length - 1), token);
        };
        await using var client = new StatusClient(core.Settings); var pending = client.PollOnceAsync();
        await Wait(fragment.Task); Assert.Null(client.View.SuccessfulSnapshot); release.SetResult(); Assert.True(await pending);
    }
    [Theory]
    [InlineData("duplicate")][InlineData("foreign")][InlineData("partial")]
    public async Task CoalescedReplyLinesAreFramedAndValidatedIndividually(string mode)
    {
        await using var core = new FakeCore();
        core.Reply = async (req, stream, token) =>
        {
            var first = FakeCore.Bytes(FakeCore.Envelope(req)); var extra = FakeCore.Envelope(req);
            if (mode == "foreign") extra["req_id"] = "old-id";
            var tail = mode == "partial" ? Encoding.UTF8.GetBytes("{\"req_id\":") : FakeCore.Bytes(extra);
            await stream.WriteAsync(first.Concat(tail).ToArray(), token);
        };
        await using var client = new StatusClient(core.Settings);
        Assert.False(await client.PollOnceAsync()); Assert.Null(client.View.SuccessfulSnapshot);
        core.Reply = async (req, stream, token) => await FakeCore.Send(stream, FakeCore.Envelope(req), token);
        Assert.True(await client.PollOnceAsync()); Assert.Equal(2, core.Connections);
    }
    [Theory][InlineData("\n")][InlineData("{\"partial\":true}")]
    public async Task PartialLineEofAndEmptyLineInvalidateConnection(string text)
    {
        await using var core = new FakeCore();
        core.Reply = async (_, stream, token) => { await stream.WriteAsync(Encoding.UTF8.GetBytes(text), token); stream.Close(); };
        await using var client = new StatusClient(core.Settings); Assert.False(await client.PollOnceAsync()); AssertOffline(client, null);
    }
    [Theory][InlineData("req_id", "old")][InlineData("device", "DFU-01")][InlineData("cmd", "ping")][InlineData("protocol_version", "2.0")]
    public async Task MismatchedEnvelopeNeverUpdatesSuccessfulSnapshot(string field, string value)
    {
        await using var core = new FakeCore(); await using var client = new StatusClient(core.Settings);
        Assert.True(await client.PollOnceAsync()); var original = client.View.SuccessfulSnapshot; var at = client.View.SuccessfulAt;
        core.Reply = async (req, stream, token) => { var reply = FakeCore.Envelope(req); reply[field] = value; await FakeCore.Send(stream, reply, token); };
        Assert.False(await client.PollOnceAsync()); AssertOffline(client, original); Assert.Equal(at, client.View.SuccessfulAt);
    }
    [Theory][InlineData("json")][InlineData("utf8")][InlineData("missing")][InlineData("type")][InlineData("station")]
    public async Task MalformedReplyNeverUpdatesSuccessfulSnapshot(string mode)
    {
        await using var core = new FakeCore(); await using var client = new StatusClient(core.Settings);
        Assert.True(await client.PollOnceAsync()); var original = client.View.SuccessfulSnapshot;
        core.Reply = async (req, stream, token) =>
        {
            var reply = FakeCore.Envelope(req);
            if (mode == "missing") reply.Remove("elapsed_sec");
            if (mode == "type") reply["message"] = false;
            if (mode == "station") reply["data"]!["stations"]![0]!["is_frozen"] = "true";
            var bytes = mode == "json" ? Encoding.UTF8.GetBytes("{bad}\n") : mode == "utf8" ? new byte[] { 0xFF, 10 } : FakeCore.Bytes(reply);
            await stream.WriteAsync(bytes, token);
        };
        Assert.False(await client.PollOnceAsync()); AssertOffline(client, original);
    }
    [Fact]
    public async Task EnvelopeStatusWinsOverPayloadStatusAndMessage()
    {
        await using var core = new FakeCore(); await using var client = new StatusClient(core.Settings);
        core.Reply = async (req, stream, token) => { var reply = FakeCore.Envelope(req); reply["message"] = "error timeout stopped"; await FakeCore.Send(stream, reply, token); };
        Assert.True(await client.PollOnceAsync()); var original = client.View.SuccessfulSnapshot;
        core.Reply = async (req, stream, token) => { var reply = FakeCore.Envelope(req); reply["status"] = "error"; reply["error"] = "internal_error"; reply["message"] = "running ok"; await FakeCore.Send(stream, reply, token); };
        Assert.False(await client.PollOnceAsync()); AssertOffline(client, original);
    }
    [Theory][InlineData("timeout", "timeout")][InlineData("unknown", "")][InlineData("ok", "internal_error")][InlineData("error", "")]
    public async Task NonOkAndInconsistentErrorRepliesAreRejected(string status, string error)
    {
        await using var core = new FakeCore();
        core.Reply = async (req, stream, token) => { var reply = FakeCore.Envelope(req); reply["status"] = status; reply["error"] = error; await FakeCore.Send(stream, reply, token); };
        await using var client = new StatusClient(core.Settings); Assert.False(await client.PollOnceAsync()); AssertOffline(client, null);
    }
    [Theory][InlineData("server_shutting_down")][InlineData("internal_error")][InlineData("other")][InlineData("eof")][InlineData("timeout")][InlineData("cancel")][InlineData("mismatch")][InlineData("malformed")]
    public async Task EveryCoreFailureMakesAllKnownRowsOfflineWithNaLights(string failure)
    {
        await using var core = new FakeCore(); await using var client = new StatusClient(core.Settings);
        Assert.True(await client.PollOnceAsync()); Assert.Equal("Frame frozen", Assert.Single(client.View.Rows).State);
        var original = client.View.SuccessfulSnapshot; var started = Signal();
        core.Reply = async (req, stream, token) =>
        {
            started.TrySetResult();
            if (failure is "timeout" or "cancel") { await Task.Delay(Timeout.Infinite, token); return; }
            if (failure == "eof") { stream.Close(); return; }
            if (failure == "malformed") { await stream.WriteAsync(Encoding.UTF8.GetBytes("invalid\n"), token); return; }
            var reply = FakeCore.Envelope(req);
            if (failure == "mismatch") reply["req_id"] = "foreign";
            else { reply["status"] = "error"; reply["error"] = failure; }
            await FakeCore.Send(stream, reply, token);
        };
        using var cancellation = new CancellationTokenSource(); var request = client.PollOnceAsync(cancellation.Token);
        await Wait(started.Task); if (failure == "cancel") cancellation.Cancel();
        Assert.False(await request); AssertOffline(client, original);
        Assert.Equal("Core 未啟動", client.View.Banner);
    }
    [Fact]
    public async Task PingSuccessDoesNotRestoreLiveDeviceState()
    {
        await using var core = new FakeCore(); await using var client = new StatusClient(core.Settings);
        Assert.True(await client.PollOnceAsync()); var snapshot = client.View.SuccessfulSnapshot;
        using var cancel = new CancellationTokenSource(); cancel.Cancel(); Assert.False(await client.PollOnceAsync(cancel.Token));
        Assert.True(await client.TestConnectionAsync()); AssertOffline(client, snapshot);
    }
    [Fact]
    public async Task InitialUnavailableStateHasNoInventedDevices()
    {
        await using var core = new FakeCore(); await using var client = new StatusClient(core.Settings);
        Assert.Empty(client.View.Rows); Assert.Null(client.View.SuccessfulSnapshot); Assert.Equal("⚠ 未連上服務", client.View.Banner);
        var reservation = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        reservation.Start(); var port = ((System.Net.IPEndPoint)reservation.LocalEndpoint).Port; reservation.Stop();
        await using var unavailable = new StatusClient(new CoreSettings("127.0.0.1", port));
        Assert.False(await unavailable.PollOnceAsync()); Assert.Empty(unavailable.View.Rows);
        Assert.Null(unavailable.View.SuccessfulSnapshot); Assert.NotNull(unavailable.View.Error);
    }
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = DateTimeOffset.UnixEpoch;
        public TimeSpan WallOffset;
        public override DateTimeOffset GetUtcNow() => Now + WallOffset;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => (Now - DateTimeOffset.UnixEpoch).Ticks;
        private ManualTimer? timer;
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
            => timer = new ManualTimer(callback, state);
        public void Tick() => timer?.Fire();
        private sealed class ManualTimer(TimerCallback callback, object? state) : ITimer
        {
            private bool disposed;
            public void Fire() { if (!disposed) callback(state); }
            public bool Change(TimeSpan dueTime, TimeSpan period) => !disposed;
            public void Dispose() => disposed = true;
            public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
        }
    }
    [Fact]
    public async Task CoreIndicatorUsesThirtySecondGraceAndOverOneHundredTwentySecondRedThreshold()
    {
        var clock = new Clock(); await using var client = new StatusClient(new CoreSettings(), clock);
        clock.WallOffset = TimeSpan.FromDays(3);
        foreach (var (seconds, expected) in new[] { (0, "starting"), (29, "starting"), (30, "waiting"), (120, "waiting"), (121, "stopped_long") })
        { clock.Now = DateTimeOffset.UnixEpoch.AddSeconds(seconds); Assert.Equal(expected, client.View.Indicator); }
    }
    [Fact]
    public void ProductionPollingAndIoTimeoutsMatchTkParameters()
    {
        Assert.Equal(TimeSpan.FromSeconds(1.5), StatusClient.PollInterval);
        Assert.Equal(TimeSpan.FromSeconds(2), StatusClient.ConnectTimeout); Assert.Equal(TimeSpan.FromSeconds(2), StatusClient.IoTimeout);
    }
    [Theory][InlineData(0)][InlineData(8)][InlineData(3)]
    public async Task EmptyEightAndVariableStationListsFollowCoreExactly(int count)
    {
        await using var core = new FakeCore(); core.Reply = async (req, stream, token) => await FakeCore.Send(stream, FakeCore.Envelope(req, FakeCore.Data(count)), token);
        await using var client = new StatusClient(core.Settings); Assert.True(await client.PollOnceAsync()); Assert.Equal(count, client.View.Rows.Count);
        Assert.Equal(count == 8 ? Enumerable.Range(1,6).Select(i => $"DFU-{i:00}").Concat(new[] { "FCT-01", "BT-01" }) : Enumerable.Range(1, count).Select(i => $"DFU-{i:00}"), client.View.Rows.Select(row => row.Device));
    }
    [Fact]
    public async Task NullableRetryAndUnreadReadingFieldsRemainUnknown()
    {
        await using var core = new FakeCore(); await using var client = new StatusClient(core.Settings); Assert.True(await client.PollOnceAsync());
        var row = Assert.Single(client.View.SuccessfulSnapshot!.Stations);
        foreach (var key in new[] { "retry_in_sec", "first_fail_at", "last_connect_error", "frame_size", "picture_scale", "cell_px", "last_reading", "frame_colorspace", "decode_colorspace" }) Assert.Equal(JsonValueKind.Null, row.GetProperty(key).ValueKind);
        Assert.Equal(JsonValueKind.Null, row.GetProperty("readable_ratio").GetProperty("ratio").ValueKind);
        Assert.Equal(0, row.GetProperty("readable_ratio").GetProperty("samples").GetInt32());
    }
    [Fact]
    public async Task StationFlagsRemainIndependentOfStatusText()
    {
        await using var core = new FakeCore(); await using var client = new StatusClient(core.Settings); Assert.True(await client.PollOnceAsync());
        var row = Assert.Single(client.View.Rows); Assert.Equal("Frame frozen", row.State); Assert.Equal("Offline", row.KvmLight);
        var raw = row.Current!.Value; Assert.Equal("BUSY", raw.GetProperty("status").GetString());
        foreach (var key in new[] { "is_busy", "is_frozen", "is_heartbeat_stopped", "is_heartbeat_not_found" }) Assert.True(raw.GetProperty(key).GetBoolean());
    }
    [Fact]
    public async Task EightDevicesUseOneStatusConnection()
    {
        await using var core = new FakeCore(); core.Reply = async (req, stream, token) => await FakeCore.Send(stream, FakeCore.Envelope(req, FakeCore.Data(8)), token);
        await using var client = new StatusClient(core.Settings); Assert.True(await client.PollOnceAsync()); Assert.Equal(8, client.View.Rows.Count);
        Assert.Equal(1, core.Connections); Assert.Single(core.Transcript);
    }
    [Fact]
    public async Task PollingAndManualActionsShareOneSerializedStatusChannel()
    {
        await using var core = new FakeCore(); var entered = Signal(); var release = Signal();
        core.Reply = async (req, stream, token) => { entered.TrySetResult(); await release.Task.WaitAsync(token); await FakeCore.Send(stream, FakeCore.Envelope(req), token); };
        await using var client = new StatusClient(core.Settings); var pending = client.PollOnceAsync(); await Wait(entered.Task);
        Assert.False(await client.PollOnceAsync()); Assert.False(await client.TestConnectionAsync());
        Assert.Single(core.Transcript); Assert.Equal(1, core.Connections);
        var reconnect = client.ReconnectAsync(); release.TrySetResult(); await pending; Assert.True(await reconnect);
        Assert.Equal(2, core.Connections);
        Assert.All(core.Transcript, item => Assert.Equal("core_status", JsonNode.Parse(item.Bytes)!["cmd"]!.GetValue<string>()));
    }
    [Fact]
    public async Task PollingSkipsBusyTicksWithoutQueuingRequests()
    {
        await using var core = new FakeCore(); var entered = Signal(); var release = Signal(); var next = Signal();
        var count = 0;
        core.Reply = async (req, stream, token) =>
        {
            if (Interlocked.Increment(ref count) == 1) { entered.SetResult(); await release.Task.WaitAsync(token); }
            else if (Volatile.Read(ref count) >= 3) next.TrySetResult();
            await FakeCore.Send(stream, FakeCore.Envelope(req), token);
        };
        var clock = new Clock(); var applied = Signal();
        await using var client = new StatusClient(core.Settings, clock);
        client.Changed += view => { if (view.Live) applied.TrySetResult(); };
        client.Start(); await Wait(entered.Task);
        for (var i = 0; i < 5; i++) clock.Tick();
        Assert.Single(core.Transcript);
        release.SetResult(); await Wait(applied.Task);
        // A new explicit request provides a public synchronization barrier after the old channel releases.
        await Wait(Task.Run(async () => { while (!await client.TestConnectionAsync()) await Task.Yield(); }));
        Assert.Equal(2, core.Transcript.Count);
        clock.Tick(); await Wait(next.Task);
        Assert.All(core.Transcript, item => Assert.Contains(JsonNode.Parse(item.Bytes)!["cmd"]!.GetValue<string>(), new[] { "ping", "core_status" }));
    }
    [Fact]
    public async Task LateReplyFromCancelledConnectionCannotOverwriteNewSnapshot()
    {
        await using var core = new FakeCore(); var entered = Signal(); var release = Signal(); var lateAttempted = Signal(); var index = 0;
        core.Reply = async (req, stream, token) =>
        {
            if (Interlocked.Increment(ref index) == 1)
            {
                entered.SetResult(); await release.Task.WaitAsync(token);
                try { await FakeCore.Send(stream, FakeCore.Envelope(req, FakeCore.Data(8, 999)), token); }
                finally { lateAttempted.TrySetResult(); }
            }
            else await FakeCore.Send(stream, FakeCore.Envelope(req, FakeCore.Data(3, 1)), token);
        };
        await using var client = new StatusClient(core.Settings); var old = client.PollOnceAsync(); await Wait(entered.Task);
        Assert.True(await client.ReconnectAsync()); Assert.False(await old);
        var fresh = client.View.SuccessfulSnapshot;
        release.SetResult(); await Wait(lateAttempted.Task);
        Assert.Same(fresh, client.View.SuccessfulSnapshot); Assert.Equal(3, client.View.Rows.Count); Assert.Equal(1, fresh!.Uptime);
    }
    [Fact]
    public async Task ReconnectWhileOldPollIsBlockedSendsFreshStatusForTwentyRounds()
    {
        for (var round = 0; round < 20; round++)
        {
            await using var core = new FakeCore(); var entered = Signal(); var release = Signal(); var freshReceived = Signal();
            var requests = 0;
            core.Reply = async (req, stream, token) =>
            {
                if (Interlocked.Increment(ref requests) == 1)
                {
                    entered.TrySetResult(); await release.Task.WaitAsync(token);
                }
                else freshReceived.TrySetResult();
                await FakeCore.Send(stream, FakeCore.Envelope(req), token);
            };
            await using var client = new StatusClient(core.Settings);
            var old = client.PollOnceAsync(); await Wait(entered.Task);
            try
            {
                var reconnect = client.ReconnectAsync();
                await Wait(reconnect); Assert.True(await reconnect);
                await Wait(old); Assert.False(await old); await Wait(freshReceived.Task);
                var transcript = core.Transcript.ToArray(); Assert.Equal(2, transcript.Length);
                Assert.NotEqual(transcript[0].Socket, transcript[1].Socket);
                Assert.All(transcript, item => Assert.Equal("core_status", JsonNode.Parse(item.Bytes)!["cmd"]!.GetValue<string>()));
                Assert.True(client.View.Live);
            }
            finally { release.TrySetResult(); }
        }
    }
    [Fact]
    public async Task CancelledPollWithoutChannelDoesNotInterruptLiveRequest()
    {
        await using var core = new FakeCore(); var entered = Signal(); var release = Signal(); var requests = 0;
        core.Reply = async (req, stream, token) =>
        {
            if (Interlocked.Increment(ref requests) == 2)
            {
                entered.TrySetResult(); await release.Task.WaitAsync(token);
            }
            await FakeCore.Send(stream, FakeCore.Envelope(req), token);
        };
        await using var client = new StatusClient(core.Settings);
        Assert.True(await client.PollOnceAsync()); var snapshot = client.View.SuccessfulSnapshot;
        var pending = client.PollOnceAsync(); await Wait(entered.Task);
        using var cancelled = new CancellationTokenSource(); cancelled.Cancel();
        try
        {
            Assert.False(await client.PollOnceAsync(cancelled.Token));
            Assert.True(client.View.Live); Assert.Same(snapshot, client.View.SuccessfulSnapshot);
        }
        finally { release.TrySetResult(); }
        await Wait(pending); Assert.True(await pending); Assert.True(client.View.Live);
        Assert.True(await client.PollOnceAsync()); Assert.True(client.View.Live);
        Assert.Equal(1, core.Connections); Assert.Equal(3, core.Transcript.Count);
        Assert.Single(core.Transcript.Select(item => item.Socket).Distinct());
    }
    [Fact]
    public async Task ReconnectUsesFreshSocketAndFreshCoreStatus()
    {
        await using var core = new FakeCore(); await using var client = new StatusClient(core.Settings);
        Assert.True(await client.PollOnceAsync()); var first = client.View.SuccessfulSnapshot;
        Assert.True(await client.ReconnectAsync()); Assert.NotSame(first, client.View.SuccessfulSnapshot);
        Assert.Equal(2, core.Connections); Assert.Equal(2, core.Transcript.Select(item => item.Socket).Distinct().Count());
    }
    [Fact]
    public async Task RecoveryAndLowerUptimeReportCoreRestartWithoutRepairClaims()
    {
        await using var core = new FakeCore(); var uptime = 100.0;
        core.Reply = async (req, stream, token) => await FakeCore.Send(stream, FakeCore.Envelope(req, FakeCore.Data(1, uptime)), token);
        var logs = new List<string>(); await using var client = new StatusClient(core.Settings, log: logs.Add);
        Assert.True(await client.PollOnceAsync()); Assert.False(client.View.CoreRestarted);
        uptime = 1; Assert.True(await client.PollOnceAsync()); Assert.True(client.View.CoreRestarted);
        uptime = 2; Assert.True(await client.PollOnceAsync()); Assert.False(client.View.CoreRestarted);
        Assert.True(await client.ReconnectAsync()); Assert.True(client.View.CoreRestarted);
        Assert.DoesNotContain(logs, text => text.Contains("已修復") || text.Contains("異常已解除"));
    }
    [Fact]
    public async Task ClosingCancelsPendingIoAndStopsFurtherTraffic()
    {
        await using var core = new FakeCore(); var entered = Signal();
        core.Reply = async (_, _, token) => { entered.TrySetResult(); await Task.Delay(Timeout.Infinite, token); };
        var clock = new Clock(); var client = new StatusClient(core.Settings, clock); client.Start(); await Wait(entered.Task);
        await Wait(client.DisposeAsync().AsTask()); var count = core.Transcript.Count;
        Assert.False(await client.PollOnceAsync()); Assert.False(await client.TestConnectionAsync());
        clock.Tick(); Assert.Equal(count, core.Transcript.Count);
    }
    [Fact]
    public async Task ClosingClientLeavesFakeCoreServingOtherClients()
    {
        await using var core = new FakeCore(); var first = new StatusClient(core.Settings); await using var other = new StatusClient(core.Settings);
        Assert.True(await first.PollOnceAsync()); Assert.True(await other.PollOnceAsync()); await first.DisposeAsync();
        Assert.True(await other.PollOnceAsync()); Assert.Equal(2, core.Connections);
    }
    [Fact]
    public async Task TrafficContainsOnlyScheduledCoreStatusAndExplicitPing()
    {
        await using var core = new FakeCore(); var second = Signal(); var applied = Signal(); var statuses = 0;
        core.Reply = async (req, stream, token) =>
        {
            await FakeCore.Send(stream, FakeCore.Envelope(req), token);
            if (req["cmd"]!.GetValue<string>() == "core_status" && Interlocked.Increment(ref statuses) == 2) second.TrySetResult();
        };
        var clock = new Clock(); var client = new StatusClient(core.Settings, clock);
        client.Changed += view => { if (view.Live && Volatile.Read(ref statuses) >= 2) applied.TrySetResult(); };
        var first = Signal(); client.Changed += view => { if (view.Live) first.TrySetResult(); };
        client.Start(); await Wait(first.Task);
        // Explicit ping is a channel-release barrier; only the clock tick may request the second status.
        await Wait(Task.Run(async () => { while (!await client.TestConnectionAsync()) await Task.Yield(); }));
        Assert.Equal(1, Volatile.Read(ref statuses));
        clock.Tick(); await Wait(second.Task); await Wait(applied.Task);
        Assert.True(await client.ReconnectAsync()); await client.DisposeAsync();
        var transcript = core.Transcript.ToArray();
        foreach (var entry in core.WireTranscript) output.WriteLine(JsonSerializer.Serialize(entry));
        Assert.Equal(1, transcript.Count(item => JsonNode.Parse(item.Bytes)!["cmd"]!.GetValue<string>() == "ping"));
        Assert.All(transcript, item =>
        {
            var request = JsonNode.Parse(item.Bytes)!;
            Assert.Contains(request["cmd"]!.GetValue<string>(), new[] { "core_status", "ping" }); Assert.Equal("", request["device"]!.GetValue<string>());
        });
        Assert.Equal(transcript.Length, transcript.Select(item => JsonNode.Parse(item.Bytes)!["req_id"]!.GetValue<string>()).Distinct().Count());
        Assert.Equal(2, core.Connections);
    }
    [Fact]
    public async Task PythonCoreSamplesRoundTripThroughLoopback()
    {
        var file = Path.Combine(AppContext.BaseDirectory, "Fixtures", "python-core.json");
        Assert.True(File.Exists(file), "Run capture_core_samples.py before testing Python Core compatibility.");
        var fixture = JsonNode.Parse(await File.ReadAllTextAsync(file))!.AsObject();
        Assert.Equal("Python TcpJsonServer loopback", fixture["source"]!.GetValue<string>());
        Assert.NotEmpty(fixture["commit"]!.GetValue<string>());
        foreach (var record in fixture["records"]!.AsArray())
        {
            var capturedRequest = record!["request"]!;
            var capturedReply = record["response"]!.AsObject();
            var command = capturedRequest["cmd"]!.GetValue<string>();
            await using var core = new FakeCore();
            core.Reply = async (request, stream, token) =>
            {
                var reply = (JsonObject)capturedReply.DeepClone();
                reply["req_id"] = request["req_id"]!.DeepClone();
                await FakeCore.Send(stream, reply, token);
            };
            await using var client = new StatusClient(core.Settings);
            var result = command == "ping" ? await client.TestConnectionAsync() : await client.PollOnceAsync();
            Assert.Equal(capturedReply["status"]!.GetValue<string>() == "ok", result);
            if (result && command == "core_status")
                Assert.Equal(capturedReply["data"]!["stations"]!.AsArray().Count, client.View.Rows.Count);
        }
    }
    [Fact]
    public void UnexpectedExceptionIsWrittenToClientLogWithStackTrace()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            var paths = new ClientPaths(root); var storage = new ClientStorage(paths);
            try { throw new InvalidOperationException("synthetic UI boundary"); }
            catch (Exception e) { ExceptionLogging.Record(e, storage.Log, failure => Assert.Fail(failure)); }
            var text = File.ReadAllText(paths.LogFile);
            Assert.Contains("System.InvalidOperationException", text); Assert.Contains("synthetic UI boundary", text);
            Assert.Contains(nameof(UnexpectedExceptionIsWrittenToClientLogWithStackTrace), text);
        }
        finally { Directory.Delete(root, true); }
    }
    [Fact]
    public void ExceptionLogFailureIsReportedWithoutRecursiveLogging()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")); File.WriteAllText(root, "blocks directory");
        try
        {
            var paths = new ClientPaths(root); var storage = new ClientStorage(paths); string? reported = null; var calls = 0;
            ExceptionLogging.Record(new IOException("original"), text => { calls++; return storage.Log(text); }, text => reported = text);
            Assert.Equal(1, calls); Assert.NotNull(reported); Assert.Contains(paths.LogFile, reported); Assert.Contains("原因", reported);
        }
        finally { File.Delete(root); }
    }
    [Fact]
    public async Task DuplicateFailuresLogOnceAndChangedReasonLogsAgainOutsideStateLock()
    {
        await using var core = new FakeCore(); var reason="internal_error";
        core.Reply=async(req,stream,token)=> { var reply=FakeCore.Envelope(req); reply["status"]="error"; reply["error"]=reason; await FakeCore.Send(stream,reply,token); };
        var logs=new List<string>(); StatusClient? client=null;
        client=new StatusClient(core.Settings,log:message=> {
            // Reading View from another thread must finish while the logger is executing.
            Assert.True(Task.Run(()=>client!.View).Wait(TimeSpan.FromSeconds(1)));
            logs.Add(message);
        });
        await using var cleanup=client;
        Assert.False(await client.PollOnceAsync()); Assert.False(await client.PollOnceAsync()); Assert.Single(logs);
        reason="server_shutting_down"; Assert.False(await client.PollOnceAsync()); Assert.Equal(2,logs.Count);
    }
    [Fact]
    public async Task NoticeSurvivesNextPollExpiresMonotonicallyAndManualReconnectIsRecovery()
    {
        await using var core=new FakeCore(); var clock=new Clock(); double uptime=100;
        core.Reply=async(req,stream,token)=>await FakeCore.Send(stream,FakeCore.Envelope(req,FakeCore.Data(1,uptime)),token);
        await using var client=new StatusClient(core.Settings,clock);
        Assert.True(await client.PollOnceAsync()); uptime=1; Assert.True(await client.PollOnceAsync()); Assert.Equal("restart",client.RecentEvent);
        clock.Now=clock.Now.AddSeconds(1.5); uptime=2; Assert.True(await client.PollOnceAsync()); Assert.Equal("restart",client.RecentEvent);
        clock.Now=clock.Now.Add(StatusClient.NoticeDuration); Assert.Null(client.RecentEvent);
        uptime=3; Assert.True(await client.ReconnectAsync()); Assert.Equal("recovery",client.RecentEvent);
    }
    [Fact]
    public async Task RestartLogsDetectionTimeOnceWhileNoticeRemainsAndRecoveryDoesNotLog()
    {
        await using var core = new FakeCore();
        var clock = new Clock { Now = new DateTimeOffset(2026, 12, 3, 15, 49, 0, TimeSpan.Zero) };
        double uptime = 100;
        core.Reply = async (req, stream, token) =>
            await FakeCore.Send(stream, FakeCore.Envelope(req, FakeCore.Data(1, uptime)), token);
        var logs = new List<string>();
        StatusClient? client = null;
        client = new StatusClient(core.Settings, clock, message =>
        {
            // Logging must not hold the state lock.
            if (!Task.Run(() => client!.View).Wait(TimeSpan.FromSeconds(1)))
                logs.Add("State lock held during logging");
            logs.Add(message);
        });
        await using var cleanup = client;
        Assert.Equal(TimeSpan.FromSeconds(15), StatusClient.NoticeDuration);
        Assert.True(await client.PollOnceAsync());
        Assert.Empty(logs);
        uptime = 1;
        Assert.True(await client.PollOnceAsync());
        Assert.Equal("restart", client.RecentEvent);
        Assert.Equal($"Core restart detected at {clock.Now:O}", Assert.Single(logs));
        clock.Now = clock.Now.AddSeconds(14.999);
        uptime = 16;
        Assert.True(await client.PollOnceAsync());
        Assert.Equal("restart", client.RecentEvent);
        Assert.Single(logs);
        clock.Now = clock.Now.AddMilliseconds(1);
        Assert.Null(client.RecentEvent);
        uptime = 17;
        Assert.True(await client.ReconnectAsync());
        Assert.Equal("recovery", client.RecentEvent);
        Assert.Single(logs);
        using (var cancellation = new CancellationTokenSource())
        {
            cancellation.Cancel();
            Assert.False(await client.PollOnceAsync(cancellation.Token));
        }
        uptime = 18;
        Assert.True(await client.PollOnceAsync());
        Assert.Equal("recovery", client.RecentEvent);
        Assert.Single(logs);
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SecondRestartLogsAfterNoticeExpiresOrDisconnect(bool disconnect)
    {
        await using var core = new FakeCore();
        var clock = new Clock();
        double uptime = 100;
        bool drop = false;
        core.Reply = async (req, stream, token) =>
        {
            if (drop) { stream.Close(); return; }
            await FakeCore.Send(stream, FakeCore.Envelope(req, FakeCore.Data(1, uptime)), token);
        };
        var logs = new List<string>();
        await using var client = new StatusClient(core.Settings, clock, logs.Add);
        Assert.True(await client.PollOnceAsync());
        uptime = 10;
        Assert.True(await client.PollOnceAsync());
        var first = $"Core restart detected at {clock.Now:O}";
        Assert.Equal(first, Assert.Single(logs));
        clock.Now = clock.Now.AddSeconds(disconnect ? 1 : 15);
        if (disconnect)
        {
            drop = true;
            Assert.False(await client.PollOnceAsync());
            Assert.False(client.View.Live);
            drop = false;
        }
        else Assert.Null(client.RecentEvent);
        uptime = 1;
        Assert.True(await client.PollOnceAsync());
        Assert.Equal("restart", client.RecentEvent);
        Assert.Equal(new[] { first, $"Core restart detected at {clock.Now:O}" },
            logs.Where(line => line.StartsWith("Core restart detected at")));
        uptime = 2;
        Assert.True(await client.PollOnceAsync());
        uptime = 3;
        Assert.True(await client.ReconnectAsync());
        Assert.Equal("recovery", client.RecentEvent);
        Assert.Equal(2, logs.Count(line => line.StartsWith("Core restart detected at")));
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("null")]
    [InlineData("\"invalid\"")]
    [InlineData("true")]
    [InlineData("{}")]
    [InlineData("1e999")]
    public async Task InvalidUptimePreservesSuccessfulSnapshotAndNeverLogsRestart(string value)
    {
        await using var core = new FakeCore();
        var logs = new List<string>();
        var clock = new Clock();
        await using var client = new StatusClient(core.Settings, clock, logs.Add);
        Assert.True(await client.PollOnceAsync());
        var original = client.View.SuccessfulSnapshot;
        var at = client.View.SuccessfulAt;
        core.Reply = async (req, stream, token) =>
        {
            var data = FakeCore.Data();
            if (value == "missing") data.Remove("uptime_seconds");
            else data["uptime_seconds"] = JsonNode.Parse(value);
            await FakeCore.Send(stream, FakeCore.Envelope(req, data), token);
        };
        clock.Now = clock.Now.AddSeconds(1);
        Assert.False(await client.PollOnceAsync());
        AssertOffline(client, original);
        Assert.Equal(at, client.View.SuccessfulAt);
        Assert.DoesNotContain(logs, line => line.StartsWith("Core restart detected at"));
        core.Reply = async (req, stream, token) =>
            await FakeCore.Send(stream, FakeCore.Envelope(req, FakeCore.Data(1, 101)), token);
        Assert.True(await client.PollOnceAsync());
        Assert.Equal("recovery", client.RecentEvent);
        Assert.Equal(101, client.View.SuccessfulSnapshot!.Uptime);
        Assert.DoesNotContain(logs, line => line.StartsWith("Core restart detected at"));
    }

    [Fact]
    public async Task SimulatedWatchdogBackoffDoesNotImposeTenSecondRecoveryDeadline()
    {
        await using var core=new FakeCore(); var clock=new Clock(); await using var client=new StatusClient(core.Settings,clock);
        Assert.True(await client.PollOnceAsync());
        using(var cancellation=new CancellationTokenSource()) { cancellation.Cancel(); Assert.False(await client.PollOnceAsync(cancellation.Token)); }
        clock.Now=clock.Now.AddSeconds(20); Assert.False(client.View.Live);
        Assert.True(await client.PollOnceAsync()); Assert.True(client.View.Live); Assert.Equal("recovery",client.RecentEvent);
        // Synthetic elapsed time, not a measurement of real watchdog or Core recovery.
    }

}
