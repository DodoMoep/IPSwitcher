using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;

namespace IPSwitcher.App.ViewModels;

/// <summary>The results of a scan, one for each address. There can be more than a hundred thousand.</summary>
public sealed class ScanItemCollection : ObservableCollection<ScanItem>
{
    private readonly Dictionary<string, int> _indexes = [];

    public ScanItem? Find(string address) => _indexes.TryGetValue(address, out var index) ? this[index] : null;

    /// <summary>Adds the item or replaces the one with the same address.</summary>
    public void Set(ScanItem item)
    {
        if (_indexes.TryGetValue(item.Address, out var index))
        {
            this[index] = item;
        }
        else
        {
            _indexes.Add(item.Address, Count);
            Add(item);
        }
    }

    /// <summary>Like <see cref="Set"/>, but the table is updated only once at the end.</summary>
    public void SetAll(IEnumerable<ScanItem> items)
    {
        foreach (var item in items)
        {
            if (_indexes.TryAdd(item.Address, Count))
            {
                Items.Add(item);
            }
            else
            {
                Items[_indexes[item.Address]] = item;
            }
        }

        OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
        OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
        OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }

    protected override void ClearItems()
    {
        _indexes.Clear();
        base.ClearItems();
    }
}
