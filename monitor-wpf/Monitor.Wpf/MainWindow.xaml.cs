using System.Globalization;
using System.Windows;
using Monitor.Common;

namespace Monitor.Wpf;
public partial class MainWindow : Window
{
    private ClientStorage? storage;
    private StatusClient? statusClient;
    private bool closing;
    private ClientPaths? clientPaths;
    public MainWindow()
    {
        InitializeComponent();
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
            Feedback.AppendText($"解析用戶端資料路徑失敗；目標：LocalApplicationData/B518/MonitorWpf；原因：{e.Message}\n");
        }
        Closed += async (_, _) =>
        {
            closing = true;
            if (statusClient is not null)
            {
                statusClient.Changed -= StatusChanged;
                await statusClient.DisposeAsync();
            }
            Record("用戶端關閉。");
        };
    }
    private void ShowSettings(CoreSettings settings)
    {
        HostInput.Text = settings.Host;
        PortInput.Text = settings.Port.ToString(CultureInfo.InvariantCulture);
        CurrentAddress.Text = $"目前設定的 Core 位址：{settings.Host}:{settings.Port}";
    }
    private void Record(string message)
    {
        var error = storage?.Log(message);
        if (error is not null) Feedback.AppendText(error + "\n");
    }
    private void Report(string message)
    {
        Feedback.AppendText(message + "\n");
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
                Dispatcher.BeginInvoke(new Action(() => { if (!closing) Feedback.AppendText(failure + "\n"); }));
        });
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
            CoreState.Text = view.Banner;
            var offlineBanner = !view.Live && view.Rows.Count > 0;
            CoreState.Background = offlineBanner ? System.Windows.Media.Brushes.DarkSlateGray : System.Windows.Media.Brushes.Transparent;
            CoreState.Foreground = offlineBanner ? System.Windows.Media.Brushes.White : System.Windows.Media.Brushes.DimGray;
            CoreIndicator.Text = view.Indicator;
            CoreIndicator.Foreground = view.Indicator == "stopped_long" ? System.Windows.Media.Brushes.Red :
                view.Indicator == "waiting" ? System.Windows.Media.Brushes.DarkOrange :
                view.Live ? System.Windows.Media.Brushes.Green : System.Windows.Media.Brushes.DimGray;
            CoreDetail.Text = view.Live ? (view.CoreRestarted ? "Core 重啟／恢復；設備狀態依新資料更新。" : "已取得有效 core_status。") :
                $"請按 🔄 重試\n{view.Error}";
            StationRows.ItemsSource = view.Rows;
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
