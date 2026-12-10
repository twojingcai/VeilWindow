using System.Runtime.InteropServices;
using VeilWindow.Native;

namespace VeilWindow.Services;

/// <summary>
/// Controls OTHER applications' notification-area icons by toggling the hidden
/// state of their Explorer tray-toolbar buttons (TB_HIDEBUTTON). Windows has no
/// public API to hide a third party's tray icon, so we locate the toolbar button
/// whose registered window belongs to the target process and hide it. Unlike
/// deleting the button, TB_HIDEBUTTON keeps the icon registered, so restoring is
/// reliable and does not depend on stale NOTIFYICON pointers.
///
/// IMPORTANT: TB_GETBUTTON takes a button INDEX, but TB_HIDEBUTTON /
/// TB_ISBUTTONHIDDEN take the button's COMMAND ID (TBBUTTON.idCommand). These
/// are NOT the same value (e.g. Weixin may be index 9 with idCommand 2). Passing
/// the index to TB_HIDEBUTTON hides whichever icon owns that command id -- which
/// was the cause of hiding the wrong application's icon. We always read
/// idCommand out of TBBUTTON and use it for every hide/show/query operation.
///
/// This is completely independent of VeilWindow's own NotifyIcon, which is
/// governed by stealth mode in TrayAppContext.
/// </summary>
internal sealed class TrayIconService
{
    private const uint TB_GETBUTTON = Win32.WM_USER + 23;
    private const uint TB_GETBUTTONCOUNT = Win32.WM_USER + 24;
    private const uint TB_HIDEBUTTON = Win32.WM_USER + 4;       // wParam: idCommand, lParam: 1 = hide, 0 = show
    private const uint TB_ISBUTTONHIDDEN = Win32.WM_USER + 12;  // wParam: idCommand

    private const uint PROCESS_ACCESS =
        Win32.PROCESS_VM_OPERATION | Win32.PROCESS_VM_READ | Win32.PROCESS_VM_WRITE;

    private static readonly int ButtonSize = IntPtr.Size == 8 ? 32 : 20;
    private static readonly int DwDataOffset = IntPtr.Size == 8 ? 16 : 12;
    private const int CommandIdOffset = 4; // TBBUTTON.idCommand (int32)

    // process name -> toolbar command ids we have hidden. Command ids stay
    // stable because TB_HIDEBUTTON never removes buttons.
    private readonly Dictionary<string, List<(IntPtr Toolbar, int CommandId)>> _hidden =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Diagnostic helper: describe every notification-area toolbar button and
    /// the process that registered it. Used by --diag-tray; no state is changed.
    /// </summary>
    public IEnumerable<string> Diagnose(string? target = null)
    {
        foreach (var toolbar in FindToolbars())
        {
            GetWindowThreadProcessId(toolbar, out var shellPid);
            yield return $"Toolbar hwnd=0x{toolbar.ToInt64():X} shellPid={shellPid} shell={Win32.ProcessNameOf(shellPid)}";

            var hProcess = Win32.OpenProcess(PROCESS_ACCESS, false, shellPid);
            if (hProcess == IntPtr.Zero)
            {
                yield return "  OpenProcess failed";
                continue;
            }

            var pButton = Win32.VirtualAllocEx(hProcess, IntPtr.Zero, (uint)ButtonSize,
                Win32.MEM_COMMIT | Win32.MEM_RESERVE, Win32.PAGE_READWRITE);
            if (pButton == IntPtr.Zero)
            {
                Win32.CloseHandle(hProcess);
                yield return "  VirtualAllocEx failed";
                continue;
            }

            try
            {
                var count = Win32.SendMessage(toolbar, TB_GETBUTTONCOUNT, IntPtr.Zero, IntPtr.Zero).ToInt32();
                yield return $"  buttonCount={count}";
                for (var i = 0; i < count; i++)
                {
                    if (!TryReadButton(toolbar, hProcess, pButton, i,
                            out var cmd, out var ownerPid, out var ownerWnd))
                    {
                        yield return $"  [{i}] unreadable";
                        continue;
                    }

                    var cls = ownerWnd == IntPtr.Zero ? string.Empty : Win32.GetClassNameOf(ownerWnd);
                    var title = ownerWnd == IntPtr.Zero ? string.Empty : Win32.GetWindowTextOf(ownerWnd);
                    var dotnetName = string.Empty;
                    try { dotnetName = System.Diagnostics.Process.GetProcessById((int)ownerPid).ProcessName; }
                    catch { /* ignore */ }
                    var path = Win32.ProcessPathOf(ownerPid);
                    var name = Path.GetFileNameWithoutExtension(path);
                    var match = target is null ? string.Empty : $" match={ProcessNameMatcher.IsMatch(target, name, path)}";
                    yield return $"  [{i}] cmd={cmd} hwnd=0x{ownerWnd.ToInt64():X} pid={ownerPid} proc={name} dotnet={dotnetName} path={path}{match} class={cls} title={title}";
                }
            }
            finally
            {
                Win32.VirtualFreeEx(hProcess, pButton, 0, Win32.MEM_RELEASE);
                Win32.CloseHandle(hProcess);
            }
        }
    }

