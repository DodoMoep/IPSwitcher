using IPSwitcher.Core.Updates;

namespace IPSwitcher.Infrastructure.Updates;

/// <param name="Repository">GitHub repository as "owner/name"; empty switches updates off.</param>
/// <param name="Architecture">"x64" or "arm64".</param>
public sealed record UpdateOptions(string Repository, SemanticVersion CurrentVersion, PackageKind Kind, string Architecture, string DownloadDirectory);
