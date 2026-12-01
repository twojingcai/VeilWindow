using System.Diagnostics;
using VeilWindow.Native;

namespace VeilWindow.Services;

/// <summary>
/// An application the user can hide: a process that owns at least one real,
/// visible top-level window. This mirrors the "Apps" group in Task Manager —
/// background services, system processes and windowless helpers are excluded.
/// </summary>
public sealed record RunningProcess(string Name, int Pid, string Title, int WindowCount)
{
    /// <summary>Text shown in the single-row picker.</summary>
    public override string ToString() => $"{Name} (PID {Pid}) — {Title}";
}

public static class RunningProcessService
{
    private static readonly HashSet<string> IgnoredClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "Progman", "WorkerW",
        "Windows.UI.Core.CoreWindow", "Windows.UI.Core.ParentWindow"
    };

    private static readonly HashSet<string> IgnoredNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "system", "system idle process", "registry", "smss", "csrss", "wininit", "winlogon",
        "services", "lsass", "lsaiso", "svchost", "fontdrvhost", "dwm", "sihost", "ctfmon",
        "taskmgr", "veilwindow", "searchhost", "startmenuexperiencehost", "shellExperienceHost",
        "runtimebroker", "applicationframehost", "textinputhost", "lockapp", "logonui"
    };

    /// <summary>
    /// Maps PIDs to the number of real visible windows they own, plus a
    /// representative title. Cloaked windows and shell surfaces don't count.
    /// </summary>
    private static Dictionary<uint, (int Count, string Title)> VisibleApps()
    {
        var result = new Dictionary<uint, (int, string)>();
        var selfPid = Win32.GetCurrentProcessId();

        Win32.EnumWindows((hwnd, _) =>
        {
            if (!Win32.IsWindow(hwnd) || Win32.IsChildWindow(hwnd)) return true;
            if (!Win32.IsWindowVisible(hwnd) || Win32.IsCloaked(hwnd)) return true;

            var cls = Win32.GetClassNameOf(hwnd);
            if (IgnoredClasses.Contains(cls)) return true;

            var title = Win32.GetWindowTextOf(hwnd);
            // A window without a title is usually a helper/tool window, not an app.
            if (string.IsNullOrWhiteSpace(title)) return true;

            var pid = Win32.PidOf(hwnd);
            if (pid == 0 || pid == selfPid) return true;

            if (result.TryGetValue(pid, out var existing))
                result[pid] = (existing.Item1 + 1, existing.Item2);
            else
                result[pid] = (1, title);
            return true;
        }, IntPtr.Zero);

        return result;
    }

    /// <summary>
    /// Lists running applications that actually have a visible window. One row
    /// per process, sorted by name; services and background processes are omitted.
    /// </summary>
    public static IReadOnlyList<RunningProcess> List()
    {
        var apps = VisibleApps();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<RunningProcess>();

        foreach (var process in Process.GetProcesses())
        {
            try
            {
                var pid = (uint)process.Id;
                if (!apps.TryGetValue(pid, out var info)) continue;

                var name = process.ProcessName;
                if (string.IsNullOrWhiteSpace(name) || IgnoredNames.Contains(name)) continue;
                // One row per process name: if several instances have windows,
                // show the one with the most windows.
                if (!seen.Add(name)) continue;

                result.Add(new RunningProcess(name, process.Id, info.Title, info.Item1));
            }
            catch
            {
                // Process may have exited during enumeration; skip it.
            }
            finally
            {
                process.Dispose();
            }
        }

        return result.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }
}