    /// <summary>
    /// Hide every tray icon owned by <paramref name="processName"/>. Returns the
    /// number of icons hidden. Idempotent: already-hidden icons are not counted.
    /// </summary>
    public int Hide(string processName)
    {
        if (string.IsNullOrWhiteSpace(processName)) return 0;

        if (!_hidden.TryGetValue(processName, out var tracked))
        {
            tracked = new List<(IntPtr, int)>();
            _hidden[processName] = tracked;
        }

        var hidden = 0;
        foreach (var toolbar in FindToolbars())
        {
            GetWindowThreadProcessId(toolbar, out var shellPid);
            var hProcess = Win32.OpenProcess(PROCESS_ACCESS, false, shellPid);
            if (hProcess == IntPtr.Zero) continue;

            var pButton = Win32.VirtualAllocEx(hProcess, IntPtr.Zero, (uint)ButtonSize,
                Win32.MEM_COMMIT | Win32.MEM_RESERVE, Win32.PAGE_READWRITE);
            if (pButton == IntPtr.Zero) { Win32.CloseHandle(hProcess); continue; }

            try
            {
                var count = Win32.SendMessage(toolbar, TB_GETBUTTONCOUNT, IntPtr.Zero, IntPtr.Zero).ToInt32();
                for (var i = 0; i < count; i++)
                {
                    if (!TryGetCommandIdOf(toolbar, hProcess, pButton, i, processName, out var cmd)) continue;

                    var entry = (toolbar, cmd);
                    if (IsHidden(toolbar, cmd))
                    {
                        // Already hidden (possibly by us earlier): just keep tracking.
                        if (!tracked.Contains(entry)) tracked.Add(entry);
                        continue;
                    }

                    Win32.SendMessage(toolbar, TB_HIDEBUTTON, (IntPtr)cmd, (IntPtr)1);
                    if (!tracked.Contains(entry)) tracked.Add(entry);
                    hidden++;
                }
            }
            finally
            {
                Win32.VirtualFreeEx(hProcess, pButton, 0, Win32.MEM_RELEASE);
                Win32.CloseHandle(hProcess);
            }
        }

        if (hidden > 0)
            TraceLog.Write($"TrayIconService: hid {hidden} tray icon(s) for {processName}");
        return hidden;
    }

    /// <summary>Show every tray icon we previously hid for this process.</summary>
    public int Restore(string processName)
    {
        if (!_hidden.TryGetValue(processName, out var tracked)) return 0;
        _hidden.Remove(processName);

        var restored = 0;
        foreach (var (toolbar, commandId) in tracked)
        {
            if (!Win32.IsWindow(toolbar)) continue;
            Win32.SendMessage(toolbar, TB_HIDEBUTTON, (IntPtr)commandId, IntPtr.Zero);
            restored++;
        }
        if (restored > 0)
            TraceLog.Write($"TrayIconService: restored {restored} tray icon(s) for {processName}");
        return restored;
    }

    /// <summary>Restore all icons this service has hidden (used on app exit).</summary>
    public void RestoreAll()
    {
        foreach (var name in _hidden.Keys.ToArray()) Restore(name);
    }

    /// <summary>
    /// Apps occasionally re-register icons while hidden. Re-hide any matching
    /// buttons and refresh the tracked command ids, so a stale id from an
    /// unregistered icon is never restored onto an unrelated application.
    /// </summary>
    public void Reapply()
    {
        if (_hidden.Count == 0) return;
        foreach (var processName in _hidden.Keys.ToArray())
        {
            var current = new List<(IntPtr, int)>();
            foreach (var toolbar in FindToolbars())
            {
                GetWindowThreadProcessId(toolbar, out var shellPid);
                var hProcess = Win32.OpenProcess(PROCESS_ACCESS, false, shellPid);
                if (hProcess == IntPtr.Zero) continue;

                var pButton = Win32.VirtualAllocEx(hProcess, IntPtr.Zero, (uint)ButtonSize,
                    Win32.MEM_COMMIT | Win32.MEM_RESERVE, Win32.PAGE_READWRITE);
                if (pButton == IntPtr.Zero) { Win32.CloseHandle(hProcess); continue; }

                try
                {
                    var count = Win32.SendMessage(toolbar, TB_GETBUTTONCOUNT, IntPtr.Zero, IntPtr.Zero).ToInt32();
                    for (var i = 0; i < count; i++)
                    {
                        if (!TryGetCommandIdOf(toolbar, hProcess, pButton, i, processName, out var cmd)) continue;
                        if (!IsHidden(toolbar, cmd))
                            Win32.SendMessage(toolbar, TB_HIDEBUTTON, (IntPtr)cmd, (IntPtr)1);
                        var entry = (toolbar, cmd);
                        if (!current.Contains(entry)) current.Add(entry);
                    }
                }
                finally
                {
                    Win32.VirtualFreeEx(hProcess, pButton, 0, Win32.MEM_RELEASE);
                    Win32.CloseHandle(hProcess);
                }
            }

            // Only replace tracking when the target still has an icon; otherwise
            // keep the old ids so Restore() can still clean them up.
            if (current.Count > 0) _hidden[processName] = current;
        }
    }

