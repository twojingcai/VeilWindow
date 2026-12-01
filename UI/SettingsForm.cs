using System.Diagnostics;
using System.Reflection;
using System.Windows.Forms;
using VeilWindow.Models;
using VeilWindow.Native;
using VeilWindow.Services;

namespace VeilWindow.UI;

public sealed class SettingsForm : Form
{
    private readonly AppConfig _config;
    private readonly ConfigService _configService;
    private readonly Action<AppConfig> _onApplied;
    private readonly Action<string>? _testProcess;
    private readonly Action? _onExit;
    // Delegates system-level hotkey probing to the owner, which temporarily
    // unregisters its own hotkeys so the probe doesn't collide with itself.
    private readonly Func<IReadOnlyList<(string Id, string Key)>, string?>? _probeHotkeys;

    private HotkeyCaptureBox _hotkey = null!;
    private readonly bool _visibleInAltTab;
    private CheckBox _stealth = null!;
    private CheckBox _startWithWindows = null!;
    private CheckBox _mute = null!;
    private CheckBox _highPriority = null!;
    private CheckBox _hideExplorer = null!;
    private CheckBox _cloak = null!;
    private TextBox _cloakName = null!;
    private TextBox _cloakIcon = null!;
    private ComboBox _language = null!;
    private Label _pinStatus = null!;
    private CheckedListBox _processList = null!;
    private TextBox _processSearch = null!;
    // One unified list: every managed process is a row with an optional hotkey.
    // Replaces the old separate hide-target ListBox and binding DataGridView.
    private DataGridView _managed = null!;
    private bool _loadingManaged;
    private readonly TabControl _tabs;
    private IReadOnlyList<RunningProcess> _allProcesses = Array.Empty<RunningProcess>();

    // ---- Visual theme ----
    private static readonly Color Bg = Color.FromArgb(247, 249, 252);
    private static readonly Color Card = Color.White;
    private static readonly Color Border = Color.FromArgb(224, 230, 239);
    private static readonly Color Primary = Color.FromArgb(37, 99, 235);
    private static readonly Color PrimaryDark = Color.FromArgb(29, 78, 216);
    private static readonly Color TextMain = Color.FromArgb(30, 41, 59);
    private static readonly Color Muted = Color.FromArgb(100, 116, 139);
    private static readonly Font UiFont = new("Microsoft YaHei UI", 9F);
    private static readonly Font CardFont = new("Microsoft YaHei UI", 10F, FontStyle.Bold);
    private static readonly Font TitleFont = new("Microsoft YaHei UI", 17F, FontStyle.Bold);
    private const string AuthorEmail = "twojingcai@163.com";

