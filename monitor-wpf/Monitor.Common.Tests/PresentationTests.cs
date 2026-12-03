using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace Monitor.Common.Tests;

public class PresentationTests
{
    private static JsonObject Row()
    {
        var row = FakeCore.Data()["stations"]![0]!.DeepClone().AsObject();
        foreach (var key in new[] { "is_frozen", "is_busy", "is_heartbeat_stopped", "is_heartbeat_not_found", "connect_failed", "retrying", "is_connected" }) row[key] = false;
        row["status"] = "DISCONNECTED";
        return row;
    }
    private static StationView Source(JsonObject row) => new(row["device"]!.GetValue<string>(), "DFU", "192.0.2.1", "", "", "", JsonSerializer.SerializeToElement(row));
    private static PresentedStation Present(JsonObject row, UiLanguage language = UiLanguage.English, bool live = true, double elapsed = 0) => StatusPresentation.Present(Source(row), live, language, elapsed);
    [Theory]
    [InlineData(true,true,true,true,"Frame frozen")]
    [InlineData(false,true,true,true,"Heartbeat stopped")]
    [InlineData(false,false,true,true,"Heartbeat not found")]
    [InlineData(false,false,false,true,"Executing command")]
    [InlineData(false,false,false,false,"Disconnected")]
    public void PriorityAndSecondaryFlags(bool frozen, bool stopped, bool missing, bool busy, string expected)
    {
        var row = Row(); row["is_frozen"] = frozen; row["is_heartbeat_stopped"] = stopped; row["is_heartbeat_not_found"] = missing; row["is_busy"] = busy;
        var result = Present(row); Assert.Equal(expected, result.State); Assert.Equal("Offline", result.KvmLight);
        if (frozen) Assert.Contains("Frame frozen", result.Tooltip);
        if (stopped) Assert.Contains("Heartbeat stopped", result.Tooltip);
        if (missing) Assert.Contains("Heartbeat not found", result.Tooltip);
        Assert.Contains($"Executing command: {(busy ? "Yes" : "No")}", result.Tooltip);
    }
    [Theory]
    [InlineData("IDLE",true,false,"Connected")]
    [InlineData("DISCONNECTED",true,false,"Connected")]
    [InlineData("BUSY",true,false,"Disconnected")]
    [InlineData("FROZEN",false,false,"Disconnected")]
    [InlineData("BUSY",false,false,"Disconnected")]
    [InlineData("IDLE",false,false,"Connected")]
    [InlineData("other",false,false,"Disconnected")]
    [InlineData("other",true,true,"Executing command")]
    public void FallbackNeverInfersFrozenBusyOrConnection(string status, bool connected, bool busy, string expected)
    {
        var row = Row(); row["status"] = status; row["is_connected"] = connected; row["is_busy"] = busy;
        Assert.Equal(expected, Present(row).State); Assert.Equal(connected ? "Online" : "Offline", Present(row).KvmLight);
    }
    [Fact]
    public void ConnectedIgnoresResidualFailureAndRetry()
    {
        var row = Row(); row["is_connected"] = true; row["status"] = "DISCONNECTED"; row["connect_failed"] = true; row["retrying"] = true; row["connect_fail_count"] = 9; row["last_connect_error"] = "old-error";
        var result = Present(row); Assert.Equal("Connected", result.State); Assert.False(result.Blink); Assert.DoesNotContain("old-error", result.Tooltip); Assert.DoesNotContain("failures", result.Tooltip);
    }
    [Theory][InlineData(true,1,"Retrying (2/3)")][InlineData(true,8,"Retrying (3/3)")][InlineData(false,2,"Retry in 8s (2/3)")]
    public void RetryUsesCoreThresholdAndMonotonicAge(bool retrying, int count, string expected)
    {
        var row = Row(); row["connect_fail_count"] = count; row["retrying"] = retrying; row["retry_in_sec"] = 10;
        Assert.Equal(expected, Present(row, elapsed: 2).State);
        row["retry_threshold"] = 7;
        Assert.Contains($"{Math.Min(count + (retrying ? 1 : 0),7)}/7", Present(row).State);
    }
    [Fact]
    public void FailureWinsOverRetryAndPreservesDetails()
    {
        var row = Row(); row["connect_failed"] = true; row["retrying"] = true; row["connect_fail_count"] = 5; row["last_connect_error"] = "synthetic error";
        var result = Present(row); Assert.Equal("Connection failure", result.State); Assert.True(result.Blink); Assert.Equal("#B71C1C", result.Background);
        Assert.Contains("3/3", result.Tooltip); Assert.Contains("synthetic error", result.Tooltip);
    }
    [Fact]
    public void NullCountdownAndStatisticsStayUnknownInBothLanguages()
    {
        var row = Row(); row["connect_fail_count"] = 1;
        var en = Present(row); var zh = Present(row, UiLanguage.TraditionalChinese);
        Assert.Equal("Retry time unknown (1/3)", en.State); Assert.Equal("重試時間未知（1/3）", zh.State);
        Assert.Contains("Unknown / no data", en.Statistics); Assert.Contains("未知／尚無資料", zh.Statistics);
        Assert.Contains("not live frame inspection", en.Statistics); Assert.Contains("非即時影格檢測", zh.Statistics);
    }
    [Fact]
    public void SyntheticNonNullStatisticsAreValidatedAndDisplayed()
    {
        var row = Row(); row["frame_size"] = new JsonArray(1920,1080); row["picture_scale"] = 2; row["cell_px"] = 8; row["frame_colorspace"] = "ITU709"; row["decode_colorspace"] = "ITU601";
        row["last_reading"] = new JsonObject { ["reason"] = "synthetic", ["age_sec"] = 3.5 };
        row["readable_ratio"] = new JsonObject { ["ratio"] = 0.75, ["samples"] = 4 };
        row["first_fail_at"] = 12.5; row["last_connect_error"] = "synthetic"; row["retry_in_sec"] = 7;
        var data = FakeCore.Data(); data["stations"] = new JsonArray(row.DeepClone());
        var request = JsonNode.Parse(StatusProtocol.Request("core_status", "synthetic"))!.AsObject();
        StatusProtocol.Parse(FakeCore.Bytes(FakeCore.Envelope(request,data)), "core_status", "synthetic");
        var stats = Present(row).Statistics;
        foreach (var expected in new[] { "1920", "1080", "ITU709", "ITU601", "synthetic", "3.5", "0.75 / 4" }) Assert.Contains(expected, stats);
    }
    [Fact]
    public void OfflineRemovesEveryHistoricalAlarmCountdownAndStatistic()
    {
        var row = Row(); row["is_frozen"] = true; row["connect_failed"] = true; row["retry_in_sec"] = 9;
        var result = Present(row, live:false); Assert.Equal("Disconnected", result.State); Assert.Equal("N/A",result.KvmLight); Assert.False(result.Blink); Assert.Equal("#F5F5F5",result.Background);
        Assert.DoesNotContain("frozen",result.Tooltip); Assert.DoesNotContain("Last status",result.Tooltip); Assert.DoesNotContain("9",result.State);
        var sources = Enumerable.Range(1,8).Select(i => Source(row) with { Device=$"DFU-{i:00}" }).ToArray();
        var view = new StatusView(0,false,null,null,"waiting","",null,false,sources);
        var projected=StatusPresentation.Project(view,UiLanguage.TraditionalChinese,100);
        Assert.All(projected.Rows, item=> { Assert.Equal("未連線",item.State); Assert.Equal("未知",item.KvmLight); Assert.False(item.Blink); Assert.Equal("#F5F5F5",item.Background); });
        Assert.False(projected.Alarm); Assert.Empty(projected.AlarmList);
    }
    [Theory][InlineData(0)][InlineData(3)][InlineData(8)][InlineData(14)]
    public void DynamicListsSummaryAndLanguageSwitchUseSameCoreIdentity(int count)
    {
        var ids = count == 8 ? Enumerable.Range(1,6).Select(i=>$"DFU-{i:00}").Concat(new[]{"FCT-01","BT-01"}).ToArray() : Enumerable.Range(1,count).Select(i=>$"DFU-{i:00}").ToArray();
        var rows = ids.Select(id => { var row=Row(); row["device"]=id; row["is_frozen"]=true; return Source(row) with { Station = id.Split('-')[0] }; }).ToArray();
        var view = new StatusView(0,true,null,null,"ok","",null,false,rows);
        var en=StatusPresentation.Project(view,UiLanguage.English); var zh=StatusPresentation.Project(view,UiLanguage.TraditionalChinese);
        Assert.Equal(ids,en.Rows.Select(r=>r.Device)); Assert.Equal(ids,zh.Rows.Select(r=>r.Device)); Assert.Equal(count,en.Rows.Count);
        Assert.Contains($"Alerts {count}",en.Summary); Assert.Contains($"異常 {count}",zh.Summary);
        foreach(var id in ids) { Assert.Contains(id,en.Banner+en.AlarmList); Assert.Contains(id,zh.Banner+zh.AlarmList); }
    }
    [Theory][InlineData("waiting",true)][InlineData("failed",false)][InlineData("invalid_host",false)]
    public void OfflineBannerMatchesSpecAndIndicatorHiding(string indicator,bool visible)
    {
        var view=new StatusView(0,false,null,null,indicator,"","socket failure",false,new[]{Source(Row())});
        var result=StatusPresentation.Project(view,UiLanguage.TraditionalChinese);
        Assert.Equal("Core 未啟動",result.Banner); Assert.Equal("請按「重新連線」；仍失敗請通知 TE",result.Hint); Assert.Equal(visible,result.ShowBanner); Assert.False(result.Alarm);
        var empty=StatusPresentation.Project(view with { Rows=[] },UiLanguage.TraditionalChinese);
        Assert.Equal("⚠ 未連上服務",empty.Banner); Assert.Equal("請按 🔄 重試",empty.Hint); Assert.Empty(empty.Rows);
    }
}

