using System.Text;
using System.Text.Json;

namespace Monitor.Common;

// Cloned JSON values retain every Core field (including nullable reading statistics).
public sealed record CoreSnapshot(JsonElement Data)
{
    public double Uptime => Data.GetProperty("uptime_seconds").GetDouble();
    public IReadOnlyList<JsonElement> Stations => Data.GetProperty("stations").EnumerateArray().ToArray();
}

public static class StatusProtocol
{
    public static byte[] Request(string command, string id)
    {
        if (command is not ("ping" or "core_status")) throw new ArgumentException("Unsupported status command.");
        return JsonSerializer.SerializeToUtf8Bytes(new { protocol_version = "1.0", req_id = id, device = "", cmd = command })
            .Concat(new byte[] { 10 }).ToArray();
    }

    public static JsonElement Parse(byte[] line, string command, string id)
    {
        using var doc = JsonDocument.Parse(new UTF8Encoding(false, true).GetString(line));
        var root = doc.RootElement;
        foreach (var key in new[] { "protocol_version", "req_id", "device", "cmd", "status", "error", "message" })
            Kind(root.GetProperty(key), JsonValueKind.String);
        if (Text(root, "protocol_version") != "1.0" || Text(root, "req_id") != id ||
            Text(root, "device") != "" || Text(root, "cmd") != command) throw new IOException("Mismatched reply envelope.");
        Number(root.GetProperty("elapsed_sec"));
        var data = root.GetProperty("data");
        Kind(data, JsonValueKind.Object);
        if (Text(root, "status") != "ok" || Text(root, "error") != "") throw new IOException("Core rejected request: " + Text(root, "error"));
        if (command == "ping")
        {
            if (!Boolean(data.GetProperty("pong"))) throw new IOException("Invalid pong.");
            Kind(data.GetProperty("core_version"), JsonValueKind.String);
            Strings(data.GetProperty("supported_commands"));
        }
        else ValidateStatus(data);
        return data.Clone();
    }

    private static void ValidateStatus(JsonElement data)
    {
        if (Text(data, "status") != "running") throw new IOException("Core is not running.");
        Kind(data.GetProperty("core_version"), JsonValueKind.String);
        Number(data.GetProperty("uptime_seconds")); Integer(data.GetProperty("active_connections"));
        Strings(data.GetProperty("busy_devices"));
        var pool = data.GetProperty("kvm_pool");
        Integer(pool.GetProperty("active_connections")); Strings(pool.GetProperty("cached_ips"));
        var guard = data.GetProperty("freeze_guard");
        Number(guard.GetProperty("freeze_threshold")); Boolean(guard.GetProperty("require_pts"));
        Integer(guard.GetProperty("tracked_devices_count")); Integer(guard.GetProperty("frozen_devices_count")); Strings(guard.GetProperty("frozen_devices"));
        var rows = data.GetProperty("stations"); Kind(rows, JsonValueKind.Array);
        foreach (var row in rows.EnumerateArray())
        {
            foreach (var key in new[] { "device", "station", "kvm_ip", "status" }) Kind(row.GetProperty(key), JsonValueKind.String);
            foreach (var key in new[] { "is_busy", "is_frozen", "is_connected", "is_heartbeat_stopped", "is_heartbeat_not_found", "connect_failed", "retrying" }) Boolean(row.GetProperty(key));
            Integer(row.GetProperty("connect_fail_count")); Integer(row.GetProperty("retry_threshold"));
            foreach (var key in new[] { "retry_in_sec", "first_fail_at", "picture_scale", "cell_px" }) NullableNumber(row.GetProperty(key));
            foreach (var key in new[] { "last_connect_error", "frame_colorspace", "decode_colorspace" })
                if (row.GetProperty(key).ValueKind != JsonValueKind.Null) Kind(row.GetProperty(key), JsonValueKind.String);
            var size = row.GetProperty("frame_size");
            if (size.ValueKind != JsonValueKind.Null)
            {
                Kind(size, JsonValueKind.Array);
                if (size.GetArrayLength() != 2) throw new IOException("Invalid frame size.");
                foreach (var value in size.EnumerateArray()) Integer(value);
            }
            var reading = row.GetProperty("last_reading");
            if (reading.ValueKind != JsonValueKind.Null)
            { Kind(reading.GetProperty("reason"), JsonValueKind.String); Number(reading.GetProperty("age_sec")); }
            var ratio = row.GetProperty("readable_ratio");
            NullableNumber(ratio.GetProperty("ratio")); Integer(ratio.GetProperty("samples"));
        }
    }
    private static string? Text(JsonElement e, string key) => e.GetProperty(key).GetString();
    private static void Kind(JsonElement e, JsonValueKind kind) { if (e.ValueKind != kind) throw new IOException("Invalid reply field type."); }
    private static void Number(JsonElement e) { Kind(e, JsonValueKind.Number); if (!double.IsFinite(e.GetDouble())) throw new IOException("Invalid number."); }
    private static void NullableNumber(JsonElement e) { if (e.ValueKind != JsonValueKind.Null) Number(e); }
    private static void Integer(JsonElement e) { Kind(e, JsonValueKind.Number); if (!e.TryGetInt32(out _)) throw new IOException("Invalid integer."); }
    private static bool Boolean(JsonElement e) => e.ValueKind switch { JsonValueKind.True => true, JsonValueKind.False => false, _ => throw new IOException("Invalid boolean.") };
    private static void Strings(JsonElement e) { Kind(e, JsonValueKind.Array); foreach (var item in e.EnumerateArray()) Kind(item, JsonValueKind.String); }
}
