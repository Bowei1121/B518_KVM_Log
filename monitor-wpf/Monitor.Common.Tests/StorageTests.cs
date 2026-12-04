using Monitor.Common;
using Xunit;

namespace Monitor.Common.Tests;

public sealed class StorageTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "monitor-tests-" + Guid.NewGuid().ToString("N"));
    private ClientPaths Paths => new(root);
    private ClientStorage Store => new(Paths);
    public void Dispose() { if (Directory.Exists(root)) Directory.Delete(root, true); else if (File.Exists(root)) File.Delete(root); }

    [Theory]
    [InlineData(null)]
    [InlineData("2.3.4+abc123")]
    [InlineData("組建\r\n beta")]
    public void MonitorStartupAppendsOneAsciiLineWithExistingUtcPrefix(string? build)
    {
        var assembly = System.Reflection.Emit.AssemblyBuilder.DefineDynamicAssembly(
            new System.Reflection.AssemblyName("SyntheticMonitor") { Version = new Version(2, 3, 4, 5) },
            System.Reflection.Emit.AssemblyBuilderAccess.Run);
        if (build is not null)
            assembly.SetCustomAttribute(new System.Reflection.Emit.CustomAttributeBuilder(
                typeof(System.Reflection.AssemblyInformationalVersionAttribute).GetConstructor([typeof(string)])!, [build]));
        var message = MonitorStartupLog.Format(assembly);
        var expectedBuild = build is null ? "2.3.4.5" : build == "2.3.4+abc123" ? build : @"\u7D44\u5EFA\u000D\u000A\u0020beta";
        Assert.Equal($"Monitor started version=2.3.4.5 build={expectedBuild}", message);
        var before = DateTimeOffset.UtcNow;
        Assert.Null(Store.Log(message));
        Assert.Null(new ClientStorage(Paths).Log(message));
        var after = DateTimeOffset.UtcNow;
        var lines = File.ReadAllLines(Paths.LogFile);
        Assert.Equal(2, lines.Length);
        foreach (var line in lines)
        {
            var split = line.IndexOf(' ');
            var at = DateTimeOffset.ParseExact(line[..split], "O", System.Globalization.CultureInfo.InvariantCulture);
            Assert.Equal(TimeSpan.Zero, at.Offset);
            Assert.InRange(at, before, after);
            Assert.Equal(message, line[(split + 1)..]);
            Assert.All(message, c => Assert.InRange((int)c, 32, 126));
        }
    }
    [Fact]
    public void MissingSettingsUsesDefaultsWithoutCreatingFiles()
    {
        var result = Store.Load();
        Assert.True(result.Success);
        Assert.Equal(new CoreSettings("127.0.0.1", 5000), result.Value);
        Assert.False(Directory.Exists(root));
    }
    [Fact]
    public void SaveAndReloadInNewInstanceNormalizesLocalhost()
    {
        var saved = Store.Save(new CoreSettings("localhost", 65535));
        Assert.True(saved.Success);
        Assert.Equal(new CoreSettings("127.0.0.1", 65535), new ClientStorage(Paths).Load().Value);
        Assert.True(Store.Save(new CoreSettings(Port: 1)).Success);
        Assert.Equal(1, Store.Load().Value!.Port);
    }
    [Theory]
    [InlineData("")][InlineData("{")][InlineData("null")][InlineData("{}")]
    [InlineData("{\"Host\":\"127.0.0.1\"}")]
    [InlineData("{\"Port\":5000}")]
    [InlineData("{\"Host\":\"127.0.0.1\",\"Port\":\"5000\"}")]
    [InlineData("{\"Host\":\"127.0.0.1\",\"Port\":true}")]
    [InlineData("{\"Host\":\"127.0.0.1\",\"Port\":null}")]
    [InlineData("{\"Host\":\"127.0.0.1\",\"Port\":5000,\"Unknown\":true}")]
    [InlineData("{\"Host\":null,\"Port\":5000}")]
    [InlineData("{\"Host\":\"192.168.1.1\",\"Port\":5000}")]
    [InlineData("{\"Host\":\"127.0.0.1\",\"Port\":0}")]
    public void CorruptionIsReportedWithoutOverwriting(string content)
    {
        Directory.CreateDirectory(root);
        File.WriteAllText(Paths.SettingsFile, content);
        var result = Store.Load();
        Assert.False(result.Success);
        Assert.Null(result.Value);
        Assert.Contains("讀取設定", result.Error!);
        Assert.Contains(Paths.SettingsFile, result.Error!);
        Assert.Contains("原因：", result.Error!);
        Assert.Equal(content, File.ReadAllText(Paths.SettingsFile));
    }
    [Theory]
    [InlineData(null)][InlineData("")][InlineData(" ")][InlineData("http://localhost")]
    public void InvalidHostIsRejected(string? host) => Assert.Throws<ArgumentException>(() => CoreSettings.Validate(host, "5000"));
    [Theory]
    [InlineData("0.0.0.0")][InlineData("[::1]")][InlineData("::1")][InlineData("127.0.0.2")][InlineData("192.168.1.1")][InlineData("example.com")]
    public void UnsupportedTargetsExplainLocalPolicy(string host) => Assert.Contains("Core 僅接受本機連線", Assert.Throws<ArgumentException>(() => CoreSettings.Validate(host, "5000")).Message);
    [Theory]
    [InlineData(null)][InlineData("")][InlineData("0")][InlineData("65536")][InlineData("-1")][InlineData("abc")]
    public void InvalidPortIsRejected(string? port) => Assert.Throws<ArgumentException>(() => CoreSettings.Validate("127.0.0.1", port));
    [Theory]
    [InlineData("5000 ")][InlineData(" 5000")][InlineData(" 5000 ")]
    public void PortWhitespaceIsNormalized(string port)
    {
        var settings = CoreSettings.Validate(" localhost ", port);
        Assert.Equal(new CoreSettings("127.0.0.1", 5000), settings);
        Assert.True(Store.Save(settings).Success);
        Assert.Equal(settings, Store.Load().Value);
    }
    [Fact]
    public void SaveRejectsInvalidSettingsAndPreservesPreviousFile()
    {
        Assert.True(Store.Save(new CoreSettings()).Success);
        Assert.False(Store.Save(new CoreSettings("example.com")).Success);
        Assert.Equal(new CoreSettings(), Store.Load().Value);
    }
    [Fact]
    public void SettingsDirectoryInPlaceOfFileReproducesReadAndWriteFailures()
    {
        Directory.CreateDirectory(Paths.SettingsFile);
        Assert.Contains(Paths.SettingsFile, Store.Load().Error!);
        Assert.Contains("讀取設定", Store.Load().Error!);
        Assert.Contains(Paths.SettingsFile, Store.Save(new CoreSettings()).Error!);
        Assert.Empty(Directory.GetFiles(root, "*.tmp"));
    }
    [Fact]
    public void FileInPlaceOfRootReproducesDirectoryCreationFailure()
    {
        File.WriteAllText(root, "blocked");
        Assert.False(Store.Save(new CoreSettings()).Success);
        Assert.Contains(Paths.LogFile, Store.Log("startup")!);
        Assert.Equal("blocked", File.ReadAllText(root));
    }
    [Fact]
    public void InjectedPathsAndLogAppendStayUnderRoot()
    {
        Assert.Equal(Path.GetFullPath(root), Paths.Root);
        Assert.Equal(Path.Combine(root, "settings.json"), Paths.SettingsFile);
        Assert.Null(Store.Log("startup"));
        Assert.Null(new ClientStorage(Paths).Log("settings loaded"));
        var lines = File.ReadAllLines(Paths.LogFile);
        Assert.Equal(2, lines.Length);
        Assert.Contains("startup", lines[0]);
        Assert.Contains("settings loaded", lines[1]);
    }
    [Fact]
    public void LogDirectoryFailureHasOperationPathAndReason()
    {
        Directory.CreateDirectory(root);
        File.WriteAllText(Paths.LogDirectory, "blocked");
        var error = Store.Log("event");
        Assert.Contains("寫入用戶端記錄", error!);
        Assert.Contains(Paths.LogFile, error!);
        Assert.Contains("原因：", error!);
    }
    [Fact]
    public void LogWriteFailureIsReturnedWithoutRecursion()
    {
        Directory.CreateDirectory(Paths.LogFile);
        Assert.Contains(Paths.LogFile, Store.Log("event")!);
    }
}
