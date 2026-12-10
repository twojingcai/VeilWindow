namespace VeilWindow.Services;

/// <summary>
/// Matches the process name a user configured against a real process name.
///
/// Modern applications split one logical app across several executables with
/// related names -- e.g. Baidu Netdisk's window is owned by "BaiduNetdisk" but
/// its notification-area icon is registered by "BaiduNetdiskUnite", and WPS's
/// tray icon lives in "wpscloudsvr" while the window is "wps". Exact matching
/// alone therefore fails to hide half of such an app.
///
/// We accept an exact match or a prefix match in either direction, requiring a
/// minimum length so short names cannot accidentally cover unrelated processes.
/// </summary>
internal static class ProcessNameMatcher
{
    public static bool IsMatch(string configured, string actual)
        => NameMatches(configured, actual);

    /// <summary>
    /// Some apps register their tray icon from a temporary launcher in the same
    /// install folder (Battle.net uses temp_*.exe there). In that case the
    /// executable name is unrelated to the configured app, but its parent
    /// folder still carries the app name. Accept that as a match too.
    /// </summary>
    public static bool IsMatch(string configured, string actual, string? actualPath)
    {
        if (NameMatches(configured, actual)) return true;
        if (string.IsNullOrWhiteSpace(actualPath)) return false;

        var dir = Path.GetDirectoryName(actualPath);
        if (string.IsNullOrWhiteSpace(dir)) return false;
        return NameMatches(configured, Path.GetFileName(dir));
    }

    private static bool NameMatches(string configured, string actual)
    {
        if (string.IsNullOrWhiteSpace(configured) || string.IsNullOrWhiteSpace(actual))
            return false;
        if (string.Equals(configured, actual, StringComparison.OrdinalIgnoreCase))
            return true;

        var min = Math.Min(configured.Length, actual.Length);
        if (min < 3) return false; // too short to safely prefix-match

        return actual.StartsWith(configured, StringComparison.OrdinalIgnoreCase)
            || configured.StartsWith(actual, StringComparison.OrdinalIgnoreCase);
    }
}
