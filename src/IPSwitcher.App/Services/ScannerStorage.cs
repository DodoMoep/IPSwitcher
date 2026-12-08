using IPSwitcher.Core.Abstractions;
using IPSwitcher.Core.Profiles;
using IPSwitcher.Core.Scanning;

namespace IPSwitcher.App.Services;

/// <summary>Everything the scanner keeps between two runs.</summary>
public sealed record ScannerStorage(
    ScannerSettingsService Settings,
    PortProfileService PortProfiles,
    ScanProfileService ScanProfiles,
    DeviceNoteService Notes,
    ScanHistoryService History,
    CategoryService Categories,
    IExportFile Files);