    private static bool IsHidden(IntPtr toolbar, int commandId)
        => Win32.SendMessage(toolbar, TB_ISBUTTONHIDDEN, (IntPtr)commandId, IntPtr.Zero).ToInt32() != 0;

    private static IEnumerable<IntPtr> FindToolbars()
    {
        var tray = Win32.FindWindow("Shell_TrayWnd", null);
        if (tray != IntPtr.Zero)
        {
            var notify = Win32.FindWindowEx(tray, IntPtr.Zero, "TrayNotifyWnd", null);
            var pager = Win32.FindWindowEx(notify, IntPtr.Zero, "SysPager", null);
            var tb = Win32.FindWindowEx(pager, IntPtr.Zero, "ToolbarWindow32", null);
            if (tb != IntPtr.Zero) yield return tb;
        }

        var overflow = Win32.FindWindow("NotifyIconOverflowWindow", null);
        if (overflow != IntPtr.Zero)
        {
            var tb = Win32.FindWindowEx(overflow, IntPtr.Zero, "ToolbarWindow32", null);
            if (tb != IntPtr.Zero) yield return tb;
        }
    }

    /// <summary>
    /// Read the TBBUTTON at the given INDEX, verify its icon window belongs to
    /// <paramref name="processName"/>, and return its COMMAND ID for subsequent
    /// TB_HIDEBUTTON / TB_ISBUTTONHIDDEN calls.
    /// </summary>
    private static bool TryGetCommandIdOf(IntPtr toolbar, IntPtr hProcess, IntPtr pButton,
        int index, string processName, out int commandId)
    {
        if (!TryReadButton(toolbar, hProcess, pButton, index,
                out commandId, out var ownerPid, out _))
            return false;

        // The tray icon may be registered by a sibling executable with a related
        // name (e.g. configured "wps" but hosted by "wpscloudsvr", configured
        // "BaiduNetdisk" but hosted by "BaiduNetdiskUnite"), or by a temporary
        // launcher inside the app's own folder (Battle.net temp_*.exe).
        var path = Win32.ProcessPathOf(ownerPid);
        return ProcessNameMatcher.IsMatch(processName, Path.GetFileNameWithoutExtension(path), path);
    }

    private static bool TryReadButton(IntPtr toolbar, IntPtr hProcess, IntPtr pButton,
        int index, out int commandId, out uint ownerPid, out IntPtr iconWnd)
    {
        commandId = 0;
        ownerPid = 0;
        iconWnd = IntPtr.Zero;

        var buf = new byte[ButtonSize];
        var iconBuf = new byte[512];
        Win32.SendMessage(toolbar, TB_GETBUTTON, (IntPtr)index, pButton);
        if (!Win32.ReadProcessMemory(hProcess, pButton,
                Marshal.UnsafeAddrOfPinnedArrayElement(buf, 0), (uint)ButtonSize, out _))
            return false;

        commandId = BitConverter.ToInt32(buf, CommandIdOffset);

        var dwData = IntPtr.Size == 8
            ? BitConverter.ToInt64(buf, DwDataOffset)
            : BitConverter.ToInt32(buf, DwDataOffset);
        if (dwData == 0) return false;

        if (!Win32.ReadProcessMemory(hProcess, new IntPtr(dwData),
                Marshal.UnsafeAddrOfPinnedArrayElement(iconBuf, 0), (uint)iconBuf.Length, out _))
            return false;

        var hWndValue = IntPtr.Size == 8
            ? BitConverter.ToInt64(iconBuf, 0)
            : BitConverter.ToInt32(iconBuf, 0);
        if (hWndValue == 0) return false;

        iconWnd = new IntPtr(hWndValue);
        GetWindowThreadProcessId(iconWnd, out ownerPid);
        return true;
    }

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);
}
