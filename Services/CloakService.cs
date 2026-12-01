using VeilWindow.Models;

namespace VeilWindow.Services;

public static class CloakService
{
    public static string DisplayName(AppConfig config)
        => config.CloakEnabled && !string.IsNullOrWhiteSpace(config.CloakName)
            ? config.CloakName
            : "Veil Window";

    public static Icon LoadIcon(AppConfig config, Icon fallback)
    {
        if (!config.CloakEnabled || string.IsNullOrWhiteSpace(config.CloakIconPath))
            return fallback;
        try
        {
            if (File.Exists(config.CloakIconPath))
                return new Icon(config.CloakIconPath);
        }
        catch
        {
            // Invalid icon path: fall back to the built-in icon.
        }
        return fallback;
    }
}
