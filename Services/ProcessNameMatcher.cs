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
