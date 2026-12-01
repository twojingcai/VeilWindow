namespace VeilWindow.Models;

public sealed class AppConfig
{
    /// <summary>
    /// The one and only global hotkey. Hides the tool when visible; restores
    /// windows and opens the settings window when hidden.
    /// </summary>
    public string HideHotkey { get; set; } = "Alt+1";
    /// <summary>Legacy field, kept in sync with HideHotkey for old config files.</summary>
    public string ShowHotkey { get; set; } = "Alt+1";
    /// <summary>
    /// Processes selected in the picker as global hide targets (matched by PID).
    /// This is the primary hiding mechanism.
    /// </summary>
    public List<string> HideTargets { get; set; } = new();

    /// <summary>
    /// Per-process toggle hotkeys. Empty list by default for backwards compatibility.
    /// </summary>
    public List<ProcessHotkey> ProcessHotkeys { get; set; } = new();

    /// <summary>
    /// Processes whose "hide this app's own tray icon" checkbox is UNCHECKED.
    /// The checkbox defaults to checked, so we persist only the exceptions.
    /// When checked, hiding the process also hides that application's own
    /// notification-area icon (never VeilWindow's icon, which is stealth-driven).
    /// </summary>
    public List<string> HideTrayExcluded { get; set; } = new();

    public bool StartWithWindows { get; set; } = true;
    /// <summary>
    /// Stealth mode: hiding also removes the tray icon. The app is
    /// controlled purely by the single global hotkey, which also opens the
    /// settings dialog when restoring.
    /// </summary>
    public bool StealthMode { get; set; }
    /// <summary>Legacy field, kept in sync with HideHotkey for old config files.</summary>
    public string PanelHotkey { get; set; } = "Alt+1";
    public bool MuteWhenHidden { get; set; }
    public bool HighPriorityWhenHidden { get; set; }
    public bool HideExplorerFolderWindows { get; set; } = true;

    public bool CloakEnabled { get; set; }
    public string CloakName { get; set; } = "Veil";
    public string? CloakIconPath { get; set; }

    public string? PinHash { get; set; }
    public string Language { get; set; } = "zh";
    public string MaskChar { get; set; } = "·";

    public bool FirstRun { get; set; } = true;
}
