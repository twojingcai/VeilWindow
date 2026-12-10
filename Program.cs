using System.Diagnostics;
using System.Windows.Forms;
using VeilWindow.UI;

namespace VeilWindow;

internal static class Program
{
    private const string MutexName = @"Local\VeilWindow_SingleInstance_7f3a9c21";
    private const string WakeEventName = @"Local\VeilWindow_Wake_7f3a9c21";

    [STAThread]
    private static void Main(string[] args)
    {
        if (args.Length > 0 && args[0] == "--diag-hotkeys")
        {
            Diagnostics.RunHotkeyDiag();
            return;
        }

        if (args.Length > 0 && args[0] == "--diag-tray")
        {
            Diagnostics.RunTrayDiag();
            return;
        }

        if (args.Length > 0 && args[0] == "--trace")
        {
            TraceLog.Enabled = true;
            TraceLog.Reset();
            TraceLog.Write("=== VeilWindow runtime trace (started with --trace) ===");
        }

        // Force-takeover: a stale instance (possibly an older build with buggy
        // hotkeys) can hold the global hotkeys and make this build appear dead.
        // Kill any other VeilWindow process so this launch is always authoritative.
        KillStaleInstances();

        using var mutex = new Mutex(true, MutexName, out var createdNew);
        if (!createdNew)
        {
            // Signal the running instance to reveal itself instead of leaving
            // the user stuck with a hidden tray icon and no way back in.
            var woke = false;
            try
            {
                using var wake = new EventWaitHandle(false, EventResetMode.AutoReset, WakeEventName);
                woke = wake.Set();
            }
            catch
            {
                // If signaling fails, fall back to the informational message.
            }

            MessageBox.Show(
                woke
                    ? "Veil Window 已在运行，已通知它显示设置窗口。\nRunning instance was asked to show its settings."
                    : "Veil Window 已在运行。请按统一快捷键（默认 Alt+1）恢复并打开设置后退出。\nVeil Window is already running. Press the single hotkey (Alt+1) to restore and exit.",
                "Veil Window",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
            return;
        }

        using var wakeEvent = new EventWaitHandle(false, EventResetMode.AutoReset, WakeEventName);
        GC.KeepAlive(mutex);
        ApplicationConfiguration.Initialize();
        // Ensure ThreadException (below) is honoured instead of the default
        // crash dialog. Must be set before any control/window is created.
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);

        // Last line of defence: rapidly hiding/recalling the settings window can
        // leave a queued WinForms message touching a DataGridView that has just
        // been disposed (ObjectDisposedException in Control.get_Handle). Such
        // errors are harmless lifecycle races, so swallow them instead of
        // showing the ".NET unhandled exception" crash dialog.
        Application.ThreadException += (_, e) =>
        {
            if (e.Exception is ObjectDisposedException)
            {
                TraceLog.Write($"Swallowed control-disposal race: {e.Exception.Message}");
                return;
            }
            TraceLog.Write($"Unhandled UI exception: {e.Exception}");
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is ObjectDisposedException)
                TraceLog.Write($"Swallowed control-disposal race (non-UI): {e.ExceptionObject}");
        };

        Application.Run(new TrayAppContext(wakeEvent));
    }

    /// <summary>
    /// Terminate leftover VeilWindow processes (other than the current one).
    /// A stale instance silently holding the same global hotkeys is the most
    /// common cause of "the hotkeys do nothing" reports.
    /// </summary>
    private static void KillStaleInstances()
    {
        var me = Environment.ProcessId;
        foreach (var process in Process.GetProcessesByName("VeilWindow"))
        {
            if (process.Id == me) continue;
            try
            {
                process.Kill(entireProcessTree: true);
                TraceLog.Write($"Killed stale instance pid={process.Id}");
            }
            catch
            {
                // Already gone or no permission — nothing else we can do.
            }
            finally
            {
                process.Dispose();
            }
        }
    }
}
