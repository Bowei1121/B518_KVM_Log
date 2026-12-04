using System.Reflection;

namespace Monitor.Common;

public static class MonitorStartupLog
{
    // The caller supplies the application assembly, never the logger's assembly.
    public static string Format(Assembly applicationAssembly)
    {
        var version = applicationAssembly.GetName().Version?.ToString() ?? applicationAssembly.ImageRuntimeVersion;
        var build = applicationAssembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        return $"Monitor started version={Ascii(version)} build={Ascii(string.IsNullOrEmpty(build) ? version : build)}";
    }

    // Preserve metadata as escaped ASCII, including whitespace, without adding log lines.
    private static string Ascii(string value) => string.Concat(value.Select(c =>
        c is >= '!' and <= '~' && c != '\\' ? c.ToString() : $"\\u{(int)c:X4}"));
}