    public SettingsForm(AppConfig config, ConfigService configService, Action<AppConfig> onApplied,
        Action<string>? testProcess = null, Action? onExit = null, bool visibleInAltTab = false,
        Func<IReadOnlyList<(string Id, string Key)>, string?>? probeHotkeys = null)
    {
        _config = config;
        _configService = configService;
        _onApplied = onApplied;
        _testProcess = testProcess;
        _onExit = onExit;
        _probeHotkeys = probeHotkeys;
        // When recalled from full stealth (tray icon gone), the settings window
        // must be discoverable through Alt+Tab. Normal tray-opened settings stay
        // out of the taskbar/Alt+Tab as before.
        _visibleInAltTab = visibleInAltTab;

        Text = L.T("settingsTitle");
        Icon = AppIconService.Load();
        Size = new Size(1000, 900);
        StartPosition = FormStartPosition.CenterScreen;
        // No native title bar: the custom dark header below already carries the
        // icon, product name and close button. Showing both looked duplicated.
        // A 1px form padding keeps a subtle border around the borderless form.
        FormBorderStyle = FormBorderStyle.None;
        Padding = new Padding(1);
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = visibleInAltTab;
        BackColor = Border;
        Font = UiFont;

        // Header
        var header = new Panel { Dock = DockStyle.Top, Height = 82, BackColor = Color.FromArgb(17, 24, 39) };
        header.Paint += (_, e) =>
        {
            using var brush = new System.Drawing.Drawing2D.LinearGradientBrush(
                header.ClientRectangle,
                Color.FromArgb(17, 24, 39), Color.FromArgb(30, 58, 95),
                System.Drawing.Drawing2D.LinearGradientMode.Horizontal);
            e.Graphics.FillRectangle(brush, header.ClientRectangle);
        };
        var iconBox = new PictureBox
        {
            Left = 16, Top = 21, Width = 40, Height = 40,
            SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.Transparent
        };
        using (var ico = AppIconService.LoadSize(32, 32)) iconBox.Image = ico.ToBitmap();
        header.Controls.Add(iconBox);
        var titleLabel = new Label
        {
            Text = "VEIL WINDOW", Left = 66, Top = 28, AutoSize = true,
            Font = new Font("Microsoft YaHei UI", 17F, FontStyle.Bold), ForeColor = Color.White
        };
        header.Controls.Add(titleLabel);
        // Subtitle removed: the product name above is the only title shown.
        var close = new Button
        {
            Text = "×", FlatStyle = FlatStyle.Flat, BackColor = Color.Transparent,
            ForeColor = Color.White, Font = new Font("Microsoft YaHei UI", 18F),
            Width = 40, Height = 40, DialogResult = DialogResult.Cancel,
            Anchor = AnchorStyles.Top | AnchorStyles.Right
        };
        close.Left = header.Width - 52;
        close.Top = 20;
        close.FlatAppearance.BorderSize = 0;
        header.Controls.Add(close);

        // With the native title bar gone, dragging the custom header is what
        // moves the window. Route mouse-down on the header and its static
        // children through the standard HTCAPTION drag so Aero Snap still works.
        void WireDrag(Control c) => c.MouseDown += (_, e) =>
        {
            if (e.Button != MouseButtons.Left) return;
            Win32.ReleaseCapture();
            Win32.SendMessage(Handle, Win32.WM_NCLBUTTONDOWN, new IntPtr(Win32.HTCAPTION), IntPtr.Zero);
        };
        WireDrag(header);
        WireDrag(iconBox);
        WireDrag(titleLabel);

        // Footer
        var footer = new Panel { Dock = DockStyle.Bottom, Height = 66, BackColor = Card };
        var line = new Panel { Dock = DockStyle.Top, Height = 1, BackColor = Border };
        footer.Controls.Add(line);
        var cancel = MakeButton(L.T("cancel"), 0, 0, 96, false);
        cancel.DialogResult = DialogResult.Cancel;
        cancel.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        cancel.Left = footer.Width - 124;
        cancel.Top = 17;
        var save = MakeButton(L.T("save"), 0, 0, 110, true);
        save.DialogResult = DialogResult.OK;
        save.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        save.Left = footer.Width - 236;
        save.Top = 17;
        save.Click += OnSave;
        var exitBtn = MakeButton(L.T("exit"), 0, 0, 90, false);
        exitBtn.Anchor = AnchorStyles.Top | AnchorStyles.Left;
        exitBtn.Left = 16;
        exitBtn.Top = 17;
        exitBtn.Click += (_, _) =>
        {
            DialogResult = DialogResult.Cancel;
            Close();
            _onExit?.Invoke();
        };
        footer.Controls.AddRange(new Control[] { cancel, save, exitBtn });

        // Tabs
        _tabs = new TabControl
        {
            Dock = DockStyle.Fill, DrawMode = TabDrawMode.OwnerDrawFixed,
            SizeMode = TabSizeMode.Fixed, ItemSize = new Size(132, 42),
            Font = UiFont, BackColor = Bg, Padding = new Point(12, 10)
        };
        _tabs.DrawItem += DrawTab;
        var tabs = _tabs;

        BuildProcessesPage(tabs);
        BuildSettingsPage(tabs);
        BuildAboutPage(tabs);
        LoadProcesses();

        Controls.AddRange(new Control[] { tabs, header, footer });

        // When recalled by the hotkey (or a second-instance wake) the process
        // is in the background, so Windows' foreground lock would otherwise
        // leave this window behind the current one. Force it to the top and
        // focus it once it has been shown. Applies to all openings; normal
        // tray-opened windows simply come to the front as expected.
        Shown += (_, _) =>
        {
            // Queue the foreground grab after the modal loop has settled. A
            // rapid second hotkey press can close/dispose this form while
            // Shown is running; doing the work synchronously would then touch
            // disposed child controls (e.g. DataGridView) and crash. The
            // guards plus catch make foreground forcing strictly best-effort.
            try
            {
                BeginInvoke(new Action(() =>
                {
                    if (IsDisposed || !IsHandleCreated) return;
                    try
                    {
                        // Pure Win32 foreground switch: Activate()/BringToFront()
                        // walk child controls and can touch disposed DataGridViews
                        // when a rapid second hotkey closes the form mid-grab.
                        Win32.ForceForeground(Handle);
                    }
                    catch (ObjectDisposedException) { }
                    catch (InvalidOperationException) { }
                }));
            }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        };
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            // WS_EX_TOOLWINDOW keeps the window out of the taskbar and Alt+Tab.
            // Only apply it when opened from the tray; a window recalled from
            // hidden state must be reachable via Alt+Tab.
            if (!_visibleInAltTab) cp.ExStyle |= 0x00000080;
            return cp;
        }
    }

    // ---------------------------------------------------------------- UI helpers

    private void DrawTab(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= _tabs.TabPages.Count) return;
        var selected = e.Index == _tabs.SelectedIndex;
        using var bg = new SolidBrush(selected ? Card : Bg);
        e.Graphics.FillRectangle(bg, e.Bounds);
        if (selected)
        {
            using var bar = new SolidBrush(Primary);
            e.Graphics.FillRectangle(bar, new Rectangle(e.Bounds.Left, e.Bounds.Bottom - 3, e.Bounds.Width, 3));
        }
        using var textBrush = new SolidBrush(selected ? Primary : Muted);
        var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        e.Graphics.DrawString(_tabs.TabPages[e.Index].Text, UiFont, textBrush, e.Bounds, sf);
    }

    private static Panel MakeCard(int x, int y, int w, int h, string title)
    {
        var card = new Panel { Left = x, Top = y, Width = w, Height = h, BackColor = Card };
        card.Paint += (_, e) => ControlPaint.DrawBorder(e.Graphics, card.ClientRectangle,
            Border, ButtonBorderStyle.Solid);
        card.Controls.Add(new Label
        {
            Text = title, Left = 16, Top = 10, Width = w - 32, Height = 24,
            Font = CardFont, ForeColor = TextMain
        });
        card.Controls.Add(new Panel { Left = 16, Top = 38, Width = w - 32, Height = 1, BackColor = Border });
        return card;
    }

    private static Label MakeLabel(string text, int x, int y, int w, int h = 24, bool muted = false) => new()
    {
        Text = text, Left = x, Top = y, Width = w, Height = h,
        AutoSize = false, Font = UiFont, ForeColor = muted ? Muted : TextMain
    };

    /// <summary>
    /// Multi-line hint label. The text is measured for the available width so
    /// the label grows tall enough instead of being clipped by a fixed height
    /// or stretching off the right edge of the card.
    /// </summary>
    private static Label MakeHintLabel(string text, int x, int y, int w, bool muted = true)
    {
        var flags = TextFormatFlags.WordBreak | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;
        var measured = TextRenderer.MeasureText(text, UiFont, new Size(w, int.MaxValue), flags);
        return new Label
        {
            Text = text, Left = x, Top = y, Width = w,
            Height = Math.Max(24, measured.Height), AutoSize = false,
            Font = UiFont, ForeColor = muted ? Muted : TextMain
        };
    }

    private static Button MakeButton(string text, int x, int y, int w, bool primary, int h = 34) => new()
    {
        Text = text, Left = x, Top = y, Width = w, Height = h,
        Font = UiFont, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand,
        BackColor = primary ? Primary : Card,
        ForeColor = primary ? Color.White : TextMain,
        FlatAppearance = { BorderSize = 1, BorderColor = primary ? Primary : Border,
            MouseOverBackColor = primary ? PrimaryDark : Color.FromArgb(241, 245, 250) }
    };

    private static TextBox MakeTextBox(int x, int y, int w, string text = "", int h = 30) => new()
    {
        Left = x, Top = y, Width = w, Height = h, Text = text,
        Font = UiFont, BackColor = Color.White, ForeColor = TextMain,
        BorderStyle = BorderStyle.FixedSingle
    };

    private static CheckBox MakeCheck(string text, int x, int y, int w, bool check) => new()
    {
        Text = text, Left = x, Top = y, Width = w, Height = 26,
        Font = UiFont, ForeColor = TextMain, Checked = check
    };

    private static DataGridView MakeGrid(int x, int y, int w, int h, bool readOnly) => new()
    {
        Left = x, Top = y, Width = w, Height = h,
        AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
        AllowUserToAddRows = false, ReadOnly = readOnly,
        SelectionMode = DataGridViewSelectionMode.FullRowSelect,
        BackgroundColor = Color.White, GridColor = Border,
        BorderStyle = BorderStyle.None, RowHeadersVisible = false,
        AllowUserToResizeRows = false, Font = UiFont,
        ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = Color.FromArgb(248, 250, 253), ForeColor = Muted,
            Font = new Font(UiFont, FontStyle.Bold), Alignment = DataGridViewContentAlignment.MiddleLeft,
            Padding = new Padding(8, 0, 0, 0)
        },
        DefaultCellStyle = new DataGridViewCellStyle
        {
            ForeColor = TextMain, BackColor = Color.White, Padding = new Padding(6, 0, 0, 0),
            SelectionBackColor = Color.FromArgb(219, 234, 254), SelectionForeColor = TextMain
        },
        AlternatingRowsDefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = Color.FromArgb(248, 250, 253)
        },
        RowTemplate = new DataGridViewRow { Height = 30 }
    };

    // ---------------------------------------------------------------- Pages

    private void BuildProcessesPage(TabControl tabs)
    {
        var page = new TabPage(L.T("tabProcesses")) { BackColor = Bg };
        // Fixed viewport: the managed table absorbs all remaining vertical
        // space instead of leaving a large empty band under the hint text.
        var content = new Panel { Dock = DockStyle.Fill, BackColor = Bg };
        page.Controls.Add(content);

        var listCard = MakeCard(14, 12, 946, 220, L.T("processSearch"));
        _processSearch = MakeTextBox(90, 50, 280);
        _processSearch.TextChanged += (_, _) => RefreshProcessList();
        var refreshBtn = MakeButton(L.T("processRefresh"), 380, 49, 84, false);
        refreshBtn.Click += (_, _) => LoadProcesses();
        _processList = new CheckedListBox
        {
            Left = 16, Top = 86, Width = 914, Height = 120,
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom,
            CheckOnClick = true, MultiColumn = false, IntegralHeight = false,
            Font = UiFont, BackColor = Color.White, ForeColor = TextMain,
            BorderStyle = BorderStyle.FixedSingle
        };
        listCard.Controls.AddRange(new Control[]
        {
            MakeLabel(L.T("processSearch"), 16, 54, 70), _processSearch, refreshBtn, _processList
        });

        var addTargetsBtn = MakeButton(L.T("addTargets"), 14, 242, 150, true);
        addTargetsBtn.Click += OnAddTargets;
        var testBtn = MakeButton(L.T("testToggle"), 174, 242, 130, false);
        testBtn.Click += OnTestProcess;
        var removeBtn = MakeButton(L.T("removeTarget"), 494, 242, 130, false);
        removeBtn.Click += OnRemoveManaged;

        // One unified table: a managed process is one row. The hotkey cell is
        // captured directly (click it and press the keys) -- no separate
        // capture box or bind button. Empty = controlled by the tray menu only.
        var managedCard = MakeCard(14, 284, 946, 286, L.T("managedList"));
        _managed = MakeGrid(16, 48, 914, 158, readOnly: false);
        _managed.Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = "ProcName", HeaderText = L.T("colProcess"), Width = 300, ReadOnly = true
        });
        _managed.Columns.Add(new HotkeyGridColumn
        {
            Name = "HK", HeaderText = L.T("colHotkey"), Width = 200
        });
        _managed.Columns.Add(new DataGridViewCheckBoxColumn
        {
            Name = "HideTray", HeaderText = L.T("colHideTray"), Width = 140
        });
        _managed.CurrentCellDirtyStateChanged += (_, _) =>
        {
            if (_managed.IsCurrentCellDirty) _managed.CommitEdit(DataGridViewDataErrorContexts.Commit);
        };
        _managed.CellValueChanged += OnManagedCellChanged;
        // A single click on the hotkey cell opens the capture editor immediately,
        // so the user can just click and press the desired combination.
        _managed.CellClick += (_, e) =>
        {
            if (e.RowIndex < 0 || e.ColumnIndex < 0) return;
            if (string.Equals(_managed.Columns[e.ColumnIndex].Name, "HK", StringComparison.Ordinal) &&
                !_managed.IsCurrentCellInEditMode)
                _managed.BeginEdit(true);
        };
        var managedHint = MakeHintLabel(L.T("managedHint"), 16, 216, 914);
        managedCard.Controls.AddRange(new Control[] { _managed, managedHint });
        LoadManaged();

        content.Controls.AddRange(new Control[] { listCard, addTargetsBtn, testBtn, removeBtn, managedCard });
        tabs.TabPages.Add(page);

        // Grow the table when the window/page has extra height. Keep the hint
        // pinned to the card bottom so it is always fully visible.
        void Relayout()
        {
            _processList.Height = Math.Max(80, listCard.ClientSize.Height - _processList.Top - 12);
            managedCard.Height = Math.Max(200, content.ClientSize.Height - managedCard.Top - 14);
            managedHint.Top = Math.Max(48, managedCard.ClientSize.Height - managedHint.Height - 12);
            _managed.Height = Math.Max(60, managedHint.Top - _managed.Top - 10);
        }

        content.Resize += (_, _) => Relayout();
        Relayout();
    }

    private void BuildSettingsPage(TabControl tabs)
    {
        var page = new TabPage(L.T("tabSettings")) { BackColor = Bg, AutoScroll = true };

        // Hotkey card: give the label enough width for the full caption, and
        // let the hint label measure its own wrapped height.
        var hkHint = MakeHintLabel(L.T("recordHint"), 530, 44, 400);
        var hkHeight = Math.Max(116, hkHint.Bottom + 12);
        var hkCard = MakeCard(14, 12, 946, hkHeight, L.T("hotkey"));
        _hotkey = new HotkeyCaptureBox(_config.HideHotkey)
        {
            Left = 350, Top = 50, Width = 160, Height = 30,
            Font = UiFont, BackColor = Color.White, ForeColor = TextMain
        };
        hkCard.Controls.AddRange(new Control[]
        {
            MakeLabel(L.T("hotkey"), 18, 54, 320), _hotkey, hkHint
        });
        var y = 12 + hkHeight + 12;

        // Startup & behavior. Stealth mode lives here with the other toggles.
        var stealthHint = MakeHintLabel(L.T("stealthHint"), 34, 158, 900);
        var behaviorHeight = Math.Max(230, stealthHint.Bottom + 12);
        var behavior = MakeCard(14, y, 946, behaviorHeight, L.T("behaviorSection"));
        _startWithWindows = MakeCheck(L.T("startWithWindows"), 18, 54, 440, _config.StartWithWindows);
        _mute = MakeCheck(L.T("mute"), 480, 54, 440, _config.MuteWhenHidden);
        _highPriority = MakeCheck(L.T("highPriority"), 18, 92, 440, _config.HighPriorityWhenHidden);
        _hideExplorer = MakeCheck(L.T("hideExplorer"), 480, 92, 440, _config.HideExplorerFolderWindows);
        _stealth = MakeCheck(L.T("stealth"), 18, 130, 910, _config.StealthMode);
        behavior.Controls.AddRange(new Control[]
        {
            _startWithWindows, _mute, _highPriority, _hideExplorer, _stealth, stealthHint
        });
        y += behaviorHeight + 12;

        // Cloak and PIN share a row to keep the whole page visible without
        // vertical scrolling. Both cards use the same measured height.
        // Keep the hint strictly below the status/buttons row. The old y=82
        // overlapped the two-line status label and covered the first hint line.
        var pinHint = MakeHintLabel(L.T("pinHint"), 16, 102, 436);
        var rowHeight = Math.Max(170, pinHint.Bottom + 12);

        var cloakCard = MakeCard(14, y, 466, rowHeight, L.T("cloak"));
        _cloak = MakeCheck(L.T("cloak"), 16, 50, 300, _config.CloakEnabled);
        _cloakName = MakeTextBox(132, 88, 160, _config.CloakName);
        _cloakIcon = MakeTextBox(132, 122, 210, _config.CloakIconPath ?? "");
        var browse = MakeButton(L.T("browse"), 352, 121, 100, false, 30);
        browse.Click += OnBrowseIcon;
        cloakCard.Controls.AddRange(new Control[]
        {
            _cloak, MakeLabel(L.T("cloakName"), 16, 92, 110), _cloakName,
            MakeLabel(L.T("cloakIcon"), 16, 126, 110), _cloakIcon, browse
        });

        var pinCard = MakeCard(492, y, 468, rowHeight, L.T("pinSection"));
        _pinStatus = MakeHintLabel(PinStatusText(), 16, 46, 220, muted: false);
        // Reserve two lines: the text changes after set/clear password.
        _pinStatus.Height = 48;
        var setPin = MakeButton(L.T("setPin"), 244, 46, 90, true);
        setPin.Click += OnSetPin;
        var clearPin = MakeButton(L.T("clearPin"), 342, 46, 110, false);
        clearPin.Click += OnClearPin;
        pinCard.Controls.AddRange(new Control[]
        {
            _pinStatus, setPin, clearPin, pinHint
        });
        y += rowHeight + 12;

        var langCard = MakeCard(14, y, 946, 74, L.T("language"));
        _language = new ComboBox
        {
            Left = 18, Top = 44, Width = 190, Height = 28,
            DropDownStyle = ComboBoxStyle.DropDownList, Font = UiFont,
            BackColor = Color.White, ForeColor = TextMain, FlatStyle = FlatStyle.Flat
        };
        _language.Items.AddRange(L.Languages.Select(lang => (object)lang.Name).ToArray());
        _language.SelectedIndex = L.LanguageIndex(_config.Language);
        langCard.Controls.Add(_language);

        page.Controls.AddRange(new Control[] { hkCard, behavior, cloakCard, pinCard, langCard });
        tabs.TabPages.Add(page);
    }

    /// <summary>
    /// About page embedded in the settings window. Replaces the former
    /// standalone About dialog so everything lives in one place.
    /// </summary>
    private void BuildAboutPage(TabControl tabs)
    {
        var page = new TabPage(L.T("tabAbout")) { BackColor = Bg, AutoScroll = true };

        // Banner: icon + product name + slogan + version, using the same
        // gradient treatment as the settings window header.
        var banner = new Panel
        {
            Left = 14, Top = 12, Width = 946, Height = 132,
            BackColor = Color.FromArgb(17, 24, 39)
        };
        banner.Paint += (_, e) =>
        {
            using var brush = new System.Drawing.Drawing2D.LinearGradientBrush(
                banner.ClientRectangle,
                Color.FromArgb(17, 24, 39), Color.FromArgb(30, 58, 95),
                System.Drawing.Drawing2D.LinearGradientMode.Horizontal);
            e.Graphics.FillRectangle(brush, banner.ClientRectangle);
        };
        var iconBox = new PictureBox
        {
            Left = 24, Top = 30, Width = 72, Height = 72,
            SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.Transparent
        };
        using (var ico = AppIconService.LoadSize(64, 64)) iconBox.Image = ico.ToBitmap();
        banner.Controls.Add(iconBox);
        banner.Controls.Add(new Label
        {
            Text = "Veil Window", Left = 112, Top = 32, AutoSize = true,
            Font = TitleFont, ForeColor = Color.White
        });
        banner.Controls.Add(new Label
        {
            Text = L.T("aboutSlogan"), Left = 114, Top = 70, AutoSize = true,
            Font = UiFont, ForeColor = Color.FromArgb(191, 207, 230)
        });
        var version = Assembly.GetExecutingAssembly().GetName().Version;
        var versionText = version is null ? "1.0.0" : $"{version.Major}.{version.Minor}.{version.Build}";
        banner.Controls.Add(new Label
        {
            Text = $"{L.T("aboutVersion")} {versionText}", Left = 114, Top = 100, AutoSize = true,
            Font = UiFont, ForeColor = Color.FromArgb(148, 163, 184)
        });
        page.Controls.Add(banner);

        var descCard = MakeCard(14, 158, 946, 100, L.T("aboutTitle"));
        descCard.Controls.Add(MakeHintLabel(L.T("aboutDesc"), 16, 50, 914));
        page.Controls.Add(descCard);

        var infoCard = MakeCard(14, 272, 946, 116, L.T("aboutAuthor"));
        infoCard.Controls.Add(MakeLabel(L.T("aboutAuthor"), 18, 50, 80));
        infoCard.Controls.Add(MakeLabel(L.T("aboutAuthorName"), 110, 50, 240));
        infoCard.Controls.Add(MakeLabel(L.T("aboutEmail"), 18, 82, 80));
        var emailLink = new LinkLabel
        {
            Text = AuthorEmail, Left = 110, Top = 82, Width = 260, Height = 24,
            Font = UiFont, LinkColor = Primary, ActiveLinkColor = PrimaryDark,
            VisitedLinkColor = Primary
        };
        emailLink.LinkClicked += (_, _) =>
            Process.Start(new ProcessStartInfo($"mailto:{AuthorEmail}") { UseShellExecute = true });
        var copyBtn = MakeButton(L.T("copyEmail"), 700, 78, 128, false, 30);
        copyBtn.Click += (_, _) =>
        {
            Clipboard.SetText(AuthorEmail);
            MessageBox.Show(L.T("emailCopied"), L.T("aboutTitle"), MessageBoxButtons.OK, MessageBoxIcon.Information);
        };
        infoCard.Controls.AddRange(new Control[] { emailLink, copyBtn });
        page.Controls.Add(infoCard);

        var donateCard = MakeCard(14, 402, 946, 100, L.T("aboutDonate"));
        donateCard.Controls.Add(MakeHintLabel(L.T("aboutDonateHint"), 18, 50, 620));
        var donateBtn = MakeButton(L.T("openEmail"), 700, 48, 128, true, 34);
        donateBtn.Click += (_, _) =>
            Process.Start(new ProcessStartInfo($"mailto:{AuthorEmail}?subject=Veil%20Window%20Donation") { UseShellExecute = true });
        donateCard.Controls.Add(donateBtn);
        page.Controls.Add(donateCard);

        tabs.TabPages.Add(page);
    }

    // ---------------------------------------------------------------- Logic (unchanged)

    private void LoadProcesses()
    {
        _allProcesses = RunningProcessService.List();
        RefreshProcessList();
    }

    private void RefreshProcessList()
    {
        var query = _processSearch.Text.Trim();
        var filtered = string.IsNullOrEmpty(query)
            ? _allProcesses
            : _allProcesses.Where(p => p.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                                       p.Title.Contains(query, StringComparison.OrdinalIgnoreCase)).ToList();

        _processList.Items.Clear();
        foreach (var p in filtered)
            _processList.Items.Add(p);
    }

    private string? SelectedProcessName()
        => (_processList.CheckedItems.Cast<RunningProcess>().FirstOrDefault())?.Name;

    private void OnAddTargets(object? sender, EventArgs e)
    {
        var added = 0;
        foreach (var p in _processList.CheckedItems.Cast<RunningProcess>())
        {
            var name = p.Name;
            if (string.IsNullOrWhiteSpace(name)) continue;
            if (_managed.Rows.Cast<DataGridViewRow>().Any(r =>
                    string.Equals(r.Cells["ProcName"].Value?.ToString(), name, StringComparison.OrdinalIgnoreCase))) continue;
            // New rows start with "hide tray icon" checked.
            _managed.Rows.Add(name, "", true);
            added++;
        }
        if (added > 0)
        {
            // Write through immediately so the global hotkey works without a
            // separate "Save" click.
            PersistManaged();
            MessageBox.Show(string.Format(L.T("targetsAdded"), added), L.T("settingsTitle"));
        }
        else MessageBox.Show(L.T("selectProcessFirst"), L.T("settingsTitle"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    private void OnRemoveManaged(object? sender, EventArgs e)
    {
        foreach (var row in _managed.SelectedRows.Cast<DataGridViewRow>().ToArray())
            if (!row.IsNewRow) _managed.Rows.Remove(row);
        PersistManaged();
    }

    private void OnManagedCellChanged(object? sender, DataGridViewCellEventArgs e)
    {
        // Ignore programmatic population; only react to real user edits.
        if (_loadingManaged) return;
        if (e.RowIndex < 0 || e.RowIndex >= _managed.Rows.Count) return;

        // Validate a hotkey captured directly in the HK cell. Reject an invalid
        // combination or one already used by the software key / another row.
        if (string.Equals(_managed.Columns[e.ColumnIndex].Name, "HK", StringComparison.Ordinal))
        {
            var row = _managed.Rows[e.RowIndex];
            var name = row.Cells["ProcName"].Value?.ToString() ?? "";
            var hk = row.Cells["HK"].Value?.ToString() ?? "";
            // The last accepted value, restored if this capture is rejected.
            var previous = _config.ProcessHotkeys
                .FirstOrDefault(b => string.Equals(b.ProcessName, name, StringComparison.OrdinalIgnoreCase))?.Hotkey ?? "";

            if (!string.IsNullOrWhiteSpace(hk))
            {
                if (!HotkeyManager.TryParseKey(hk, out _))
                {
                    RevertCell(row, "HK", previous);
                    MessageBox.Show(L.T("hotkeyInvalid"), L.T("settingsTitle"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                hk = HotkeyManager.Format(hk);
                var conflict = HotkeyManager.SameSignature(hk, _hotkey.Value) ||
                    _managed.Rows.Cast<DataGridViewRow>()
                        .Where(r => r != row && !r.IsNewRow)
                        .Any(r => HotkeyManager.SameSignature(hk, r.Cells["HK"].Value?.ToString() ?? ""));
                if (conflict)
                {
                    RevertCell(row, "HK", previous);
                    MessageBox.Show(string.Format(L.T("hotkeyConflict"), hk), L.T("settingsTitle"),
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
            }

            // Normalize display (e.g. lowercase key -> canonical form).
            if (!string.Equals(row.Cells["HK"].Value?.ToString(), hk, StringComparison.Ordinal))
                RevertCell(row, "HK", hk);
        }

        PersistManaged();
    }

    /// <summary>Set a cell value without re-triggering change handling.</summary>
    private void RevertCell(DataGridViewRow row, string column, string value)
    {
        _loadingManaged = true;
        try { row.Cells[column].Value = value; }
        finally { _loadingManaged = false; }
    }

    /// <summary>
    /// "Hide tray icon with this app" is checked by default; only exceptions
    /// are persisted, so old configs and newly added rows start checked.
    /// </summary>
    private bool TrayHideChecked(string processName)
        => !_config.HideTrayExcluded.Any(n =>
            string.Equals(n, processName, StringComparison.OrdinalIgnoreCase));

    /// <summary>Populate the unified table from the two persisted collections.</summary>
    private void LoadManaged()
    {
        _loadingManaged = true;
        try
        {
            _managed.Rows.Clear();
            foreach (var b in _config.ProcessHotkeys)
            {
                if (string.IsNullOrWhiteSpace(b.ProcessName)) continue;
                _managed.Rows.Add(b.ProcessName, HotkeyManager.Format(b.Hotkey), TrayHideChecked(b.ProcessName));
            }
            foreach (var t in _config.HideTargets)
            {
                if (string.IsNullOrWhiteSpace(t)) continue;
                if (_managed.Rows.Cast<DataGridViewRow>().Any(r =>
                        string.Equals(r.Cells["ProcName"].Value?.ToString(), t, StringComparison.OrdinalIgnoreCase))) continue;
                _managed.Rows.Add(t, "", TrayHideChecked(t));
            }
        }
        finally { _loadingManaged = false; }
    }

    /// <summary>
    /// Derive both persisted collections from the single table and write through
    /// immediately. A row with no hotkey is a global hide target; a row with a
    /// hotkey is also a per-process binding. This keeps old config files working.
    /// </summary>
    private void PersistManaged()
    {
        var targets = new List<string>();
        var bindings = new List<ProcessHotkey>();
        var trayExcluded = new List<string>();
        foreach (DataGridViewRow row in _managed.Rows)
        {
            if (row.IsNewRow) continue;
            var name = row.Cells["ProcName"].Value?.ToString();
            if (string.IsNullOrWhiteSpace(name)) continue;

            targets.Add(name);
            // Checked by default: persist only the unchecked exceptions.
            if (!Convert.ToBoolean(row.Cells["HideTray"].Value)) trayExcluded.Add(name);

            var hk = row.Cells["HK"].Value?.ToString() ?? "";
            if (!string.IsNullOrWhiteSpace(hk) && HotkeyManager.TryParseKey(hk, out _))
                bindings.Add(new ProcessHotkey
                {
                    ProcessName = name,
                    Hotkey = HotkeyManager.Format(hk),
                    Enabled = true
                });
        }

        _config.HideTargets = targets.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        _config.ProcessHotkeys = bindings;
        _config.HideTrayExcluded = trayExcluded.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        _configService.Save(_config);
        _onApplied(_config);
    }

    private void OnTestProcess(object? sender, EventArgs e)
    {
        var name = SelectedProcessName();
        if (name is null)
        {
            MessageBox.Show(L.T("selectProcessFirst"), L.T("settingsTitle"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        _testProcess?.Invoke(name);
    }

    private void OnBrowseIcon(object? sender, EventArgs e)
    {
        using var dialog = new OpenFileDialog { Filter = "Icon files (*.ico)|*.ico|All files (*.*)|*.*" };
        if (dialog.ShowDialog() == DialogResult.OK)
            _cloakIcon.Text = dialog.FileName;
    }

    private string PinStatusText()
        => string.IsNullOrEmpty(_config.PinHash) ? L.T("pinNone") : L.T("pinSetStatus");

    private void OnSetPin(object? sender, EventArgs e)
    {
        using var form = new PasswordForm(L.T("pinSetPrompt"), confirm: true);
        if (form.ShowDialog() != DialogResult.OK) return;
        if (string.IsNullOrWhiteSpace(form.Pin)) return;

        _config.PinHash = PinService.Hash(form.Pin.Trim());
        // Write through immediately: the PIN must not depend on pressing Save.
        _configService.Save(_config);
        _onApplied(_config);
        _pinStatus.Text = PinStatusText();
        MessageBox.Show(L.T("pinSaved"), L.T("pinSection"), MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private void OnClearPin(object? sender, EventArgs e)
    {
        if (string.IsNullOrEmpty(_config.PinHash)) return;
        _config.PinHash = null;
        _configService.Save(_config);
        _onApplied(_config);
        _pinStatus.Text = PinStatusText();
        MessageBox.Show(L.T("pinCleared"), L.T("pinSection"), MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private void OnSave(object? sender, EventArgs e)
    {
        var hotkey = _hotkey.Value;
        if (!HotkeyManager.TryParseKey(hotkey, out _))
        {
            MessageBox.Show(L.T("hotkeyInvalid"), L.T("settingsTitle"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            DialogResult = DialogResult.None;
            return;
        }

        var bindings = new List<ProcessHotkey>();
        var targets = new List<string>();
        var trayExcluded = new List<string>();
        foreach (DataGridViewRow row in _managed.Rows)
        {
            if (row.IsNewRow) continue;
            var name = row.Cells["ProcName"].Value?.ToString();
            if (string.IsNullOrWhiteSpace(name)) continue;

            targets.Add(name);
            if (!Convert.ToBoolean(row.Cells["HideTray"].Value)) trayExcluded.Add(name);
            var hk = row.Cells["HK"].Value?.ToString() ?? "";
            if (!string.IsNullOrWhiteSpace(hk) && HotkeyManager.TryParseKey(hk, out _))
                bindings.Add(new ProcessHotkey
                {
                    ProcessName = name,
                    Hotkey = HotkeyManager.Format(hk),
                    Enabled = true
                });
        }
        targets = targets.Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        var allKeys = new List<string> { hotkey };
        foreach (var b in bindings.Where(b => b.Enabled)) allKeys.Add(b.Hotkey);
        for (var i = 0; i < allKeys.Count; i++)
        for (var j = i + 1; j < allKeys.Count; j++)
        {
            if (!HotkeyManager.SameSignature(allKeys[i], allKeys[j])) continue;
            MessageBox.Show(string.Format(L.T("hotkeyConflict"), allKeys[j]), L.T("settingsTitle"),
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            DialogResult = DialogResult.None;
            return;
        }

        var checks = new List<(string Id, string Key)> { ("hotkey", hotkey) };
        foreach (var b in bindings.Where(b => b.Enabled))
            checks.Add((HotkeyManager.ProcessBindingId(b.ProcessName), b.Hotkey));

        string? conflictMessage;
        if (_probeHotkeys is not null)
        {
            // Owner temporarily unregisters its own hotkeys, so a combination
            // already held by this app is not mistaken for an external conflict.
            conflictMessage = _probeHotkeys(checks);
        }
        else
        {
            var probe = new HotkeyManager();
            try
            {
                conflictMessage = null;
                foreach (var (id, key) in checks)
                {
                    var result = probe.Register(id, key);
                    if (result == HotkeyRegisterResult.Ok) continue;
                    conflictMessage = result == HotkeyRegisterResult.ConflictWithOtherBinding
                        ? string.Format(L.T("hotkeyConflict"), key)
                        : string.Format(L.T("hotkeySystemConflict"), key);
                    break;
                }
            }
            finally
            {
                probe.Dispose();
            }
        }
        if (conflictMessage is not null)
        {
            MessageBox.Show(conflictMessage, L.T("settingsTitle"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            DialogResult = DialogResult.None;
            return;
        }

        _config.HideHotkey = hotkey;
        _config.ShowHotkey = hotkey;
        _config.PanelHotkey = hotkey;
        _config.StealthMode = _stealth.Checked;
        _config.ProcessHotkeys = bindings;
        _config.HideTargets = targets;
        _config.HideTrayExcluded = trayExcluded.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        _config.Language = _language.SelectedIndex >= 0 && _language.SelectedIndex < L.Languages.Count
            ? L.Languages[_language.SelectedIndex].Code
            : "zh";
        _config.StartWithWindows = _startWithWindows.Checked;
        _config.MuteWhenHidden = _mute.Checked;
        _config.HighPriorityWhenHidden = _highPriority.Checked;
        _config.HideExplorerFolderWindows = _hideExplorer.Checked;
        _config.CloakEnabled = _cloak.Checked;
        _config.CloakName = _cloakName.Text;
        _config.CloakIconPath = string.IsNullOrWhiteSpace(_cloakIcon.Text) ? null : _cloakIcon.Text;

        _configService.Save(_config);
        StartupService.SetEnabled(_config.StartWithWindows);
        _onApplied(_config);
    }
}
