using CommunityToolkit.Mvvm.ComponentModel;
using IPSwitcher.App.Localization;
using IPSwitcher.Core.Scanning;

namespace IPSwitcher.App.ViewModels;

/// <summary>Everything about a device, and what the user wants to remember about it.</summary>
public sealed partial class DeviceViewModel(ScanItem item) : ObservableObject
{
    public string Address => item.Address;

    public IReadOnlyList<DetailRow> Details { get; } = item.Details;

    public string Key { get; } = DeviceKey.Get(item.Result);

    /// <summary>Tells when the note will be shown again.</summary>
    public string KeyText => Loc.Format(Key == item.Address ? "Device_KeyAddress" : "Device_KeyMac", Key);

    public int MaxNameLength => DeviceNote.MaxNameLength;

    public int MaxDescriptionLength => DeviceNote.MaxDescriptionLength;

    [ObservableProperty]
    public partial string Name { get; set; } = item.CustomName;

    [ObservableProperty]
    public partial string Description { get; set; } = item.CustomDescription;
}
