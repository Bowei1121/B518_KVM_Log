using System.Windows;
using Monitor.Common;

namespace Monitor.Wpf;
public partial class App : Application
{
    private ClientStorage? exceptionStorage;
    private string? initializationError;
    public App()
    {
        try { exceptionStorage = new ClientStorage(new ClientPaths()); }
        catch (Exception e) { initializationError = "LocalApplicationData/B518/MonitorWpf/logs/client.log：" + e.Message; }
        DispatcherUnhandledException += (_, e) => ExceptionLogging.Record(e.Exception,
            text => exceptionStorage?.Log(text) ?? initializationError,
            failure => MessageBox.Show(failure, "用戶端記錄失敗"));
        // Do not set Handled: retain WPF's default termination policy.
    }
}
