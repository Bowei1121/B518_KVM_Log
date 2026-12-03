using System.Collections.ObjectModel;
using System.ComponentModel;
namespace Monitor.Common;

public sealed class StationRow : INotifyPropertyChanged
{
    private PresentedStation value;
    public StationRow(PresentedStation value) => this.value = value;
    public event PropertyChangedEventHandler? PropertyChanged;
    public string Device => value.Device;
    public string Station => value.Station;
    public string State => value.State;
    public string KvmLight => value.KvmLight;
    public string Background => value.Background;
    public string Foreground => value.Foreground;
    public string Accent => value.Accent;
    public string Icon => value.Icon;
    public bool Blink => value.Blink;
    public string Tooltip => value.Tooltip;
    public string Statistics => value.Statistics;
    public bool? KvmConnected => value.KvmConnected;
    public void Update(PresentedStation next)
    {
        var previous = value;
        value = next;
        if (previous.Device != next.Device) PropertyChanged?.Invoke(this, new(nameof(Device)));
        if (previous.Station != next.Station) PropertyChanged?.Invoke(this, new(nameof(Station)));
        if (previous.State != next.State) PropertyChanged?.Invoke(this, new(nameof(State)));
        if (previous.KvmLight != next.KvmLight) PropertyChanged?.Invoke(this, new(nameof(KvmLight)));
        if (previous.Background != next.Background) PropertyChanged?.Invoke(this, new(nameof(Background)));
        if (previous.Foreground != next.Foreground) PropertyChanged?.Invoke(this, new(nameof(Foreground)));
        if (previous.Accent != next.Accent) PropertyChanged?.Invoke(this, new(nameof(Accent)));
        if (previous.Icon != next.Icon) PropertyChanged?.Invoke(this, new(nameof(Icon)));
        if (previous.Blink != next.Blink) PropertyChanged?.Invoke(this, new(nameof(Blink)));
        if (previous.Tooltip != next.Tooltip) PropertyChanged?.Invoke(this, new(nameof(Tooltip)));
        if (previous.Statistics != next.Statistics) PropertyChanged?.Invoke(this, new(nameof(Statistics)));
        if (previous.KvmConnected != next.KvmConnected) PropertyChanged?.Invoke(this, new(nameof(KvmConnected)));
    }
}

public sealed class StationRowCollection : ObservableCollection<StationRow>
{
    public void Apply(IReadOnlyList<PresentedStation> rows)
    {
        var ids = rows.Select(row => row.Device).ToHashSet(StringComparer.Ordinal);
        for (var i = Count - 1; i >= 0; i--) if (!ids.Contains(this[i].Device)) RemoveAt(i);
        for (var i = 0; i < rows.Count; i++)
        {
            var existing = this.FirstOrDefault(row => row.Device == rows[i].Device);
            if (existing is null) Insert(i, new StationRow(rows[i]));
            else
            {
                var index = IndexOf(existing);
                if (index != i) Move(index, i);
                existing.Update(rows[i]);
            }
        }
    }
}
