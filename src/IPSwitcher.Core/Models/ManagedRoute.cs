namespace IPSwitcher.Core.Models;

/// <summary>A route that IPSwitcher created and may therefore remove again when the profile is replaced.</summary>
public sealed record ManagedRoute(Guid InterfaceGuid, StaticRoute Route);
