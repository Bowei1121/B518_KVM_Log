using System.Net.Sockets;
using System.Text.Json;

namespace Monitor.Common;

public sealed record StationView(string Device, string Station, string KvmIp, string State, string KvmLight, string Background, JsonElement? Current);
public sealed record StatusView(long Generation, bool Live, CoreSnapshot? SuccessfulSnapshot, DateTimeOffset? SuccessfulAt,
    string Indicator, string Banner, string? Error, bool CoreRestarted, IReadOnlyList<StationView> Rows);

public sealed class StatusClient : IAsyncDisposable
{
    public static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(1.5);
    public static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(2);
    public static readonly TimeSpan IoTimeout = TimeSpan.FromSeconds(2);
    private readonly object sync = new();
    private readonly SemaphoreSlim channel = new(1);
    private readonly TimeProvider clock;
    private readonly Action<string>? log;
    private readonly CancellationTokenSource lifetime = new();
    private CancellationTokenSource generationCancellation = new();
    private CoreSettings settings;
    private TcpClient? socket;
    private long generation;
    private bool closed, live, restarted;
    private CoreSnapshot? snapshot;
    private DateTimeOffset? successfulAt;
    private readonly long started;
    private long? successfulStamp, noticeStamp;
    private string? lastFailure, recentEvent;
    public static readonly TimeSpan NoticeDuration = TimeSpan.FromSeconds(15);
    public string? RecentEvent { get { lock (sync) return noticeStamp is long at && clock.GetElapsedTime(at) < NoticeDuration ? recentEvent : null; } }
    public double SnapshotAge { get { lock (sync) return successfulStamp is long at ? clock.GetElapsedTime(at).TotalSeconds : 0; } }
    private string? error;
    private ITimer? polling;
    private Task active = Task.CompletedTask;
    public event Action<StatusView>? Changed;

