using System.Text.Json;
using VeilWindow.Native;

namespace VeilWindow.Services;

/// <summary>
/// Persists the window handles we hide so that, if the tool is force-killed
/// (e.g. from Task Manager in stealth mode), the next launch can restore them
/// instead of leaving the user's windows invisible forever.
/// </summary>
public static class HiddenStateStore
{
    private static readonly string Path = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "VeilWindow", "hidden-windows.json");

    private static long[]? _lastSaved;

    public static void Save(IEnumerable<IntPtr> handles)
    {
        var values = handles.Where(h => h != IntPtr.Zero).Select(h => h.ToInt64()).Distinct().ToArray();
        // The watchdog calls this often. Writing the same file every tick is
        // pure overhead (and disk churn), so only write when the set changed.
        if (_lastSaved is not null && _lastSaved.SequenceEqual(values)) return;
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
            File.WriteAllText(Path, JsonSerializer.Serialize(values));
            _lastSaved = values;
        }
        catch
        {
            // Best effort only — persistence is a safety net, not a requirement.
        }
    }

    /// <summary>
    /// Restores every still-valid window handle recorded by a previous run.
    /// </summary>
    public static void RestorePrevious()
    {
        try
        {
            if (!File.Exists(Path)) return;
            var values = JsonSerializer.Deserialize<long[]>(File.ReadAllText(Path));
            if (values is null) return;
            foreach (var value in values)
            {
                var hwnd = new IntPtr(value);
                if (Win32.IsWindow(hwnd)) Win32.RestoreWindow(hwnd);
            }
            File.Delete(Path);
        }
        catch
        {
            // Ignore corrupt state; a stale file is harmless.
        }
    }
}
