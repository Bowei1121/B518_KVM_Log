using System.Globalization;
using System.Text.Json;

namespace Monitor.Common;

public enum UiLanguage { TraditionalChinese, English }
public sealed record PresentedStation(string Device, string Station, string State, string KvmLight,
    string Background, string Foreground, string Accent, string Icon, bool Blink, string Tooltip, string Statistics, bool? KvmConnected = null);
public sealed record PresentedStatus(IReadOnlyList<PresentedStation> Rows, string Banner, string Hint, string Summary, bool Alarm, bool ShowBanner, string AlarmList);

public static class StatusPresentation
{
    public static string Text(UiLanguage language, string zh, string en) => language == UiLanguage.English ? en : zh;
    public static PresentedStatus Project(StatusView view, UiLanguage language, double elapsedSeconds = 0)
    {
        string T(string zh, string en) => Text(language, zh, en);
        var rows = view.Rows.Select(row => Present(row, view.Live, language, elapsedSeconds)).ToArray();
        var alarms = rows.Where(row => row.Foreground == "#FFFFFF").ToArray();
        var alarm = view.Live && alarms.Length > 0;
        var banner = !view.Live ? rows.Length == 0 ? T("⚠ 未連上服務", "⚠ Service unavailable") : T("Core 未啟動", "Core is not running") :
            alarm ? alarms.Length == 1 ? $"{alarms[0].Device} {alarms[0].State}" : T($"{alarms.Length} 台設備異常", $"{alarms.Length} devices need attention") : T("即時設備狀態", "Live device status");
        var hint = !view.Live ? rows.Length == 0 ? T("請按 🔄 重試", "Press 🔄 Retry") : T("請按「重新連線」；仍失敗請通知 TE", "Press Reconnect; contact TE if it still fails") :
            T("僅顯示 Core 狀態；不讀影格、不解除凍結", "Core status only; no frame inspection or freeze reset");
        if (alarm)
        {
            var actions = new List<string>();
            foreach (var item in view.Rows.Where(item=>item.Current is not null))
            {
                var raw=item.Current!.Value;
                if(raw.GetProperty("is_frozen").GetBoolean()) actions.Add(T("請檢查 JetKVM", "Check JetKVM"));
                else if(raw.GetProperty("is_heartbeat_stopped").GetBoolean()) actions.Add(T("請檢查測試電腦與 Log Solution", "Check test PC and Log Solution"));
                else if(raw.GetProperty("is_heartbeat_not_found").GetBoolean()) actions.Add(T("請確認 Log Solution 視窗沒有被遮住", "Check Log Solution window is visible"));
            }
            hint=string.Join(" · ",actions.Distinct());
        }
        return new(rows, banner, hint,
            T($"設備 {rows.Length}　異常 {(view.Live ? alarms.Length.ToString() : "-")}　KVM 未連線 {(view.Live ? rows.Count(r => r.KvmConnected == false).ToString() : "-")}",
              $"Devices {rows.Length}　Alerts {(view.Live ? alarms.Length.ToString() : "-")}　KVM offline {(view.Live ? rows.Count(r => r.KvmConnected == false).ToString() : "-")}"), alarm,
            view.Live || rows.Length == 0 || view.Indicator is not ("failed" or "invalid_host"),
            string.Join(" · ", alarms.GroupBy(row => row.State).Select(group => $"{group.Key}: {string.Join(", ", group.Select(row=>row.Device))}")));
    }
    public static PresentedStation Present(StationView source, bool live, UiLanguage language, double elapsed = 0)
    {
        string T(string zh, string en) => Text(language, zh, en);
        var unknown = T("未知／尚無資料", "Unknown / no data");
        if (!live || source.Current is null)
            return new(source.Device, source.Station, T("未連線", "Disconnected"), T("未知", "N/A"), "#F5F5F5", "#616161", "#616161", "○", false,
                $"{source.Device} · {source.Station}\n{T("未知（Core 未連線），無可用即時狀態", "Unknown (Core disconnected); no live status")}", unknown);
        var row = source.Current.Value;
        bool F(string key) => row.GetProperty(key).GetBoolean();
        string S(string key) => row.GetProperty(key).GetString() ?? unknown;
        string V(JsonElement value) => value.ValueKind == JsonValueKind.Null ? unknown : value.ToString();
        string N(string key) => V(row.GetProperty(key));
        var connected = F("is_connected");
        var kvmText = connected ? T("已連線", "Online") : T("未連線", "Offline");
        string B(bool value) => value ? T("是", "Yes") : T("否", "No");
        var count = row.GetProperty("connect_fail_count").GetInt32();
        var threshold = row.GetProperty("retry_threshold").GetInt32();
        var retry = row.GetProperty("retry_in_sec");
        var countdown = retry.ValueKind == JsonValueKind.Null ? unknown : Math.Ceiling(Math.Max(0, retry.GetDouble() - elapsed)).ToString(CultureInfo.InvariantCulture);
        var progress = $"{Math.Min((long)count + (F("retrying") ? 1 : 0), threshold)}/{threshold}";
        var kind = F("is_frozen") ? "frozen" : F("is_heartbeat_stopped") ? "stopped" : F("is_heartbeat_not_found") ? "missing" :
            connected ? F("is_busy") ? "busy" : S("status") is "IDLE" or "DISCONNECTED" ? "idle" : "offline" :
            F("connect_failed") ? "failure" : count >= 1 ? "retry" : F("is_busy") ? "busy" : S("status") == "IDLE" ? "idle" : "offline";
        var state = kind switch {
            "frozen" => T("畫面凍結", "Frame frozen"), "stopped" => T("心跳停止", "Heartbeat stopped"), "missing" => T("找不到心跳框", "Heartbeat not found"),
            "failure" => T("連線失敗異常", "Connection failure"), "busy" => T("執行指令中", "Executing command"), "idle" => T("已連線", "Connected"),
            "retry" => F("retrying") ? T($"重試中（{progress}）", $"Retrying ({progress})") : retry.ValueKind == JsonValueKind.Null ? T($"重試時間未知（{progress}）", $"Retry time unknown ({progress})") : T($"{countdown} 秒後重試（{progress}）", $"Retry in {countdown}s ({progress})"), _ => T("未連線", "Disconnected") };
        var alarm = kind is "frozen" or "stopped" or "missing" or "failure";
        var accent = alarm ? "#FFFFFF" : kind == "busy" ? "#1565C0" : kind == "idle" ? "#2E7D32" : kind == "retry" ? "#EF6C00" : "#616161";
        var background = alarm ? "#B71C1C" : kind == "busy" ? "#E3F2FD" : kind == "idle" ? "#E8F5E9" : kind == "retry" ? "#FFF3E0" : "#F5F5F5";
        var icon = kind switch { "frozen" => "▲!", "stopped" or "missing" => "♥", "failure" => "■✕", "busy" => "▶", "idle" => "●", _ => "○" };
        var details = new List<string> { $"{source.Device} · {source.Station}", $"KVM: {kvmText}",
            T($"執行指令中：{B(F("is_busy"))}", $"Executing command: {B(F("is_busy"))}") };
        foreach (var (key, zh, en) in new[] { ("is_frozen", "畫面凍結", "Frame frozen"), ("is_heartbeat_stopped", "心跳停止", "Heartbeat stopped"), ("is_heartbeat_not_found", "找不到心跳框", "Heartbeat not found") })
            if (F(key)) details.Add(T(zh, en));
        if (!connected) details.Add(T($"連線失敗：{B(F("connect_failed"))}；失敗次數 {count}；重試 {progress}；重試中 {B(F("retrying"))}；倒數 {countdown}\n首次失敗：{N("first_fail_at")}\n最後錯誤：{N("last_connect_error")}",
            $"Connection failure: {B(F("connect_failed"))}; failures {count}; retry {progress}; retrying {B(F("retrying"))}; countdown {countdown}\nFirst failure: {N("first_fail_at")}\nLast error: {N("last_connect_error")}"));
        var reading = row.GetProperty("last_reading");
        var last = reading.ValueKind == JsonValueKind.Null ? unknown : $"{(reading.GetProperty("reason").GetString() == "" ? T("可靠（既有讀取）", "Reliable (previous read)") : V(reading.GetProperty("reason")))} / {V(reading.GetProperty("age_sec"))} s";
        var ratio = row.GetProperty("readable_ratio");
        var stats = T("既有讀取統計（非即時影格檢測）", "Existing reading statistics (not live frame inspection)") +
            $"\n{T("影格尺寸", "Frame size")}: {N("frame_size")} · {T("比例", "Scale")}: {N("picture_scale")} · {T("小格像素", "Cell px")}: {N("cell_px")}\n" +
            $"{T("最近原因／年齡", "Last reason / age")}: {last}\n{T("可靠比例／樣本數", "Readable ratio / samples")}: {V(ratio.GetProperty("ratio"))} / {V(ratio.GetProperty("samples"))}\n" +
            $"{T("影格／解碼色彩空間", "Frame / decode colorspace")}: {N("frame_colorspace")} / {N("decode_colorspace")}";
        details.Add(kind switch {
            "frozen" => T("下一步：請檢查 JetKVM", "Next: Check JetKVM"),
            "stopped" => T("下一步：請檢查測試電腦與 Log Solution", "Next: Check test PC and Log Solution"),
            "missing" => T("下一步：請確認 Log Solution 視窗沒有被遮住", "Next: Check Log Solution window is visible"),
            "failure" => T("下一步：請檢查 KVM 網路；Core 會持續重試", "Next: Check KVM network; Core continues retrying"),
            _ => T("狀態不代表 Log READY／產品 PASS 或監控就緒", "Status does not establish Log READY, product PASS or monitoring readiness") });
        details.Add(stats);
        return new(source.Device, source.Station, state, kvmText, background, accent, accent, icon, kind == "failure", string.Join("\n", details), stats, connected);
    }
}
