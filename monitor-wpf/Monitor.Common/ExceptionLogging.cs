namespace Monitor.Common;

public static class ExceptionLogging
{
    // The fallback is called directly; it must never feed a failed logger back into itself.
    public static void Record(Exception exception, Func<string, string?> write, Action<string> reportFailure)
    {
        string? failure;
        try { failure = write(exception.ToString()); }
        catch (Exception e) { failure = "寫入 client.log 失敗：" + e.Message; }
        if (failure is not null)
            try { reportFailure(failure); } catch { /* Preserve the original exception policy. */ }
    }
}
