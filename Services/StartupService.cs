using System.Windows.Forms;
using Microsoft.Win32;

namespace VeilWindow.Services;

public static class StartupService
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string AppName = "VeilWindow";

    public static bool IsEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey, false);
        var value = key?.GetValue(AppName) as string;
        return !string.IsNullOrWhiteSpace(value);
    }

    public static void SetEnabled(bool enabled)
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey, true);
        if (key is null) return;
        if (enabled)
        {
            var exe = Application.ExecutablePath;
            key.SetValue(AppName, $"\"{exe}\"", RegistryValueKind.String);
        }
        else
        {
            key.DeleteValue(AppName, false);
        }
    }
}
