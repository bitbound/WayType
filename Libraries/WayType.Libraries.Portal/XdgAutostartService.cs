using Microsoft.Extensions.Logging;
using WayType.Libraries.Core.Platform;

namespace WayType.Libraries.Portal;

/// <summary>
/// Registers WayType to launch at sign-in by dropping a copy of its desktop entry into the per-user
/// XDG autostart directory, the Linux counterpart of the Windows per-user Run key.
/// </summary>
public sealed class XdgAutostartService(
    IAppInfo appInfo,
    ILogger<XdgAutostartService> logger) : IAutostartService
{
    private readonly ILogger<XdgAutostartService> _logger = logger;

    public bool IsEnabled() => File.Exists(AutostartFilePath());

    public void SetEnabled(bool enabled)
    {
        var path = AutostartFilePath();

        try
        {
            if (!enabled)
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }

                return;
            }

            var exec = Environment.ProcessPath;

            if (string.IsNullOrWhiteSpace(exec) || string.IsNullOrWhiteSpace(appInfo.AppId))
            {
                _logger.LogWarning("WayType could not determine its executable path or application id, so autostart was not enabled.");
                return;
            }

            Directory.CreateDirectory(AutostartDirectory());
            File.WriteAllText(path, DesktopEntryInstaller.Build(appInfo.ProductName, appInfo.AppId, exec));
            _logger.LogInformation("Wrote the autostart entry to {Path}.", path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(exception, "The autostart entry at {Path} could not be {Action}.", path, enabled ? "written" : "removed");
        }
    }

    private string AutostartFilePath() => Path.Combine(AutostartDirectory(), $"{appInfo.AppId}.desktop");

    private static string AutostartDirectory()
    {
        var configHome = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");

        if (string.IsNullOrWhiteSpace(configHome) || !Path.IsPathRooted(configHome))
        {
            configHome = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");
        }

        return Path.Combine(configHome, "autostart");
    }
}