public class FeedbackTests
{
    [Fact]
    public void CapacityIsBoundedAndExistingMessagesSwitchLanguage()
    {
        var buffer = new FeedbackBuffer(); buffer.Append(new string('x',FeedbackBuffer.Capacity*2));
        Assert.Equal(FeedbackBuffer.Capacity,buffer.Render(UiLanguage.English).Length);
        buffer.Append("設定已保存；目標：settings.json");
        Assert.Contains("Settings saved; target: settings.json",buffer.Render(UiLanguage.English));
        Assert.Contains("設定已保存；目標：settings.json",buffer.Render(UiLanguage.TraditionalChinese));
    }
    [Fact]
    public async Task SeparateStorageInstancesSerializeSameLogFile()
    {
        var root=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"));
        try {
            var paths=new ClientPaths(root);
            var results=await Task.WhenAll(Enumerable.Range(0,100).Select(i=>Task.Run(()=>new ClientStorage(paths).Log($"unique-{i:000}"))));
            Assert.All(results,Assert.Null);
            var lines=File.ReadAllLines(paths.LogFile); Assert.Equal(100,lines.Length);
            foreach(var i in Enumerable.Range(0,100)) Assert.Single(lines,line=>line.EndsWith($"unique-{i:000}",StringComparison.Ordinal));
        } finally { if(Directory.Exists(root)) Directory.Delete(root,true); }
    }
}
