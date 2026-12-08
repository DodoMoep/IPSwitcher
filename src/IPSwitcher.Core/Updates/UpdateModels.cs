namespace IPSwitcher.Core.Updates;

public sealed record ReleaseAsset(string Name, Uri Url, long Size);

public sealed record ReleaseInfo(SemanticVersion Version, string Notes, IReadOnlyList<ReleaseAsset> Assets);

/// <summary>How this copy of the app was installed; an update has to be of the same kind.</summary>
public enum PackageKind
{
    Installer,
    Portable,
}

/// <summary>A package whose content matched the published checksum.</summary>
public sealed record VerifiedUpdate(string Path, string Sha256, PackageKind Kind, SemanticVersion Version);

/// <summary>The update could not be trusted and was deleted.</summary>
public sealed class UpdateVerificationException(string message) : Exception(message);

/// <summary>Naming convention of the release files. The build script uses the same names.</summary>
public static class ReleaseFiles
{
    public const string Checksums = "SHA256SUMS.txt";

    public static string GetName(PackageKind kind, SemanticVersion version, string architecture) => kind == PackageKind.Installer
        ? $"IPSwitcher-Setup-v{version}-{architecture}.exe"
        : $"IPSwitcher-Portable-v{version}-{architecture}.zip";

    /// <summary>Finds the checksum in the format of sha256sum: hash, two spaces or space and asterisk, file name.</summary>
    /// <returns>Upper case hexadecimal, or null if the file is not listed exactly once.</returns>
    public static string? FindChecksum(string checksums, string fileName)
    {
        var matches = checksums
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(line => line.Split(' ', 2))
            .Where(parts => parts.Length == 2 && parts[1].TrimStart(' ', '*') == fileName)
            .Select(parts => parts[0].ToUpperInvariant())
            .ToList();
        return matches is [{ Length: 64 } hash] && hash.All(char.IsAsciiHexDigit) ? hash : null;
    }
}

public interface IUpdateService
{
    /// <summary>False if the build does not know where its releases are published.</summary>
    bool IsConfigured { get; }

    SemanticVersion CurrentVersion { get; }

    /// <param name="includePreReleases">Also consider previews such as 1.2.0-rc.1.</param>
    /// <returns>The latest release, or null if none has been published or it is not newer than this version.</returns>
    /// <exception cref="HttpRequestException">There is no connection or the server reported an error.</exception>
    Task<ReleaseInfo?> FindUpdateAsync(bool includePreReleases, CancellationToken cancellationToken);

    /// <summary>Downloads the package that fits this installation and compares it with the published checksum.</summary>
    /// <exception cref="UpdateVerificationException">The release is incomplete or the content does not match.</exception>
    Task<VerifiedUpdate> DownloadAsync(ReleaseInfo release, IProgress<double> progress, CancellationToken cancellationToken);

    /// <summary>Starts the installer after checking again that the file is still the verified one.</summary>
    /// <exception cref="UpdateVerificationException">The file has changed or its signature does not fit.</exception>
    void StartInstaller(VerifiedUpdate update);
}
