using System.Globalization;
using Microsoft.Extensions.Logging;
using Serilog;
using Serilog.Extensions.Logging;

namespace IPSwitcher.Infrastructure.Logging;

public static class AppLogging
{
    /// <summary>Writes one file per day, limited in size, and keeps the last 14 files.</summary>
    public static ILoggerFactory Create(string directory)
    {
        var logger = new LoggerConfiguration()
            .MinimumLevel.Information()
            .WriteTo.File(
                Path.Combine(directory, "ipswitcher-.log"),
                formatProvider: CultureInfo.InvariantCulture,
                rollingInterval: RollingInterval.Day,
                fileSizeLimitBytes: 5 * 1024 * 1024,
                rollOnFileSizeLimit: true,
                retainedFileCountLimit: 14)
            .CreateLogger();
        return new SerilogLoggerFactory(logger, dispose: true);
    }
}
