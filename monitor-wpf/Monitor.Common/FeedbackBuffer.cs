namespace Monitor.Common;

// Keep original messages so changing language also updates existing feedback.
public sealed class FeedbackBuffer
{
    public const int Capacity = 16000;
    private string text = "";
    public void Append(string message)
    {
        text += message + "\n";
        if (text.Length > Capacity) text = text[^Capacity..];
    }
    public string Render(UiLanguage language)
    {
        var rendered = language == UiLanguage.TraditionalChinese ? text : English(text);
        return rendered.Length > Capacity ? rendered[^Capacity..] : rendered;
    }
    public static string English(string value)
    {
        foreach (var (zh, en) in new[] {
            ("Core 僅接受本機連線；請使用 127.0.0.1 或 localhost（正規化為 127.0.0.1）。", "Core only accepts local connections; use 127.0.0.1 or localhost."),
            ("Core 位址不可空白。", "Core host is required."), ("Core 位址格式無效。", "Invalid Core host format."), ("Core 埠必須為 1–65535 的整數。", "Core port must be an integer from 1 to 65535."),
            ("ping 測試成功；設備即時狀態仍以 core_status 為準。", "Ping succeeded; device status still requires core_status."),
            ("測試未成功或 channel 忙碌，請重試。", "Test failed or channel busy; retry."),
            ("尚無有效設定，請先保存設定。", "No valid settings; save settings first."),
            ("目前無有效已載入設定；編輯欄為預設值。", "No valid loaded settings; fields contain defaults."),
            ("資料路徑未能初始化。", "Data path was not initialized."), ("無法解析 LocalApplicationData 路徑。", "Cannot resolve LocalApplicationData path."),
            ("用戶端啟動。", "Client started."), ("用戶端關閉。", "Client closed."),
            ("讀取設定成功", "Settings loaded"), ("設定已保存", "Settings saved"),
            ("解析用戶端資料路徑", "Resolve client data path"), ("寫入用戶端記錄", "Write client log"), ("驗證設定", "Validate settings"), ("讀取設定", "Load settings"), ("保存設定", "Save settings"),
            ("設定必須包含 Host 與 Port。", "Settings must contain Host and Port."), ("設定不可為 null。", "Settings cannot be null."),
            ("失敗", " failed"), ("；目標：", "; target: "), ("；原因：", "; reason: ") }) value = value.Replace(zh, en, StringComparison.Ordinal);
        return value;
    }
}
