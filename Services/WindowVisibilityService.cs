using System.Diagnostics;
using System.Runtime.InteropServices;
using VeilWindow.Models;
using VeilWindow.Native;

namespace VeilWindow.Services;

/// <summary>
/// Single source of truth for hiding and restoring windows.
///
/// Design:
///  - Enumerate every top-level window once, instead of enumerating per-PID
///    and losing windows whose owner PID/name differs from the picker entry.
///  - A target matches by PID, by process name, OR by window title. This keeps
///    working for UWP hosts, Electron helper processes and renamed executables.
///  - Hide/restore call both ShowWindow and SetWindowPos, and ignore the return
///    value of ShowWindow (it returns false for an already-hidden window, which
///    must still be tracked so it can be restored).
///  - Every hidden window is recorded together with its scope: "global" for the
///    single hotkey, or a process name for a per-process hotkey.
/// </summary>
public sealed class WindowVisibilityService
{
    private const string GlobalScope = "global";

    private sealed class HiddenWindow
    {
        public IntPtr Handle { get; init; }
        public uint Pid { get; init; }
        public string ProcessName { get; init; } = "";
        public string Title { get; init; } = "";
        public string Scope { get; init; } = GlobalScope;
    }

    private readonly WindowEnumerator _enumerator;
    private readonly AppConfig _config;
    private readonly Dictionary<IntPtr, HiddenWindow> _hidden = new();

    public WindowVisibilityService(WindowEnumerator enumerator, AppConfig config)
    {
        _enumerator = enumerator;
        _config = config;
    }

    public bool IsHidden => _hidden.Count > 0;

    public IReadOnlyCollection<IntPtr> HiddenHandles => _hidden.Keys.ToArray();

    public IReadOnlyCollection<uint> AffectedPids =>
        _hidden.Values.Select(h => h.Pid).Distinct().ToArray();

    public IReadOnlyCollection<string> HiddenProcesses =>
        _hidden.Values
            .Where(h => !string.Equals(h.Scope, GlobalScope, StringComparison.OrdinalIgnoreCase))
            .Select(h => h.Scope)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

    public IReadOnlyCollection<uint> PidsOf(string processName)
    {
        var fromHidden = _hidden.Values
            .Where(h => string.Equals(h.Scope, processName, StringComparison.OrdinalIgnoreCase))
            .Select(h => h.Pid)
            .ToArray();
        return fromHidden.Length > 0 ? fromHidden : ResolvePids(processName);
    }

    public static HashSet<uint> ResolvePids(string processName)
    {
        var result = new HashSet<uint>();
        if (string.IsNullOrWhiteSpace(processName)) return result;

        // An app can span several executables with related names (e.g. window in
        // "BaiduNetdisk", tray in "BaiduNetdiskUnite"). Match by prefix so every
        // process of that logical app is resolved, not just the exact name.
        try
        {
            foreach (var process in Process.GetProcesses())
            {
                try
                {
                    if (ProcessNameMatcher.IsMatch(processName, process.ProcessName))
                        result.Add((uint)process.Id);
                }
                catch { /* exited while enumerating */ }
                finally { process.Dispose(); }
            }
        }
        catch { /* access denied or invalid name */ }
        return result;
    }

    /// <summary>Hide everything configured for the single global hotkey.</summary>
    public int HideAll() => Hide(null);

    /// <summary>Hide windows belonging to one process (per-process hotkey).</summary>
    public int HideProcess(string processName)
        => string.IsNullOrWhiteSpace(processName) ? 0 : Hide(processName);

    private int Hide(string? scope)
    {
        IEnumerable<string> source = scope is null ? _config.HideTargets : new[] { scope };
        var targets = source
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (targets.Length == 0) return 0;

        var targetPids = new HashSet<uint>();
        foreach (var name in targets)
            targetPids.UnionWith(ResolvePids(name));

        var added = 0;

        foreach (var win in _enumerator.List(includeInvisible: true))
        {
            // Only windows that are actually visible now should be hidden and
            // later restored. Showing IME/helper windows that were already
            // invisible would create stray UI artifacts on restore.
            if (!win.Visible) continue;
            if (Win32.IsCloaked(win.Handle)) continue;
            if (_hidden.ContainsKey(win.Handle)) continue;

            var selected = targetPids.Contains(win.Pid) ||
                           targets.Any(n =>
                               ProcessNameMatcher.IsMatch(n, win.ProcessName) ||
                               win.Title.Contains(n, StringComparison.OrdinalIgnoreCase));
            if (!selected) continue;

            ApplyHide(win.Handle);
            _hidden[win.Handle] = new HiddenWindow
            {
                Handle = win.Handle,
                Pid = win.Pid,
                ProcessName = win.ProcessName,
                Title = win.Title,
                Scope = scope ?? GlobalScope
            };
            added++;
        }
        return added;
    }

