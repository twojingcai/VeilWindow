namespace VeilWindow.Models;

/// <summary>
/// A dedicated hotkey that toggles visibility of one process's windows only.
/// </summary>
public sealed class ProcessHotkey
{
    public string ProcessName { get; set; } = string.Empty;
    public string Hotkey { get; set; } = string.Empty;
    public bool Enabled { get; set; } = true;
}
