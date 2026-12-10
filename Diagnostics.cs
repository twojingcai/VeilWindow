using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using VeilWindow.Models;
using VeilWindow.Services;

namespace VeilWindow;

/// <summary>
/// Optional runtime trace (enabled with --trace). Appends key lifecycle events
/// to %APPDATA%\VeilWindow\trace.log so behaviour can be observed headlessly.
/// </summary>
internal static class TraceLog
{
    private static readonly string Path = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VeilWindow", "trace.log");

    public static bool Enabled;

    public static void Write(string message)
    {
        if (!Enabled) return;
        try
        {
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
            System.IO.File.AppendAllText(Path,
                $"[{DateTime.Now:HH:mm:ss.fff}] {message}{Environment.NewLine}");
        }
        catch { /* ignore */ }
    }

    public static void Reset()
    {
        if (!Enabled) return;
        try { System.IO.File.WriteAllText(Path, ""); }
        catch { /* ignore */ }
    }
}

/// <summary>
/// Headless diagnostic mode (VeilWindow.exe --diag-hotkeys).
/// Verifies that every configured hotkey registers with the OS and that
/// WM_HOTKEY messages actually reach the sink. Writes to stdout and a log file.
/// </summary>
internal static class Diagnostics
{
    [DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);

    private const byte VK_MENU = 0x12;      // Alt
    private const byte VK_CONTROL = 0x11;   // Ctrl
    private const byte VK_1 = 0x31;
    private const byte VK_S = 0x53;
    private const uint KEYEVENTF_KEYUP = 0x0002;

    internal static void PressCombo(params byte[] keys)
    {
        foreach (var k in keys) keybd_event(k, 0, 0, UIntPtr.Zero);
        foreach (var k in keys.Reverse()) keybd_event(k, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
    }

    internal static void PressAlt1() => PressCombo(VK_MENU, VK_1);
    internal static void PressCtrlAltS() => PressCombo(VK_CONTROL, VK_MENU, VK_S);

    public static void RunHotkeyDiag()
    {
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VeilWindow");
        Directory.CreateDirectory(dir);
        var log = Path.Combine(dir, "hotkey-diag.log");

        void Write(string s)
        {
            Console.WriteLine(s);
            try { File.AppendAllText(log, s + Environment.NewLine); }
            catch { /* ignore */ }
        }

        File.WriteAllText(log, "=== VeilWindow hotkey diagnostic ===\n");

        var config = new ConfigService().Load();
        Write($"Hotkey = {config.HideHotkey}");
        foreach (var b in config.ProcessHotkeys)
            Write($"ProcessHotkey [{b.ProcessName}] = {b.Hotkey} enabled={b.Enabled}");
        Write($"TryParse({config.HideHotkey}) = {HotkeyManager.TryParseKey(config.HideHotkey, out var sig)} -> {sig}");

        using var manager = new HotkeyManager();
        manager.HotkeyPressed += id => Write($">>> WM_HOTKEY received -> {id}");

        var bindings = new List<(string Id, string Key)>();
        if (!string.IsNullOrWhiteSpace(config.HideHotkey)) bindings.Add(("hotkey", config.HideHotkey));
        foreach (var b in config.ProcessHotkeys.Where(b => b.Enabled && !string.IsNullOrWhiteSpace(b.Hotkey)))
            bindings.Add((HotkeyManager.ProcessBindingId(b.ProcessName), b.Hotkey));

        foreach (var (id, key) in bindings)
        {
            var result = manager.Register(id, key);
            Write($"Register {id,-16} {key,-12} => {result}");
        }

        // Self-test: post a synthetic WM_HOTKEY to confirm WndProc dispatch works.
        // _nameById maps int winId -> string name, so its keys are the Win32 ids.
        var ids = (System.Collections.IDictionary?)typeof(HotkeyManager)
            .GetField("_nameById", BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(manager);
        var handle = (IntPtr?)typeof(HotkeyManager)
            .GetProperty("Handle", BindingFlags.Public | BindingFlags.Instance)?.GetValue(manager);
        if (ids is not null && ids.Count > 0 && handle is not null)
        {
            var firstId = Convert.ToInt32(ids.Keys.Cast<object>().First());
            PostMessage(handle.Value, 0x0312, new IntPtr(firstId), IntPtr.Zero);
            Write($"(self-test posted synthetic WM_HOTKEY id={firstId})");
        }

        Write("--- Simulating real keystrokes in 1s: Alt+1, then Ctrl+Alt+S ---");

        var ctx = new DiagContext(manager, Write);
        Application.Run(ctx);
        Write("--- diagnostic finished ---");
    }

    /// <summary>
    /// Headless diagnostic mode (VeilWindow.exe --diag-tray). Dumps every
    /// notification-area toolbar button with the process that registered it.
    /// </summary>
    public static void RunTrayDiag()
    {
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VeilWindow");
        Directory.CreateDirectory(dir);
        var log = Path.Combine(dir, "tray-diag.log");

        void Write(string s)
        {
            try { File.AppendAllText(log, s + Environment.NewLine); }
            catch { /* ignore */ }
        }

        File.WriteAllText(log, "=== VeilWindow tray diagnostic ===\n");
        var config = new ConfigService().Load();
        var targets = config.HideTargets
            .Concat(config.ProcessHotkeys.Select(b => b.ProcessName))
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        foreach (var target in targets)
        {
            Write($"--- target: {target} ---");
            foreach (var line in new TrayIconService().Diagnose(target)) Write(line);
        }
        Write("--- diagnostic finished ---");
    }

    private sealed class DiagContext : ApplicationContext
    {
        private readonly System.Windows.Forms.Timer _timer;
        private readonly System.Windows.Forms.Timer _pressTimer;
        private readonly HotkeyManager _manager;
        private readonly Action<string> _write;
        private int _step;

        public DiagContext(HotkeyManager manager, Action<string> write)
        {
            _manager = manager;
            _write = write;
            _timer = new System.Windows.Forms.Timer { Interval = 7000 };
            _timer.Tick += (_, _) => { _timer.Stop(); ExitThread(); };
            _timer.Start();

            _pressTimer = new System.Windows.Forms.Timer { Interval = 1000 };
            _pressTimer.Tick += (_, _) =>
            {
                _pressTimer.Stop();
                _step++;
                if (_step == 1)
                {
                    _write("(pressing real Alt+1)");
                    PressCombo(VK_MENU, VK_1);
                    _pressTimer.Interval = 1200;
                    _pressTimer.Start();
                }
                else if (_step == 2)
                {
                    _write("(pressing real Ctrl+Alt+S)");
                    PressCombo(VK_CONTROL, VK_MENU, VK_S);
                }
            };
            _pressTimer.Start();
        }

        protected override void ExitThreadCore()
        {
            _timer.Dispose();
            _pressTimer.Dispose();
            base.ExitThreadCore();
        }
    }
}