    public bool IsProcessHidden(string processName)
        => _hidden.Values.Any(h => string.Equals(h.Scope, processName, StringComparison.OrdinalIgnoreCase));

    public int ShowAll() => Show(null);

    public int ShowProcess(string processName) => Show(processName);

    private int Show(string? scope)
    {
        var entries = _hidden.Values
            .Where(h => scope is null ||
                        string.Equals(h.Scope, scope, StringComparison.OrdinalIgnoreCase))
            .ToArray();

        var count = 0;
        foreach (var entry in entries)
        {
            if (ApplyShow(entry.Handle)) count++;
            _hidden.Remove(entry.Handle);
        }
        return count;
    }

    /// <summary>
    /// Cheap watchdog pass: only re-hide handles we already know about.
    /// Avoids process enumeration and opening every window owner.
    /// </summary>
    public int ReapplyExisting()
    {
        var count = 0;
        foreach (var entry in _hidden.Values.ToArray())
        {
            if (!Win32.IsWindow(entry.Handle))
            {
                _hidden.Remove(entry.Handle);
                continue;
            }
            if (Win32.IsWindowVisible(entry.Handle) && !Win32.IsCloaked(entry.Handle))
            {
                ApplyHide(entry.Handle);
                count++;
            }
        }
        return count;
    }

    /// <summary>
    /// Expensive watchdog pass: look for windows created after Hide.
    /// Enumerates processes and every top-level window, so call it sparingly.
    /// </summary>
    public int ReapplyNewWindows()
    {
        var count = 0;
        // Hide() skips handles already tracked, so this only picks up new ones.
        foreach (var scope in _hidden.Values.Select(h => h.Scope)
                     .Distinct(StringComparer.OrdinalIgnoreCase).ToArray())
            count += Hide(string.Equals(scope, GlobalScope, StringComparison.OrdinalIgnoreCase) ? null : scope);
        return count;
    }

    /// <summary>Full pass: re-hide known handles and discover new windows.</summary>
    public int Reapply() => ReapplyExisting() + ReapplyNewWindows();

    /// <summary>Show per-process windows whose hotkey binding was removed.</summary>
    public void RestoreUnknown(IEnumerable<string> stillBound)
    {
        var bound = new HashSet<string>(stillBound, StringComparer.OrdinalIgnoreCase);
        foreach (var scope in HiddenProcesses.ToArray())
            if (!bound.Contains(scope)) Show(scope);
    }

    public void RestoreAll() => ShowAll();

    private static void ApplyHide(IntPtr hwnd)
    {
        if (!Win32.IsWindow(hwnd)) return;
        // Return values are intentionally ignored for already-hidden windows:
        // ShowWindow returns false then, but we still keep the handle so it can
        // be restored later. Both failures with ERROR_ACCESS_DENIED mean the
        // target runs elevated while we do not; record it for --trace.
        var shown = Win32.ShowWindow(hwnd, Win32.SW_HIDE);
        var showError = Marshal.GetLastWin32Error();
        var positioned = Win32.SetWindowPos(hwnd, Win32.HWND_TOP, 0, 0, 0, 0,
            Win32.SWP_NOMOVE | Win32.SWP_NOSIZE | Win32.SWP_NOZORDER |
            Win32.SWP_NOACTIVATE | Win32.SWP_HIDEWINDOW);
        var posError = Marshal.GetLastWin32Error();
        if (!shown && !positioned && (showError == 5 || posError == 5))
            TraceLog.Write($"Hide access denied: hwnd={hwnd} pid={Win32.PidOf(hwnd)} showErr={showError} posErr={posError}");
    }

    private static bool ApplyShow(IntPtr hwnd)
    {
        if (!Win32.IsWindow(hwnd)) return false;
        Win32.ShowWindow(hwnd, Win32.SW_SHOW);
        Win32.SetWindowPos(hwnd, Win32.HWND_TOP, 0, 0, 0, 0,
            Win32.SWP_NOMOVE | Win32.SWP_NOSIZE | Win32.SWP_NOZORDER |
            Win32.SWP_NOACTIVATE | Win32.SWP_SHOWWINDOW);
        return true;
    }
}
