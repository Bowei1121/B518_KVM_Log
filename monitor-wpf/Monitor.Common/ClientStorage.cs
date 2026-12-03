using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Monitor.Common;

public sealed record CoreSettings(string Host = "127.0.0.1", int Port = 5000)
{
    public static CoreSettings Validate(string? host, string? port)
    {
        host = host?.Trim();
        port = port?.Trim();
        if (string.IsNullOrEmpty(host)) throw new ArgumentException("Core 位址不可空白。");
        if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase)) host = "127.0.0.1";
        if (!IPAddress.TryParse(host, out _) && Uri.CheckHostName(host) == UriHostNameType.Unknown)
            throw new ArgumentException("Core 位址格式無效。");
        if (host != "127.0.0.1")
            throw new ArgumentException("Core 僅接受本機連線；請使用 127.0.0.1 或 localhost（正規化為 127.0.0.1）。");
        if (!int.TryParse(port, NumberStyles.None, CultureInfo.InvariantCulture, out var number) || number is < 1 or > 65535)
            throw new ArgumentException("Core 埠必須為 1–65535 的整數。");
        return new CoreSettings(host, number);
    }
}

public sealed record StorageResult<T>(T? Value, string? Error)
{
    public bool Success => Error is null;
}

public sealed class ClientPaths
{
    public string Root { get; }
    public string SettingsFile => Path.Combine(Root, "settings.json");
    public string LogDirectory => Path.Combine(Root, "logs");
    public string LogFile => Path.Combine(LogDirectory, "client.log");
    public ClientPaths(string? root = null)
    {
        var local = root ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(local)) throw new IOException("無法解析 LocalApplicationData 路徑。");
        Root = Path.GetFullPath(root is null ? Path.Combine(local, "B518", "MonitorWpf") : local);
    }
}

public sealed class ClientStorage(ClientPaths paths)
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };
    private static bool Expected(Exception e) => e is IOException or UnauthorizedAccessException or JsonException or ArgumentException or NotSupportedException or System.Security.SecurityException;
    private static string Failure(string operation, string path, Exception e) => $"{operation}失敗；目標：{path}；原因：{e.Message}";

    public StorageResult<CoreSettings> Load()
    {
        try
        {
            string json;
            try { json = File.ReadAllText(paths.SettingsFile); }
            catch (FileNotFoundException) { return new(new CoreSettings(), null); }
            catch (DirectoryNotFoundException) when (!File.Exists(paths.Root) && !Directory.Exists(paths.Root))
            { return new(new CoreSettings(), null); }
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object ||
                !document.RootElement.TryGetProperty("Host", out _) || !document.RootElement.TryGetProperty("Port", out _))
                throw new JsonException("設定必須包含 Host 與 Port。");
            var settings = JsonSerializer.Deserialize<CoreSettings>(json, JsonOptions) ?? throw new JsonException("設定不可為 null。");
            return new(CoreSettings.Validate(settings.Host, settings.Port.ToString(CultureInfo.InvariantCulture)), null);
        }
        catch (Exception e) when (Expected(e)) { return new(null, Failure("讀取設定", paths.SettingsFile, e)); }
    }

    public StorageResult<CoreSettings> Save(CoreSettings settings)
    {
        string? temporary = null;
        try
        {
            var valid = CoreSettings.Validate(settings.Host, settings.Port.ToString(CultureInfo.InvariantCulture));
            Directory.CreateDirectory(paths.Root);
            temporary = Path.Combine(paths.Root, $"settings.{Guid.NewGuid():N}.tmp");
            File.WriteAllText(temporary, JsonSerializer.Serialize(valid, JsonOptions));
            File.Move(temporary, paths.SettingsFile, true);
            return new(valid, null);
        }
        catch (Exception e) when (Expected(e)) { return new(null, Failure("保存設定", paths.SettingsFile, e)); }
        finally
        {
            if (temporary is not null)
                try { File.Delete(temporary); } catch (Exception e) when (Expected(e)) { /* 主錯誤仍由結果回傳。 */ }
        }
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, object> LogLocks = new(StringComparer.OrdinalIgnoreCase);

    // 呼叫者直接顯示錯誤，不將 logger 失敗再次送回 logger。
    public string? Log(string message)
    {
        try
        {
            lock (LogLocks.GetOrAdd(Path.GetFullPath(paths.LogFile), _ => new object()))
            {
            Directory.CreateDirectory(paths.LogDirectory);
            File.AppendAllText(paths.LogFile, $"{DateTimeOffset.UtcNow:O} {message.Replace("\r", " ").Replace("\n", " ")}{Environment.NewLine}");
            }
            return null;
        }
        catch (Exception e) when (Expected(e)) { return Failure("寫入用戶端記錄", paths.LogFile, e); }
    }
}
