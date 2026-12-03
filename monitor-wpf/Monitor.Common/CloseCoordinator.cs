namespace Monitor.Common;

public sealed class CloseCoordinator
{
    private enum Phase { Ready, Cleaning, Scheduled, Allowed }
    private Phase phase;
    public bool AllowsClose => phase == Phase.Allowed;
    public async Task RequestAsync(Func<Task> cleanup, Action<Action> enqueue, Action close)
    {
        if (phase != Phase.Ready) return;
        phase = Phase.Cleaning;
        try { await cleanup(); }
        finally
        {
            phase = Phase.Scheduled;
            enqueue(() => { phase = Phase.Allowed; close(); });
        }
    }
}