    public StatusClient(CoreSettings settings, TimeProvider? clock = null, Action<string>? log = null)
    {
        this.settings = CoreSettings.Validate(settings.Host, settings.Port.ToString(System.Globalization.CultureInfo.InvariantCulture));
        this.clock = clock ?? TimeProvider.System; this.log = log; started = this.clock.GetTimestamp();
    }
    public StatusView View { get { lock (sync) return Project(); } }
    public void Start()
    {
        lock (sync)
        {
            if (closed || polling is not null) return;
            polling = clock.CreateTimer(_ => Tick(), null, PollInterval, PollInterval);
        }
        Tick();
    }
    private void Tick()
    {
        try
        {
            lock (sync)
            {
                if (!closed && active.IsCompleted) active = Task.Run(() => RequestAsync("core_status", lifetime.Token));
            }
        }
        catch (Exception e)
        {
            SafeLog(e.ToString());
            lock (sync)
            {
                if (closed) return;
                socket?.Dispose(); socket = null; live = false; error = e.Message; Publish();
            }
        }
    }
    public Task<bool> PollOnceAsync(CancellationToken token = default) => RequestAsync("core_status", token);
    public Task<bool> TestConnectionAsync(CancellationToken token = default) => RequestAsync("ping", token);
    public Task<bool> ReconnectAsync(CoreSettings? target = null)
    {
        if (target is not null) target = CoreSettings.Validate(target.Host, target.Port.ToString(System.Globalization.CultureInfo.InvariantCulture));
        lock (sync)
        {
            if (closed) return Task.FromResult(false);
            generation++; generationCancellation.Cancel(); generationCancellation.Dispose(); generationCancellation = new();
            socket?.Dispose(); socket = null; live = false; error = "Reconnecting.";
            if (target is not null) settings = target;
            Publish();
        }
        return RequestAsync("core_status", default, waitForChannel: true);
    }
    private async Task<bool> RequestAsync(string command, CancellationToken token, bool waitForChannel = false)
    {
        long mine; CoreSettings target; CancellationTokenSource cancellation;
        lock (sync)
        {
            if (closed) return false;
            mine = generation; target = settings;
            cancellation = CancellationTokenSource.CreateLinkedTokenSource(token, generationCancellation.Token, lifetime.Token);
        }
        using var linked = cancellation;
        bool acquired = false;
        try
        {
            // Poll ticks and manual test clicks never build a queue behind a slow request.
            if (waitForChannel)
            {
                await channel.WaitAsync(linked.Token).ConfigureAwait(false);
                acquired = true;
            }
            else acquired = await channel.WaitAsync(0).ConfigureAwait(false);
            if (!acquired) return false;
            // Only the channel holder may treat cancellation as a Core interruption.
            linked.Token.ThrowIfCancellationRequested();
            TcpClient connection;
            lock (sync)
            {
                if (closed || mine != generation) return false;
                if (socket is null) { socket = new TcpClient(); }
                connection = socket;
            }
            if (!connection.Connected)
            {
                using var connect = CancellationTokenSource.CreateLinkedTokenSource(linked.Token);
                connect.CancelAfter(ConnectTimeout);
                await connection.ConnectAsync(target.Host, target.Port, connect.Token).ConfigureAwait(false);
            }
            using var io = CancellationTokenSource.CreateLinkedTokenSource(linked.Token);
            io.CancelAfter(IoTimeout);
            var id = "ui-" + Guid.NewGuid().ToString("N");
            var stream = connection.GetStream();
            // Bytes left by an unsolicited/old line must never satisfy a later request.
            if (stream.DataAvailable) throw new IOException("Unsolicited reply bytes.");
            await stream.WriteAsync(StatusProtocol.Request(command, id), io.Token).ConfigureAwait(false);
            var buffer = new List<byte>();
            var chunk = new byte[8192];
            while (!buffer.Contains(10))
            {
                var count = await stream.ReadAsync(chunk, io.Token).ConfigureAwait(false);
                if (count == 0) throw new IOException("Core closed before LF.");
                buffer.AddRange(chunk.AsSpan(0, count).ToArray());
            }
            var end = buffer.IndexOf(10);
            var data = StatusProtocol.Parse(buffer.Take(end).ToArray(), command, id);
            buffer.RemoveRange(0, end + 1);
            // Validate each extra complete line, then reject unsolicited traffic even if its envelope matches.
            while (buffer.Contains(10))
            {
                end = buffer.IndexOf(10);
                StatusProtocol.Parse(buffer.Take(end).ToArray(), command, id);
                buffer.RemoveRange(0, end + 1);
                throw new IOException("Extra reply line.");
            }
            if (buffer.Count != 0) throw new IOException("Unexpected trailing reply bytes.");
            string? restartLog = null;
            lock (sync)
            {
                linked.Token.ThrowIfCancellationRequested();
                if (closed || mine != generation) return false;
                if (command == "core_status")
                {
                    var next = new CoreSnapshot(data);
                    restarted = snapshot is not null && (!live || next.Uptime < snapshot.Uptime);
                    if (restarted)
                    {
                        noticeStamp = clock.GetTimestamp(); recentEvent = next.Uptime < snapshot!.Uptime ? "restart" : "recovery";
                        if (recentEvent == "restart")
                            restartLog = $"Core restart detected at {clock.GetUtcNow():O}";
                    }
                    successfulStamp = clock.GetTimestamp(); lastFailure = null;
                    snapshot = next; successfulAt = clock.GetUtcNow(); live = true; error = null; Publish();
                }
            }
            if (restartLog is not null) SafeLog(restartLog);
            return true;
        }
        catch (Exception e)
        {
            string? failureLog = null;
            lock (sync)
            {
                if (acquired && !closed && mine == generation)
                {
                    socket?.Dispose(); socket = null; live = false; error = e.Message;
                    var reason = e.GetType().FullName + ": " + e.Message;
                    if (lastFailure != reason && (e is not OperationCanceledException || !linked.IsCancellationRequested)) failureLog = e.ToString();
                    lastFailure = reason;
                    Publish();
                }
            }
            if (failureLog is not null) SafeLog(failureLog);
            return false;
        }
        finally { if (acquired) channel.Release(); }
    }
    private void SafeLog(string text) { try { log?.Invoke(text); } catch { /* Logging cannot escape the I/O boundary. */ } }
    private void Publish()
    {
        try { Changed?.Invoke(Project()); }
        catch (Exception e) { _ = Task.Run(() => SafeLog(e.ToString())); }
    }
    private StatusView Project()
    {
        var seconds = clock.GetElapsedTime(successfulStamp ?? started).TotalSeconds;
        var indicator = live ? "ok" : seconds > 120 ? "stopped_long" : snapshot is null && seconds < 30 ? "starting" : "waiting";
        var rows = snapshot?.Stations.Select(row =>
        {
            string Str(string key) => row.GetProperty(key).GetString()!;
            bool Flag(string key) => row.GetProperty(key).GetBoolean();
            var count = row.GetProperty("connect_fail_count").GetInt32();
            var total = row.GetProperty("retry_threshold").GetInt32();
            var fallback = Flag("is_busy") ? "執行中" : Str("status") == "IDLE" ? "已連線" : "未連線";
            var state = !live ? "未連線" : Flag("is_frozen") ? "Frame frozen" : Flag("is_heartbeat_stopped") ? "Heartbeat stopped" :
                Flag("is_heartbeat_not_found") ? "Heartbeat not found" : Flag("is_connected") ?
                (Flag("is_busy") ? "執行中" : Str("status") is "IDLE" or "DISCONNECTED" ? "已連線" : "未連線") :
                Flag("connect_failed") ? "Connection failure" : count >= 1 ?
                (Flag("retrying") ? $"重試中 {Math.Min(count + 1, total)}/{total}" : $"等待重試 {Math.Min(count, total)}/{total}") : fallback;
            var alarm = live && (Flag("is_frozen") || Flag("is_heartbeat_stopped") || Flag("is_heartbeat_not_found") ||
                (!Flag("is_connected") && Flag("connect_failed")));
            return new StationView(Str("device"), Str("station"), Str("kvm_ip"), state,
                !live ? "N/A" : Flag("is_connected") ? "Online" : "Offline", !live ? "#ECEFF1" : alarm ? "#FFCDD2" : "#FFFFFF", live ? row : null);
        }).ToArray() ?? [];
        return new(generation, live, snapshot, successfulAt, indicator,
            live ? "即時" : rows.Length > 0 ? "Core 未啟動" : "⚠ 未連上服務", error, live && restarted, rows);
    }
    public async ValueTask DisposeAsync()
    {
        ITimer? timer; Task pending;
        lock (sync)
        {
            if (closed) return;
            closed = true; generation++; lifetime.Cancel(); generationCancellation.Cancel(); socket?.Dispose(); socket = null;
            Changed = null; timer = polling; pending = active;
        }
        if (timer is not null) await timer.DisposeAsync().ConfigureAwait(false);
        await pending.ConfigureAwait(false);
        await channel.WaitAsync().ConfigureAwait(false);
        channel.Release();
        generationCancellation.Dispose(); lifetime.Dispose();
    }
}
