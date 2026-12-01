using VeilWindow.Models;
using VeilWindow.Native;

namespace VeilWindow.Services;

public sealed class WindowEnumerator
{
    // Only real shell surfaces are excluded. UWP container classes
    // (ApplicationFrameWindow etc.) are kept so those apps can be hidden too.
    private static readonly HashSet<string> IgnoredClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "Progman", "WorkerW"
    };

    private readonly uint _selfPid = Win32.GetCurrentProcessId();

    public List<WindowInfo> List(bool includeInvisible = false)
    {
        var result = new List<WindowInfo>();
        Win32.EnumWindows((hwnd, _) =>
        {
            if (!Win32.IsWindow(hwnd)) return true;
            if (Win32.IsChildWindow(hwnd)) return true;
            var cls = Win32.GetClassNameOf(hwnd);
            if (IgnoredClasses.Contains(cls)) return true;

            var pid = Win32.PidOf(hwnd);
            if (pid == 0 || pid == _selfPid) return true;

            var visible = Win32.IsWindowVisible(hwnd);
            if (!visible && !includeInvisible) return true;

            result.Add(BuildInfo(hwnd, pid, cls, visible));
            return true;
        }, IntPtr.Zero);
        return result;
    }

    /// <summary>
    /// Lists top-level windows owned by one PID. Includes invisible windows so a
    /// previously hidden window can still be found. Matching by PID avoids every
    /// process-name resolution problem (protected processes, UWP hosts, name
    /// differences between Process.ProcessName and QueryFullProcessImageName).
    /// </summary>
    public List<WindowInfo> ListByPid(uint pid, bool includeInvisible = true)
    {
        var result = new List<WindowInfo>();
        if (pid == 0) return result;

        Win32.EnumWindows((hwnd, _) =>
        {
            if (!Win32.IsWindow(hwnd)) return true;
            if (Win32.IsChildWindow(hwnd)) return true;
            if (Win32.PidOf(hwnd) != pid) return true;

            var cls = Win32.GetClassNameOf(hwnd);
            if (IgnoredClasses.Contains(cls)) return true;

            var visible = Win32.IsWindowVisible(hwnd);
            if (!visible && !includeInvisible) return true;

            result.Add(BuildInfo(hwnd, pid, cls, visible));
            return true;
        }, IntPtr.Zero);
        return result;
    }

    private static WindowInfo BuildInfo(IntPtr hwnd, uint pid, string cls, bool visible) => new()
    {
        Handle = hwnd,
        Pid = pid,
        ProcessName = Win32.ProcessNameOf(pid),
        Title = Win32.GetWindowTextOf(hwnd),
        ClassName = cls,
        Visible = visible,
        Minimized = Win32.IsIconic(hwnd)
    };
}
