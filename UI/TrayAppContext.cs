using System.Windows.Forms;
using VeilWindow.Models;
using VeilWindow.Native;
using VeilWindow.Services;

namespace VeilWindow.UI;

public sealed class TrayAppContext : ApplicationContext
{
    private readonly ConfigService _configService = new();
    private readonly AppConfig _config;
    private readonly WindowVisibilityService _visibility;
    private readonly TrayIconService _trayIcons = new();
    private readonly HotkeyManager _hotkeys = new();
    private readonly NotifyIcon _tray;
    private readonly Icon _baseIcon;
    private readonly System.Windows.Forms.Timer _watchdog;
    private readonly EventWaitHandle? _wakeEvent;
    private readonly System.Windows.Forms.Timer _wakeWatcher;

    private ToolStripMenuItem _toggleItem = null!;
    private bool _pinUnlocked;
    private bool _settingsOpen;
    private SettingsForm? _settingsForm;
    private bool _hotkeyWarningShown;
    private int _hotkeyRetryCount;
    // Logical hide/restore state of the batch third-party targets (tray menu).
    // Independent of whether any window was actually hidden, so the hotkey keeps
    // working even before targets are configured.
    private bool _hiddenState;
    // Separate state for the tool's own window. The software hotkey hides the
    // settings window (self-hidden) and never touches third-party windows, so
    // stealth mode must be applied here as well -- not only in Hide().
    private bool _selfHidden;

    private const string ProcPrefix = "proc:";

    // Periodic checks are kept but made deliberately cheap. The old 700ms
    // watchdog enumerated every process/top-level window and rewrote the state
    // file on every tick, which showed up as a constant 2-4% CPU load.
    private const int WatchdogIntervalMs = 2000;
    private const int TrayReapplyEveryTicks = 2;     // ~4s
    private const int NewWindowScanEveryTicks = 3;   // ~6s
    private int _watchdogTicks;

    public TrayAppContext(EventWaitHandle? wakeEvent = null)
    {
        _wakeEvent = wakeEvent;
        _config = _configService.Load();
        L.Language = _config.Language;
        // Always start visible and operable. Hidden state only removes the tray
        // icon; never at launch, otherwise the user is trapped with no way back.
        _hiddenState = false;

        // Safety net: restore windows left hidden by a previous force-killed run.
        HiddenStateStore.RestorePrevious();

        _visibility = new WindowVisibilityService(new WindowEnumerator(), _config);

        _baseIcon = AppIconService.LoadSize(32, 32);
        _tray = new NotifyIcon
        {
            Icon = CloakService.LoadIcon(_config, _baseIcon),
            Text = CloakService.DisplayName(_config),
            Visible = true,
            ContextMenuStrip = BuildMenu()
        };
        // Double-click opens the software (settings window). Hiding is done with
        // the unified hotkey or the right-click menu; hiding on double-click
        // would make the tray icon vanish with no obvious way back.
        _tray.DoubleClick += (_, _) => OpenSettings();

        // Watchdog re-applies hiding because apps can re-show windows on their own.
        _watchdog = new System.Windows.Forms.Timer { Interval = WatchdogIntervalMs };
        _watchdog.Tick += (_, _) => EnforceHidden();

        // Watch for a second instance asking us to reveal the UI.
        _wakeWatcher = new System.Windows.Forms.Timer { Interval = 300 };
        _wakeWatcher.Tick += (_, _) =>
        {
            if (_wakeEvent is not null && _wakeEvent.WaitOne(0))
                OnWakeRequested();
        };
        _wakeWatcher.Start();

        _hotkeys.HotkeyPressed += OnHotkey;
        ReRegisterHotkeys();
    }

    private ContextMenuStrip BuildMenu()
    {
        var menu = new ContextMenuStrip();
        _toggleItem = new ToolStripMenuItem(L.T("hide"));
        _toggleItem.Click += (_, _) => Toggle();
        var settings = new ToolStripMenuItem(L.T("settings"));
        settings.Click += (_, _) => OpenSettings();
        var exit = new ToolStripMenuItem(L.T("exit"));
        exit.Click += (_, _) => TryExit();

        menu.Items.AddRange(new ToolStripItem[] { _toggleItem, settings, new ToolStripSeparator(), exit });
        return menu;
    }

