using System.Windows.Forms;

namespace VeilWindow.UI;

/// <summary>
/// Prompts for the PIN (verification mode) or asks for a new PIN twice
/// (confirm mode). The same form is used for restore / settings / exit.
/// </summary>
public sealed class PasswordForm : Form
{
    public string Pin => _textBox.Text;

    private readonly TextBox _textBox;
    private readonly TextBox? _confirmBox;

    public PasswordForm(string? prompt = null, bool confirm = false)
    {
        Text = confirm ? L.T("setPin") : L.T("pinTitle");
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterScreen;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        ClientSize = confirm ? new Size(340, 150) : new Size(340, 110);
        Font = new Font("Microsoft YaHei UI", 9F);

        var label = new Label
        {
            Text = prompt ?? L.T("pinPrompt"),
            Left = 14, Top = 14, Width = 312, Height = 22
        };
        _textBox = new TextBox
        {
            Left = 14, Top = 40, Width = 312,
            UseSystemPasswordChar = true
        };

        var ok = new Button
        {
            Text = L.T("pinOk"), Width = 72,
            DialogResult = DialogResult.OK
        };
        var cancel = new Button
        {
            Text = L.T("pinCancel"), Width = 72,
            DialogResult = DialogResult.Cancel
        };

        if (confirm)
        {
            _confirmBox = new TextBox
            {
                Left = 14, Top = 70, Width = 312,
                UseSystemPasswordChar = true
            };
            Controls.AddRange(new Control[] { label, _textBox, _confirmBox });
            ok.Top = 108;
            cancel.Top = 108;
            ok.Left = 176;
            cancel.Left = 254;
            ok.Click += (_, e) =>
            {
                var pin = _textBox.Text.Trim();
                if (pin.Length == 0)
                {
                    MessageBox.Show(L.T("pinEmpty"), Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    DialogResult = DialogResult.None;
                    return;
                }
                if (!string.Equals(pin, _confirmBox.Text.Trim(), StringComparison.Ordinal))
                {
                    MessageBox.Show(L.T("pinMismatch"), Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    DialogResult = DialogResult.None;
                }
            };
        }
        else
        {
            ok.Top = 76;
            cancel.Top = 76;
            ok.Left = 176;
            cancel.Left = 254;
            Controls.AddRange(new Control[] { label, _textBox });
        }

        Controls.AddRange(new Control[] { ok, cancel });
        AcceptButton = ok;
        CancelButton = cancel;
        _textBox.Focus();
    }
}
