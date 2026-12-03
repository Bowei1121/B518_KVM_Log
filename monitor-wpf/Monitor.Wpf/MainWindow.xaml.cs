using System.Globalization;
using System.Windows;
using Monitor.Common;

namespace Monitor.Wpf;
public partial class MainWindow : Window
{
    private ClientStorage? storage;
    private StatusClient? statusClient;
    private bool closing, cleaned;
    private CoreSettings appliedSettings = new();
    private readonly FeedbackBuffer feedback = new();
    private readonly System.Collections.ObjectModel.ObservableCollection<PresentedStation> displayedRows = [];
    private UiLanguage language = UiLanguage.English;
    private readonly System.Windows.Threading.DispatcherTimer displayTimer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private static System.Windows.Media.Brush Brush(string color) => (System.Windows.Media.Brush)new System.Windows.Media.BrushConverter().ConvertFromString(color)!;
    private string T(string zh, string en) => StatusPresentation.Text(language, zh, en);
    private void AppendFeedback(string text)
    {
        feedback.Append(text);
        Feedback.Text = feedback.Render(language);
        Feedback.ScrollToEnd();
    }
    private void ChangeLanguage(object sender, RoutedEventArgs e)
    {
        language = language == UiLanguage.English ? UiLanguage.TraditionalChinese : UiLanguage.English;
        RefreshLanguage(); Feedback.Text = feedback.Render(language); Render();
    }
    private void RefreshLanguage()
    {
        ReconnectButton.Content = T("重新連線", "Reconnect"); LanguageButton.Content = T("🌐 繁體中文", "🌐 English");
        PanelTitle.Text = T("測試機台即時狀態", "Live Station Status");
        HostLabel.Text = T("Core 位址", "Core host"); PortLabel.Text = T("埠", "Port");
        SaveButton.Content = T("保存設定", "Save"); TestButton.Content = T("測試連線", "Test connection");
        FeedbackLabel.Text = T("操作與錯誤提示", "System & Operation Log");
        StatisticsHint.Text = T("讀取統計為既有觀察資料；詳細資訊請展開設備或查看 tooltip。", "Statistics are from existing observations; expand a device or hover its row for details.");
        if (clientPaths is not null) Locations.Text = T("設定：", "Settings: ") + clientPaths.SettingsFile + "\n" + T("用戶端記錄：", "Client log: ") + clientPaths.LogFile;
        TopAddress.Text = $"{appliedSettings.Host}:{appliedSettings.Port}";
        CurrentAddress.Text = statusClient is null ? T("目前無有效已載入設定；編輯欄為預設值。", "No valid loaded settings; fields contain defaults.") : T("目前 Core 位址：", "Current Core address: ") + TopAddress.Text;
    }
    private void Render()
    {
        if (closing) return;
        var view = statusClient?.View ?? new StatusView(0,false,null,null,"invalid_host","",null,false,[]);
        var projected = StatusPresentation.Project(view, language, statusClient?.SnapshotAge ?? 0);
        while (displayedRows.Count > projected.Rows.Count) displayedRows.RemoveAt(displayedRows.Count - 1);
        for (var i = 0; i < projected.Rows.Count; i++)
            if (i >= displayedRows.Count) displayedRows.Add(projected.Rows[i]);
            else if (displayedRows[i] != projected.Rows[i]) displayedRows[i] = projected.Rows[i];
        AlarmIcon.Text = projected.Alarm ? string.Join("", projected.Rows.Where(row => row.Foreground == "#FFFFFF").Select(row=>row.Icon).Distinct()) : "";
        AlarmIcon.Visibility = projected.Alarm ? Visibility.Visible : Visibility.Collapsed;
        AlarmList.Text = projected.AlarmList; AlarmList.ToolTip = projected.AlarmList;
        AlarmList.Visibility = projected.Alarm && projected.Rows.Count(row=>row.Foreground=="#FFFFFF")>1 ? Visibility.Visible : Visibility.Collapsed;
        Banner.Height = projected.Alarm ? 120 : double.NaN;
        Summary.Text = projected.Summary; CoreState.Text = projected.Banner; BannerHint.Text = projected.Hint;
        Banner.Visibility = projected.ShowBanner && (!view.Live || projected.Alarm) ? Visibility.Visible : Visibility.Collapsed;
        Banner.Background = Brush(projected.Alarm ? "#B71C1C" : "#37474F");
        Banner.BorderThickness = projected.Alarm ? new Thickness(0) : new Thickness(6,0,0,0);
        CoreIndicator.Text = view.Live ? T("● 服務已連線", "● Service connected") : view.Indicator switch { "starting" => T("啟動等待中", "Starting"), "waiting" => T("等待服務", "Waiting"), _ => T("服務未連線", "Service disconnected") };
        CoreIndicator.Foreground = Brush(view.Live ? "#2E7D32" : view.Indicator == "stopped_long" ? "#B71C1C" : view.Indicator == "waiting" ? "#EF6C00" : "#616161");
        UpdateScrollHints();
        var notice = view.Live ? statusClient?.RecentEvent : null;
        CoreDetail.Text = notice == "restart" ? T("Core uptime 減少；狀態依新資料更新，不代表設備修復。", "Core uptime decreased; new status does not establish device repair.") : notice == "recovery" ? T("Core 重新連線／恢復；狀態依新資料更新，不代表設備修復。", "Core reconnected / recovered; new status does not establish device repair.") : view.Live ? T("已取得有效 core_status。", "Valid core_status received.") : T("無可用即時狀態；請檢查位址或重新連線。無法僅由連線失敗判定根因。", "No live status; check address or reconnect. A connection failure alone does not identify its cause.") + "\n" + view.Error;
    }
    private ClientPaths? clientPaths;
    public MainWindow()
    {
        InitializeComponent();
        StationRows.ItemsSource = displayedRows; StatisticsRows.ItemsSource = displayedRows;
        ShowSettings(new CoreSettings());
        try
        {
            var paths = new ClientPaths();
            clientPaths = paths;
            Locations.Text = $"設定：{paths.SettingsFile}\n用戶端記錄：{paths.LogFile}";
            storage = new ClientStorage(paths);
            Record("用戶端啟動。");
            var loaded = storage.Load();
            if (loaded.Success)
            {
                ShowSettings(loaded.Value!);
                StartStatus(loaded.Value!);
                Record($"讀取設定成功；目標：{paths.SettingsFile}");
            }
            else
            {
                CurrentAddress.Text = "目前無有效已載入設定；編輯欄為預設值。";
                Report(loaded.Error!);
            }
        }
        catch (Exception e) when (e is System.IO.IOException or ArgumentException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            CurrentAddress.Text = "目前無有效已載入設定；編輯欄為預設值。";
            AppendFeedback($"解析用戶端資料路徑失敗；目標：LocalApplicationData/B518/MonitorWpf；原因：{e.Message}");
        }
        RefreshLanguage(); Render();
        displayTimer.Tick += DisplayTick; displayTimer.Start();
        Closing += BeforeClosing;
    }
    private void StationScrolled(object sender, System.Windows.Controls.ScrollChangedEventArgs e) => UpdateScrollHints();
    private void UpdateScrollHints()
    {
        if (StationScroll is null || ScrollMarks is null) return;
        ScrollMarks.Children.Clear();
        var hidden = new List<string>(); var hiddenAlarm = false;
        for (var i=0; i<displayedRows.Count; i++)
        {
            var row=displayedRows[i]; var top=4+i*60;
            var outside=top+56 <= StationScroll.VerticalOffset || top >= StationScroll.VerticalOffset+StationScroll.ViewportHeight;
            if (!outside) continue;
            hidden.Add(row.Device);
            if (row.Foreground != "#FFFFFF") continue;
            hiddenAlarm=true;
            var mark=new System.Windows.Shapes.Rectangle { Width=9, Height=6, Fill=Brush("#B71C1C") };
            System.Windows.Controls.Canvas.SetTop(mark, top/Math.Max(1,StationScroll.ExtentHeight)*Math.Max(0,StationScroll.ViewportHeight-6));
            ScrollMarks.Children.Add(mark);
        }
        ScrollHint.Text = hidden.Count==0 ? "" : T($"另有 {hidden.Count} 台在畫面外；請捲動查看", $"{hidden.Count} devices outside view; scroll to see");
        ScrollHint.Foreground=Brush(hiddenAlarm ? "#B71C1C" : "#546E7A");
        var suffix=T(" · 請捲動查看其他異常", " · Scroll to see other alerts");
        BannerHint.Text=BannerHint.Text.Replace(suffix, "", StringComparison.Ordinal);
        if(hiddenAlarm) BannerHint.Text += suffix;
    }
    private void DisplayTick(object? sender, EventArgs e) => Render();
    private async void BeforeClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (cleaned) return;
        e.Cancel = true;
        if (closing) return;
        closing = true; IsEnabled = false;
        displayTimer.Stop(); displayTimer.Tick -= DisplayTick;
        try
        {
            if (statusClient is not null) { statusClient.Changed -= StatusChanged; await statusClient.DisposeAsync(); }
            Record(T("用戶端關閉。", "Client closed."));
        }
        finally { cleaned = true; Close(); }
    }

    private void ShowSettings(CoreSettings settings)
    {
        appliedSettings = settings;
        HostInput.Text = settings.Host;
        PortInput.Text = settings.Port.ToString(CultureInfo.InvariantCulture);
        RefreshLanguage();
    }
    private void Record(string message)
    {
        var error = storage?.Log(message);
        if (error is not null) AppendFeedback(error);
    }
    private void Report(string message)
    {
        AppendFeedback(message);
        Record(message);
    }
    private void SaveSettings(object sender, RoutedEventArgs e)
    {
        if (storage is null) { Report("保存設定失敗；目標：LocalApplicationData/B518/MonitorWpf/settings.json；原因：資料路徑未能初始化。"); return; }
        CoreSettings valid;
        try { valid = CoreSettings.Validate(HostInput.Text, PortInput.Text); }
        catch (ArgumentException error) { Report($"驗證設定失敗；目標：{HostInput.Text}:{PortInput.Text}；原因：{error.Message}"); return; }
        var result = storage.Save(valid);
        if (!result.Success) { Report(result.Error!); return; }
        ShowSettings(result.Value!);
        Report($"設定已保存；目標：{clientPaths!.SettingsFile}。");
        if (statusClient is null) StartStatus(result.Value!);
        else _ = statusClient.ReconnectAsync(result.Value!);
    }

    private void StartStatus(CoreSettings settings)
    {
        statusClient = new StatusClient(settings, log: text =>
        {
            var failure = storage?.Log(text);
            if (failure is not null && !closing)
                Dispatcher.BeginInvoke(new Action(() => { if (!closing) AppendFeedback(failure); }));
        });
        RefreshLanguage();
        statusClient.Changed += StatusChanged;
        StatusChanged(statusClient.View);
        statusClient.Start();
    }
    private void StatusChanged(StatusView view)
    {
        if (closing) return;
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (closing || statusClient is null || view.Generation != statusClient.View.Generation) return;
            Render();
        }));
    }
    private async void TestConnection(object sender, RoutedEventArgs e)
    {
        if (statusClient is null) { Report("尚無有效設定，請先保存設定。"); return; }
        var success = await statusClient.TestConnectionAsync();
        if (!closing) Report(success ? "ping 測試成功；設備即時狀態仍以 core_status 為準。" : "測試未成功或 channel 忙碌，請重試。");
    }
    private async void Reconnect(object sender, RoutedEventArgs e)
    {
        if (statusClient is null) { Report("尚無有效設定，請先保存設定。"); return; }
        await statusClient.ReconnectAsync();
    }
}
