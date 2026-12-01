using System.Windows.Forms;
using VeilWindow.Services;

namespace VeilWindow.UI;

/// <summary>
/// A DataGridView column whose hotkey cell records a key combination directly:
/// click the cell and press the keys, and the captured combination is committed.
/// Replaces the old separate "capture box + bind button" flow.
/// </summary>
public sealed class HotkeyGridColumn : DataGridViewColumn
{
    public HotkeyGridColumn() : base(new HotkeyGridCell()) { }

    public override DataGridViewCell CellTemplate
    {
        get => base.CellTemplate;
        set
        {
            if (value is not HotkeyGridCell)
                throw new InvalidCastException("HotkeyGridColumn requires a HotkeyGridCell.");
            base.CellTemplate = value;
        }
    }
}

public sealed class HotkeyGridCell : DataGridViewTextBoxCell
{
    public override Type EditType => typeof(HotkeyEditingControl);
    public override Type ValueType => typeof(string);
    public override object DefaultNewRowValue => "";

    public override void InitializeEditingControl(int rowIndex, object? initialFormattedValue,
        DataGridViewCellStyle? dataGridViewCellStyle)
    {
        base.InitializeEditingControl(rowIndex, initialFormattedValue, dataGridViewCellStyle);
        if (DataGridView?.EditingControl is HotkeyEditingControl editor)
            editor.SetValue(Value?.ToString() ?? "");
    }
}

/// <summary>
/// In-cell editor that behaves like HotkeyCaptureBox: pressing a combination
/// records it and immediately ends editing, which commits the cell value and
/// triggers the grid's CellValueChanged (and therefore PersistManaged).
/// </summary>
public sealed class HotkeyEditingControl : TextBox, IDataGridViewEditingControl
{
    private string _value = "";

    public HotkeyEditingControl()
    {
        ReadOnly = true;
        BorderStyle = BorderStyle.None;
        TextAlign = HorizontalAlignment.Left;
    }

    public void SetValue(string value)
    {
        _value = string.IsNullOrWhiteSpace(value) ? "" : HotkeyManager.Format(value);
        Text = string.IsNullOrEmpty(_value) ? "（未设置 / unset）" : _value;
        ForeColor = SystemColors.ControlText;
    }

    protected override void OnEnter(EventArgs e)
    {
        HotkeyCaptureBox.BeginCapture();
        Text = "按下快捷键… / press keys…";
        ForeColor = SystemColors.GrayText;
        base.OnEnter(e);
    }

    protected override void OnLeave(EventArgs e)
    {
        HotkeyCaptureBox.EndCapture();
        base.OnLeave(e);
    }

    private static readonly Keys[] NavigationKeys =
    {
        Keys.Tab, Keys.Up, Keys.Down, Keys.Left, Keys.Right, Keys.Enter,
        Keys.PageUp, Keys.PageDown, Keys.Home, Keys.End
    };

    protected override void OnKeyDown(KeyEventArgs e)
    {
        e.SuppressKeyPress = true;
        e.Handled = true;

        if (e.KeyCode == Keys.Escape)
        {
            EditingControlValueChanged = false;
            EditingControlDataGridView?.EndEdit();
            return;
        }

        // Let plain navigation keys move between cells / rows.
        if (NavigationKeys.Contains(e.KeyCode) && !e.Control && !e.Alt && !e.Shift)
            return;

        // Backspace clears the binding.
        if (e.KeyCode == Keys.Back)
        {
            Commit("");
            return;
        }

        var combo = HotkeyManager.FromKeyEventArgs(e);
        if (combo.Length == 0) return; // bare modifier: keep waiting

        Commit(combo);
    }

    private void Commit(string value)
    {
        _value = value;
        Text = string.IsNullOrEmpty(_value) ? "（未设置 / unset）" : _value;
        ForeColor = SystemColors.ControlText;
        EditingControlValueChanged = true;
        EditingControlDataGridView?.NotifyCurrentCellDirty(true);
        EditingControlDataGridView?.EndEdit();
    }

    // ---- IDataGridViewEditingControl ----
    public DataGridView? EditingControlDataGridView { get; set; }
    public object EditingControlFormattedValue
    {
        get => _value;
        set => _value = value?.ToString() ?? "";
    }
    public int EditingControlRowIndex { get; set; }
    public bool EditingControlValueChanged { get; set; }
    public Cursor EditingPanelCursor => Cursors.Default;
    public bool RepositionEditingControlOnValueChange => false;

    public void ApplyCellStyleToEditingControl(DataGridViewCellStyle dataGridViewCellStyle)
    {
        Font = dataGridViewCellStyle.Font;
        ForeColor = dataGridViewCellStyle.ForeColor;
        BackColor = dataGridViewCellStyle.BackColor;
    }

    public bool EditingControlWantsInputKey(Keys keyData, bool dataGridViewWantsInputKey) => true;

    public object GetEditingControlFormattedValue(DataGridViewDataErrorContexts context) => _value;

    public void PrepareEditingControlForEdit(bool selectAll)
    {
        // Read-only capture control: nothing to select.
    }
}
