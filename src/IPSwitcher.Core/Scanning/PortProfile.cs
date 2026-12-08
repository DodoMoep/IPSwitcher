namespace IPSwitcher.Core.Scanning;

public enum BuiltInPortProfile
{
    Standard,
    WebServer,
    WindowsServer,
    LinuxServer,
    Voip,
    Databases,
    IpCameras,
    NetworkManagement,
}

/// <summary>A named selection of TCP ports. Own ones are stored in scanner\port-profiles.json.</summary>
public sealed record PortProfile
{
    public Guid Id { get; init; } = Guid.NewGuid();

    public string Name { get; init; } = string.Empty;

    /// <summary>In the notation of <see cref="PortList"/>.</summary>
    public string Ports { get; init; } = string.Empty;

    public bool IsFavorite { get; init; }
}
