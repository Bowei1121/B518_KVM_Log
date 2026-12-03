using System.Collections.Specialized;
using System.Text.Json;
using Xunit;
namespace Monitor.Common.Tests;

public class RevisionTests
{
    [Theory][InlineData(false)][InlineData(true)]
    public async Task SynchronousAndEmptyCleanupAlwaysQueueFinalClose(bool work)
    {
        var coordinator = new CloseCoordinator(); var queue = new Queue<Action>(); int cleaned=0, closed=0;
        Task Cleanup() { if(work) cleaned++; return Task.CompletedTask; }
        await coordinator.RequestAsync(Cleanup, queue.Enqueue, () => { Assert.True(coordinator.AllowsClose); closed++; });
        await coordinator.RequestAsync(Cleanup, queue.Enqueue, () => closed++);
        Assert.False(coordinator.AllowsClose); Assert.Equal(0,closed); Assert.Single(queue); Assert.Equal(work?1:0,cleaned);
        queue.Dequeue()();
        await coordinator.RequestAsync(Cleanup,queue.Enqueue,()=>closed++);
        Assert.Equal(1,closed); Assert.Empty(queue);
    }
    [Fact]
    public async Task AsyncCleanupAndRepeatedRequestsScheduleOnlyOnce()
    {
        var coordinator=new CloseCoordinator(); var signal=new TaskCompletionSource(); var queue=new Queue<Action>(); int cleaned=0,closed=0;
        async Task Cleanup() { cleaned++; await signal.Task; }
        var pending=coordinator.RequestAsync(Cleanup,queue.Enqueue,()=>closed++);
        await coordinator.RequestAsync(Cleanup,queue.Enqueue,()=>closed++);
        Assert.Empty(queue); Assert.Equal(0,closed); signal.SetResult(); await pending;
        await coordinator.RequestAsync(Cleanup,queue.Enqueue,()=>closed++);
        Assert.Equal(1,cleaned); Assert.Single(queue); Assert.False(coordinator.AllowsClose);
        queue.Dequeue()(); Assert.Equal(1,closed); Assert.True(coordinator.AllowsClose);
    }
    private static StatusView View(int count=1)
    {
        var data=FakeCore.Data(count);
        var rows=data["stations"]!.AsArray().Select(node => new StationView(node!["device"]!.GetValue<string>(),"DFU","192.0.2.1","","","",JsonSerializer.SerializeToElement(node))).ToArray();
        return new(0,true,null,null,"ok","",null,false,rows);
    }
    [Theory][InlineData(UiLanguage.English)][InlineData(UiLanguage.TraditionalChinese)]
    public void OfflineSummaryRetainsDeviceCountAndRecoveryRestoresCounts(UiLanguage language)
    {
        var en=language==UiLanguage.English;
        foreach(var count in new[]{0,8})
        {
            var view=View(count);
            Assert.Equal(en?$"Devices {count}　Alerts -　KVM offline -":$"設備 {count}　異常 -　KVM 未連線 -",StatusPresentation.Project(view with { Live=false },language).Summary);
            Assert.Equal(en?$"Devices {count}　Alerts {count}　KVM offline {count}":$"設備 {count}　異常 {count}　KVM 未連線 {count}",StatusPresentation.Project(view,language).Summary);
        }
    }
    [Theory][InlineData(UiLanguage.English)][InlineData(UiLanguage.TraditionalChinese)]
    public void KvmSemanticLocalizationAndAllOutputsExcludeIp(UiLanguage language)
    {
        var en=language==UiLanguage.English; var view=View();
        foreach(bool? connected in new bool?[]{true,false,null})
        {
            var node=FakeCore.Data()["stations"]![0]!.DeepClone(); node["is_connected"]=connected??false;
            var row=view.Rows[0] with { Current=JsonSerializer.SerializeToElement(node) };
            var result=StatusPresentation.Project(view with { Live=connected.HasValue, Rows=[row] },language);
            var item=Assert.Single(result.Rows);
            Assert.Equal(connected,item.KvmConnected);
            Assert.Equal(connected is null ? en?"N/A":"未知" : connected.Value ? en?"Online":"已連線" : en?"Offline":"未連線",item.KvmLight);
            Assert.DoesNotContain("192.0.2.1",result.ToString()+item);
            if(connected.HasValue) { Assert.Equal(en?"Frame frozen":"畫面凍結",item.State); Assert.Contains(en?$"KVM offline {(connected.Value?0:1)}":$"KVM 未連線 {(connected.Value?0:1)}",result.Summary); }
        }
    }
    [Fact]
    public void StableRowsUpdateCountdownAndTooltipWithoutCollectionOrBlinkNotifications()
    {
        var row=StatusPresentation.Project(View(),UiLanguage.English).Rows[0];
        var rows=new StationRowCollection(); rows.Apply([row]); var original=rows[0];
        var changes=new List<string?>(); var collections=new List<NotifyCollectionChangedAction>();
        original.PropertyChanged+=(_,e)=>changes.Add(e.PropertyName); rows.CollectionChanged+=(_,e)=>collections.Add(e.Action);
        rows.Apply([row with { State="Retry in 3s",Tooltip="countdown 3" }]);
        Assert.Same(original,rows[0]); Assert.Single(rows); Assert.Empty(collections);
        Assert.Equal(new[]{"State","Tooltip"},changes); Assert.Equal("countdown 3",original.Tooltip);
        changes.Clear(); rows.Apply([row with { State="Retry in 3s",Tooltip="countdown 3" }]); Assert.Empty(changes);
    }
    [Fact]
    public void StableRowsSurviveReorderAddRemoveLanguageOfflineAndRecovery()
    {
        var view=View(3); var rows=new StationRowCollection(); rows.Apply(StatusPresentation.Project(view,UiLanguage.English).Rows);
        var first=rows[0]; var second=rows[1];
        rows.Apply(StatusPresentation.Project(view with { Rows=[view.Rows[1],view.Rows[0]] },UiLanguage.English).Rows);
        Assert.Equal(2,rows.Count); Assert.Same(second,rows[0]); Assert.Same(first,rows[1]);
        rows.Apply(StatusPresentation.Project(view,UiLanguage.TraditionalChinese).Rows); Assert.Same(first,rows[0]); Assert.Equal("畫面凍結",first.State);
        rows.Apply(StatusPresentation.Project(view with { Live=false },UiLanguage.TraditionalChinese).Rows); Assert.Same(first,rows[0]); Assert.Equal("未知",first.KvmLight);
        rows.Apply(StatusPresentation.Project(view,UiLanguage.English).Rows); Assert.Same(first,rows[0]); Assert.Equal("Frame frozen",first.State);
    }
}
