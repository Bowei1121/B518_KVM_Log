using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;

namespace Monitor.Common.Tests;

internal sealed class FakeCore : IAsyncDisposable
{
    private readonly TcpListener listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource stop = new();
    private readonly ConcurrentBag<Task> workers = [];
    private readonly ConcurrentBag<TcpClient> clients = [];
    private readonly Task accept;
    private int connections;
    public int Connections => Volatile.Read(ref connections);
    public ConcurrentQueue<(int Socket, byte[] Bytes)> Transcript { get; } = new();
    public Func<JsonObject, NetworkStream, CancellationToken, Task> Reply { get; set; } = async (req, stream, token) =>
        await Send(stream, Envelope(req), token);
    public sealed record WireEntry(int Socket, string Direction, DateTimeOffset At, string Base64);
    public ConcurrentQueue<WireEntry> WireTranscript { get; } = new();
    private sealed class RecordingStream(Socket socket, int id, ConcurrentQueue<WireEntry> transcript) : NetworkStream(socket, false)
    {
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> bytes, CancellationToken token = default)
        {
            transcript.Enqueue(new(id, "reply", DateTimeOffset.UtcNow, Convert.ToBase64String(bytes.Span)));
            return base.WriteAsync(bytes, token);
        }
    }
    public CoreSettings Settings { get; }
    public FakeCore()
    {
        listener.Start(); Settings = new("127.0.0.1", ((IPEndPoint)listener.LocalEndpoint).Port);
        accept = Accept();
    }
    private async Task Accept()
    {
        try
        {
            while (!stop.IsCancellationRequested)
            {
                var client = await listener.AcceptTcpClientAsync(stop.Token);
                clients.Add(client);
                var id = Interlocked.Increment(ref connections);
                workers.Add(Serve(client, id));
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
    }
    private async Task Serve(TcpClient client, int id)
    {
        using (client)
        try
        {
            using var stream = new RecordingStream(client.Client, id, WireTranscript);
            var bytes = new List<byte>(); var one = new byte[1];
            while (await stream.ReadAsync(one, stop.Token) != 0)
            {
                bytes.Add(one[0]);
                if (one[0] != 10) continue;
                var frame = bytes.ToArray(); bytes.Clear(); Transcript.Enqueue((id, frame));
                WireTranscript.Enqueue(new(id, "request", DateTimeOffset.UtcNow, Convert.ToBase64String(frame)));
                await Reply(JsonNode.Parse(frame)!.AsObject(), stream, stop.Token);
            }
        }
        catch (Exception e) when (e is IOException or OperationCanceledException or ObjectDisposedException or SocketException) { }
    }
    public static JsonObject Data(int count = 1, double uptime = 100)
    {
        var stations = new JsonArray();
        for (var i = 0; i < count; i++) stations.Add(new JsonObject
        {
            ["device"] = count == 8 && i >= 6 ? (i == 6 ? "FCT-01" : "BT-01") : $"DFU-{i + 1:00}", ["station"] = count == 8 && i >= 6 ? (i == 6 ? "FCT" : "BT") : "DFU", ["kvm_ip"] = $"192.0.2.{i+1}", ["status"] = "BUSY",
            ["is_busy"] = true, ["is_frozen"] = true, ["is_connected"] = false,
            ["is_heartbeat_stopped"] = true, ["is_heartbeat_not_found"] = true,
            ["connect_fail_count"] = 0, ["connect_failed"] = false, ["retrying"] = false,
            ["retry_threshold"] = 3, ["retry_in_sec"] = null, ["first_fail_at"] = null, ["last_connect_error"] = null,
            ["frame_size"] = null, ["picture_scale"] = null, ["cell_px"] = null, ["last_reading"] = null,
            ["readable_ratio"] = new JsonObject { ["ratio"] = null, ["samples"] = 0 },
            ["frame_colorspace"] = null, ["decode_colorspace"] = null
        });
        return new JsonObject
        {
            ["status"] = "running", ["core_version"] = "synthetic-225", ["uptime_seconds"] = uptime,
            ["active_connections"] = 1, ["busy_devices"] = new JsonArray("DFU-01"),
            ["kvm_pool"] = new JsonObject { ["active_connections"] = 0, ["cached_ips"] = new JsonArray() },
            ["freeze_guard"] = new JsonObject { ["freeze_threshold"] = 5, ["require_pts"] = true,
                ["tracked_devices_count"] = 0, ["frozen_devices_count"] = 0, ["frozen_devices"] = new JsonArray() },
            ["stations"] = stations
        };
    }
    public static JsonObject Envelope(JsonObject request, JsonObject? data = null)
    {
        var reply = (JsonObject)request.DeepClone();
        reply["status"] = "ok"; reply["error"] = ""; reply["message"] = "arbitrary human text"; reply["elapsed_sec"] = 0.01;
        reply["data"] = data ?? (request["cmd"]!.GetValue<string>() == "ping" ? new JsonObject
            { ["pong"] = true, ["core_version"] = "synthetic-225", ["supported_commands"] = new JsonArray("ping", "core_status") } : Data());
        return reply;
    }
    public static byte[] Bytes(JsonObject response) => Encoding.UTF8.GetBytes(response.ToJsonString() + "\n");
    public static async Task Send(NetworkStream stream, JsonObject response, CancellationToken token) => await stream.WriteAsync(Bytes(response), token);
    public async ValueTask DisposeAsync()
    {
        stop.Cancel(); listener.Stop(); foreach (var client in clients) client.Dispose();
        await accept; await Task.WhenAll(workers); stop.Dispose();
    }
}