    /// <summary>
    /// Gate every action that brings the tool back into view. Once unlocked in
    /// a process lifetime, no further prompts are shown.
    /// </summary>
    private bool RequirePin(string promptKey)
    {
        if (string.IsNullOrEmpty(_config.PinHash) || _pinUnlocked) return true;

        using var prompt = new PasswordForm(L.T(promptKey));
        if (prompt.ShowDialog() != DialogResult.OK) return false;

        if (!PinService.Verify(_config.PinHash, prompt.Pin.Trim()))
        {
            MessageBox.Show(L.T("pinWrong"), L.T("pinTitle"),
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }

        _pinUnlocked = true;
        TraceLog.Write("PIN verified: unlocked for this process lifetime");
        return true;
    }

    private void TryExit()
    {
        if (!RequirePin("pinExitPrompt")) return;
        ExitThread();
    }

    private void ReRegisterHotkeys(bool retry = false)
    {
        _hotkeys.UnregisterAll();
        var failures = new List<string>();

        // One hotkey does everything: hide when visible, restore + open settings
        // when hidden (the way back after the tray icon disappears).
        if (!string.IsNullOrWhiteSpace(_config.HideHotkey))
        {
            var r = _hotkeys.Register("hotkey", _config.HideHotkey);
            TraceLog.Write($"Register hotkey {_config.HideHotkey} => {r}");
            if (r != HotkeyRegisterResult.Ok) failures.Add(_config.HideHotkey);
        }

        foreach (var binding in _config.ProcessHotkeys)
        {
            if (!binding.Enabled || string.IsNullOrWhiteSpace(binding.Hotkey)) continue;
            if (string.IsNullOrWhiteSpace(binding.ProcessName)) continue;
            var r = _hotkeys.Register(HotkeyManager.ProcessBindingId(binding.ProcessName), binding.Hotkey);
            TraceLog.Write($"Register {binding.ProcessName} {binding.Hotkey} => {r}");
        }

        if (failures.Count > 0)
        {
            var distinct = failures.Distinct().ToArray();
            TraceLog.Write("HOTKEY REGISTRATION FAILED: " + string.Join(", ", distinct));

            // Startup can briefly lose the race with other apps registering the
            // same combination. Retry a few times before giving up on the user.
            if (_hotkeyRetryCount < 3)
            {
                _hotkeyRetryCount++;
                TraceLog.Write($"Retrying hotkey registration ({_hotkeyRetryCount}/3)");
                var retryTimer = new System.Windows.Forms.Timer { Interval = 900 };
                retryTimer.Tick += (_, _) =>
                {
                    retryTimer.Stop();
                    retryTimer.Dispose();
                    ReRegisterHotkeys(retry: true);
                };
                retryTimer.Start();
                return;
            }

            if (!_hotkeyWarningShown)
            {
                _hotkeyWarningShown = true;
                var timer = new System.Windows.Forms.Timer { Interval = 800 };
                timer.Tick += (_, _) =>
                {
                    timer.Stop();
                    timer.Dispose();
                    MessageBox.Show(
                        string.Format(L.T("hotkeyStartupFailed"), string.Join("\n", distinct)),
                        CloakService.DisplayName(_config),
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Warning);
                };
                timer.Start();
            }
        }
        else
        {
            _hotkeyRetryCount = 0;
        }
    }

    private void OnHotkey(string id)
    {
        // While recording a hotkey inside settings, the keystroke belongs to the
        // capture box, not to the global action. Ignore it to avoid hiding the
        // very window the user is configuring.
        if (HotkeyCaptureBox.IsCapturing)
        {
            TraceLog.Write($"OnHotkey '{id}' ignored: recording in settings");
            return;
        }

        TraceLog.Write($"OnHotkey '{id}' (hidden={_hiddenState}, settingsOpen={_settingsOpen})");
        // The settings-tab hotkey is strictly about the tool itself: it hides or
        // recalls the settings window. It never touches third-party windows.
        if (id == "hotkey") { ToggleSelf(); return; }

        if (id.StartsWith(ProcPrefix, StringComparison.Ordinal))
            ToggleProcess(id[ProcPrefix.Length..]);
    }

    private void OnWakeRequested()
    {
        var wasHidden = _hiddenState;
        if (wasHidden) Restore();
        _tray.Visible = true;
        OpenSettings(recallFromHidden: wasHidden);
    }

    private void Toggle()
    {
        TraceLog.Write($"Toggle: hidden={_hiddenState} -> {(_hiddenState ? "Restore" : "Hide")}");
        if (_hiddenState) Restore();
        else Hide();
    }

    /// <summary>
    /// The settings-tab hotkey controls ONLY Veil Window itself. It toggles the
    /// settings window: closes it (hiding the tool) when open, reopens it when
    /// closed. Third-party windows are never touched here -- those are driven
    /// exclusively by per-process hotkeys bound on the Processes tab.
    /// </summary>
    private void ToggleSelf()
    {
        TraceLog.Write($"ToggleSelf: settingsOpen={_settingsOpen}, selfHidden={_selfHidden}");
        if (_settingsOpen)
        {
            // Settings window is up: hide the tool itself by closing it. Do not
            // call Hide()/HideAll(), which would hide third-party targets.
            _settingsForm?.Invoke(() =>
            {
                var form = _settingsForm;
                if (form is null || form.IsDisposed) return;
                try { form.Close(); }
                catch (ObjectDisposedException) { }
                catch (InvalidOperationException) { }
            });
            // Stealth mode applies to the tool itself: hiding the software
            // removes its own tray icon when the option is enabled. This is
            // independent of any third-party icon controlled per process.
            _selfHidden = true;
            _tray.Visible = !_config.StealthMode;
            TraceLog.Write($"ToggleSelf: self-hidden, tray.Visible={_tray.Visible}, StealthMode={_config.StealthMode}");
        }
        else
        {
            // Tool is hidden/not showing: recall its settings window. Mark it
            // visible in Alt+Tab so it can be found even with no tray icon.
            // OpenSettings() clears _selfHidden and restores the tray icon.
            _tray.Visible = true;
            OpenSettings(recallFromHidden: true);
        }
    }

    /// <summary>
    /// Watchdog: keeps windows hidden if apps re-show them and catches new
    /// windows. Persists handles for crash recovery.
    /// </summary>
    private void EnforceHidden()
    {
        if (!_hiddenState && _visibility.HiddenProcesses.Count == 0)
        {
            if (_watchdog.Enabled) _watchdog.Stop();
            _watchdogTicks = 0;
            return;
        }

        _watchdogTicks++;

        // Cheap on every tick: only look at handles we already hid.
        _visibility.ReapplyExisting();

        // Expensive passes are staggered so no single tick does all the work.
        if (_watchdogTicks % NewWindowScanEveryTicks == 0)
            _visibility.ReapplyNewWindows();
        if (_watchdogTicks % TrayReapplyEveryTicks == 0)
            _trayIcons.Reapply();

        // HiddenStateStore de-duplicates identical handle sets, so this is
        // normally a no-op instead of a disk write.
        HiddenStateStore.Save(_visibility.HiddenHandles);
    }

    private void StartWatchdog()
    {
        if (!_watchdog.Enabled) _watchdog.Start();
    }

    /// <summary>
    /// A process row's "hide tray icon" checkbox; checked by default, only
    /// exceptions are stored in the config. When checked, hiding this process
    /// also removes ITS OWN notification-area icon (not VeilWindow's icon,
    /// which is governed solely by stealth mode).
    /// </summary>
    private bool TrayHideEnabled(string processName)
        => !_config.HideTrayExcluded.Any(n =>
            string.Equals(n, processName, StringComparison.OrdinalIgnoreCase));

    private void ToggleProcess(string processName)
    {
        if (string.IsNullOrWhiteSpace(processName)) return;

        var wasHidden = _visibility.IsProcessHidden(processName);

        if (wasHidden)
        {
            var pids = _visibility.PidsOf(processName);
            if (_config.MuteWhenHidden) AudioService.UnmuteAllTracked(pids);
            if (_config.HighPriorityWhenHidden) ProcessPriorityService.SetPriority(pids, false);
            _visibility.ShowProcess(processName);
            // Restore the target's own tray icon that we removed on hide.
            _trayIcons.Restore(processName);
            StartWatchdog();
            return;
        }

        var count = _visibility.HideProcess(processName);
        if (count > 0)
        {
            var affected = _visibility.PidsOf(processName);
            if (_config.MuteWhenHidden) AudioService.SetMute(affected, true);
            if (_config.HighPriorityWhenHidden) ProcessPriorityService.SetPriority(affected, true);
            StartWatchdog();
        }
        // Remove the target application's own tray icon when the row is opted in.
        // VeilWindow's tray icon is untouched here.
        if (TrayHideEnabled(processName)) _trayIcons.Hide(processName);
    }

    private void Hide()
    {
        TraceLog.Write("Hide: entering hidden state");
        _hiddenState = true;

        // Hide() is only reached from the tray right-click "Hide windows" menu.
        // It batch-hides the configured third-party targets and never touches
        // the settings window -- the settings-tab hotkey owns the tool's window.
        var hasTargets = _config.HideTargets.Any(n => !string.IsNullOrWhiteSpace(n));
        var count = hasTargets ? _visibility.HideAll() : 0;
        TraceLog.Write($"Hide: {count} window(s) hidden");

        if (count > 0)
        {
            if (_config.MuteWhenHidden) AudioService.SetMute(_visibility.AffectedPids, true);
            if (_config.HighPriorityWhenHidden) ProcessPriorityService.SetPriority(_visibility.AffectedPids, true);
        }

        _toggleItem.Text = L.T("show");
        _tray.Text = count > 0 ? string.Format(L.T("hiddenCount"), count) : CloakService.DisplayName(_config);

        // VeilWindow's own tray icon is governed only by stealth mode.
        _tray.Visible = !_config.StealthMode;

        HiddenStateStore.Save(_visibility.HiddenHandles);
        if (count > 0) StartWatchdog();
    }

    private void Restore()
    {
        TraceLog.Write($"Restore: hidden={_hiddenState}");
        if (!_hiddenState) return;

        if (!RequirePin("pinRestorePrompt")) return;

        if (_visibility.IsHidden)
        {
            if (_config.MuteWhenHidden) AudioService.UnmuteAllTracked(_visibility.AffectedPids);
            if (_config.HighPriorityWhenHidden) ProcessPriorityService.SetPriority(_visibility.AffectedPids, false);
            _visibility.ShowAll();
        }

        _hiddenState = false;
        HiddenStateStore.Save(Array.Empty<IntPtr>());
        _watchdog.Stop();

        _toggleItem.Text = L.T("hide");
        _tray.Text = CloakService.DisplayName(_config);

        // Batch restore brings back VeilWindow's own tray icon unless stealth
        // mode is active. Per-process icons are restored individually.
        _tray.Visible = true;
    }

    /// <summary>
    /// Probe combinations for system-level conflicts. Temporarily releases this
    /// app's own registrations so its active hotkeys are not reported as taken.
    /// Returns a localized error message, or null when all keys are available.
    /// </summary>
    private string? ProbeHotkeys(IReadOnlyList<(string Id, string Key)> checks)
    {
        _hotkeys.UnregisterAll();
        try
        {
            var probe = new HotkeyManager();
            try
            {
                foreach (var (id, key) in checks)
                {
                    var result = probe.Register(id, key);
                    if (result == HotkeyRegisterResult.Ok) continue;
                    return result == HotkeyRegisterResult.ConflictWithOtherBinding
                        ? string.Format(L.T("hotkeyConflict"), key)
                        : string.Format(L.T("hotkeySystemConflict"), key);
                }
                return null;
            }
            finally
            {
                probe.Dispose();
            }
        }
        finally
        {
            ReRegisterHotkeys();
        }
    }

    private void OpenSettings(bool recallFromHidden = false)
    {
        TraceLog.Write($"OpenSettings: settingsOpen={_settingsOpen}, recall={recallFromHidden}");
        // The tray ContextMenuStrip stays clickable even while a modal dialog is
        // open, so a second "Settings" click must not create another window.
        if (_settingsOpen)
        {
            _settingsForm?.Invoke(() =>
            {
                var form = _settingsForm;
                if (form is null || form.IsDisposed || !form.IsHandleCreated) return;
                try
                {
                    form.WindowState = FormWindowState.Normal;
                    Win32.ForceForeground(form.Handle);
                }
                catch (ObjectDisposedException) { }
                catch (InvalidOperationException) { }
            });
            return;
        }

        if (!RequirePin("pinSettingsPrompt")) return;

        // Any successful entry into the settings window means the tool is
        // visible again: clear self-hidden state and bring the tray back,
        // otherwise recall from full stealth would leave the icon missing.
        _selfHidden = false;
        _tray.Visible = true;
        TraceLog.Write($"OpenSettings: self-hidden cleared, tray.Visible=true");

        _settingsOpen = true;
        // Keep global hotkeys registered while settings is open. Recording is
        // protected instead by checking HotkeyCaptureBox.IsCapturing in
        // OnHotkey, so hide/show still work with the settings window up.
        try
        {
            using var form = new SettingsForm(_config, _configService, OnSettingsApplied, ToggleProcess,
                ExitThread, visibleInAltTab: recallFromHidden, probeHotkeys: ProbeHotkeys);
            _settingsForm = form;
            form.ShowDialog();
        }
        finally
        {
            _settingsForm = null;
            _settingsOpen = false;
        }
    }

    private void OnSettingsApplied(AppConfig config)
    {
        _pinUnlocked = true;
        L.Language = config.Language;
        _toggleItem.Text = L.T(_hiddenState ? "show" : "hide");
        _tray.Icon = CloakService.LoadIcon(config, _baseIcon);
        _tray.Text = CloakService.DisplayName(config);
        // Toggling stealth mode while hidden must immediately show/hide
        // VeilWindow's own icon. Third-party icons are managed per process.
        var anyHidden = _hiddenState || _selfHidden;
        _tray.Visible = !(anyHidden && _config.StealthMode);

        // Hotkeys stay registered while settings is open. Apply any changes to
        // the global/per-process keys immediately so they work without a restart.
        ReRegisterHotkeys();

        // Restore windows whose per-process binding was removed or disabled.
        var stillBound = config.ProcessHotkeys
            .Where(b => b.Enabled && !string.IsNullOrWhiteSpace(b.ProcessName))
            .Select(b => b.ProcessName)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        _visibility.RestoreUnknown(stillBound);

        // If a process was removed from the list or its tray option unchecked,
        // put its own tray icon back and stop tracking it.
        foreach (var name in _config.ProcessHotkeys
                     .Where(b => !b.Enabled || !TrayHideEnabled(b.ProcessName))
                     .Select(b => b.ProcessName)
                     .Concat(_config.ProcessHotkeys.Select(b => b.ProcessName)
                         .Where(n => !stillBound.Contains(n)))
                     .Distinct(StringComparer.OrdinalIgnoreCase))
            _trayIcons.Restore(name);
    }

    protected override void ExitThreadCore()
    {
        // Never leave windows invisible after the tool exits.
        _watchdog.Stop();
        _wakeWatcher.Stop();
        _visibility.RestoreAll();
        _trayIcons.RestoreAll();
        HiddenStateStore.Save(Array.Empty<IntPtr>());
        _hotkeys.Dispose();
        _tray.Visible = false;
        _tray.Dispose();
        base.ExitThreadCore();
    }
}
