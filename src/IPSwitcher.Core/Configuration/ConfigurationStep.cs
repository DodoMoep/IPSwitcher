using IPSwitcher.Core.Models;

namespace IPSwitcher.Core.Configuration;

/// <summary>A single change. The text form of the record is used for logging.</summary>
public abstract record ConfigurationStep;

public sealed record SetDhcpStep(bool Enabled) : ConfigurationStep;

public sealed record RemoveGatewayStep(GatewayEntry Gateway) : ConfigurationStep;

public sealed record AddGatewayStep(GatewayEntry Gateway) : ConfigurationStep;

public sealed record RemoveAddressStep(AddressEntry Address) : ConfigurationStep;

public sealed record AddAddressStep(AddressEntry Address) : ConfigurationStep;

public sealed record RemoveRouteStep(StaticRoute Route) : ConfigurationStep;

public sealed record AddRouteStep(StaticRoute Route) : ConfigurationStep;

/// <param name="Metric">Null selects the automatic metric.</param>
public sealed record SetInterfaceMetricStep(int? Metric) : ConfigurationStep;

/// <param name="Servers">Comma-separated; empty obtains the servers automatically.</param>
public sealed record SetDnsServersStep(bool Ipv6, string Servers) : ConfigurationStep;

public sealed record SetDnsSuffixStep(string Suffix) : ConfigurationStep;

public sealed record SetDnsRegistrationStep(bool Enabled) : ConfigurationStep;
