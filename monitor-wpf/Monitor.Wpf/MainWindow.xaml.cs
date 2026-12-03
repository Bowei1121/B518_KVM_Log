using System.Globalization;
using System.Windows;
using Monitor.Common;

namespace Monitor.Wpf;
public partial class MainWindow : Window
{
    private ClientStorage? storage;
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
        Closed += (_, _) => Record("用戶端關閉。");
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
        Report($"設定已保存；目標：{clientPaths!.SettingsFile}；尚未連線／無可用狀態。");
    }
}
