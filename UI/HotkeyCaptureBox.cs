using System.Windows.Forms;
using VeilWindow.Services;

namespace VeilWindow.UI;

/// <summary>
/// A read-only text box that captures a keyboard shortcut when focused.
/// Press Esc to cancel; clicking it re-arms capture at any time.
/// </summary>
public sealed class HotkeyCaptureBox : TextBox
{
    private string _value;
    private static int _activeCaptures;

    /// <summary>
    /// True while any capture box has keyboard focus. The tray context uses
    /// this to suppress global hotkey actions while the user is recording a
    /// combination, so the same press is not both recorded and acted upon.
    /// </summary>
    public static bool IsCapturing => _activeCaptures > 0;

    /// <summary>Enter capture mode (used by the in-grid hotkey editor too).</summary>
    public static void BeginCapture() => _activeCaptures++;

    /// <summary>Leave capture mode. Never lets the counter go negative.</summary>
    public static void EndCapture()
    {
        if (_activeCaptures > 0) _activeCaptures--;
    }

    public HotkeyCaptureBox(string initial)
    {
        _value = string.IsNullOrWhiteSpace(initial) ? string.Empty : HotkeyManager.Format(initial);
        Text = Display(_value);
        ReadOnly = true;
        BackColor = SystemColors.Window;
        ForeColor = SystemColors.ControlText;
        Cursor = Cursors.Hand;
    }

    public string Value => _value;

    public void SetValue(string value)
    {
        _value = string.IsNullOrWhiteSpace(value) ? string.Empty : HotkeyManager.Format(value);
        Text = Display(_value);
    }

    private static string Display(string value)
        => string.IsNullOrEmpty(value) ? "（未设置 / unset）" : value;

    private void Arm()
    {
        Text = "按下快捷键… / press keys…";
        ForeColor = SystemColors.GrayText;
    }

    private void Disarm()
    {
        Text = Display(_value);
        ForeColor = SystemColors.ControlText;
    }

    protected override void OnEnter(EventArgs e)
    {
        _activeCaptures++;
        Arm();
        base.OnEnter(e);
    }

    protected override void OnLeave(EventArgs e)
    {
        if (_activeCaptures > 0) _activeCaptures--;
        Disarm();
        base.OnLeave(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        Arm();
        base.OnMouseDown(e);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Tab || e.KeyCode == Keys.Up || e.KeyCode == Keys.Down)
        {
            Disarm();
            base.OnKeyDown(e);
            return;
        }

        e.SuppressKeyPress = true;
        e.Handled = true;

        if (e.KeyCode == Keys.Escape)
        {
            Disarm();
            return;
        }

        var combo = HotkeyManager.FromKeyEventArgs(e);
        if (combo.Length == 0) return; // bare modifier or unparseable key: keep waiting

        _value = combo;
        Disarm();
    }
}
