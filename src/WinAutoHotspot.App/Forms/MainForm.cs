using WinAutoHotspot.App.Tray;
using WinAutoHotspot.Core.Models;
using WinAutoHotspot.Core.Orchestration;
using WinAutoHotspot.Core.Validation;

namespace WinAutoHotspot.App.Forms;

public sealed class MainForm : Form
{
    private readonly HotspotOrchestrator _orchestrator;
    private readonly TrayIconFactory _iconFactory;
    private readonly Action _onMinimizeToTray;
    private readonly Action _onOpenLog;

    private readonly Panel _statusCard;
    private readonly Label _lblStatusDot;
    private readonly Label _lblStatusTitle;
    private readonly Label _lblStatusDetail;

    private readonly Label _lblSsidBytes;
    private readonly TextBox _txtSsid;
    private readonly TextBox _txtPassword;
    private readonly Button _btnTogglePassword;
    private readonly ComboBox _cmbBand;
    private readonly Button _btnSaveConfig;
    private readonly Label _lblValidationMsg;

    private readonly Button _btnPrimaryToggle;
    private readonly CheckBox _chkAutoStart;
    private readonly CheckBox _chkKeepAlive;
    private readonly LinkLabel _lnkOpenLog;

    private bool _isEditingCredentials;
    private bool _suppressControlEvents;
    private bool _isExiting;
    private HotspotSnapshot _currentSnapshot;

    private sealed record BandOption(HotspotBand Band, string DisplayName)
    {
        public override string ToString() => DisplayName;
    }

    public MainForm(
        HotspotOrchestrator orchestrator,
        TrayIconFactory iconFactory,
        Action onMinimizeToTray,
        Action onOpenLog)
    {
        _orchestrator = orchestrator;
        _iconFactory = iconFactory;
        _onMinimizeToTray = onMinimizeToTray;
        _onOpenLog = onOpenLog;
        _currentSnapshot = orchestrator.CurrentSnapshot;

        Text = "WinAutoHotspot - Windows 自动热点助手";
        Icon = _iconFactory.GetIcon(HotspotState.Running);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.FromArgb(248, 250, 252);
        Font = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Regular);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(440, 470);

        // 1. Top status card
        _statusCard = new Panel
        {
            Location = new Point(20, 18),
            Size = new Size(400, 76),
            BackColor = Color.White,
            BorderStyle = BorderStyle.FixedSingle
        };

        _lblStatusDot = new Label
        {
            Text = "●",
            Font = new Font("Segoe UI", 16f, FontStyle.Bold),
            ForeColor = Color.FromArgb(107, 114, 128),
            Location = new Point(14, 14),
            Size = new Size(28, 30),
            TextAlign = ContentAlignment.MiddleCenter
        };

        _lblStatusTitle = new Label
        {
            Text = "正在初始化...",
            Font = new Font("Microsoft YaHei UI", 11.5f, FontStyle.Bold),
            ForeColor = Color.FromArgb(15, 23, 42),
            Location = new Point(46, 14),
            Size = new Size(340, 26),
            AutoEllipsis = true
        };

        _lblStatusDetail = new Label
        {
            Text = "请稍候...",
            Font = new Font("Microsoft YaHei UI", 9f, FontStyle.Regular),
            ForeColor = Color.FromArgb(100, 116, 139),
            Location = new Point(48, 43),
            Size = new Size(338, 22),
            AutoEllipsis = true
        };

        _statusCard.Controls.Add(_lblStatusDot);
        _statusCard.Controls.Add(_lblStatusTitle);
        _statusCard.Controls.Add(_lblStatusDetail);

        // 2. SSID section
        var lblSsid = new Label
        {
            Text = "热点名称 (SSID)",
            Location = new Point(20, 110),
            Size = new Size(200, 22),
            ForeColor = Color.FromArgb(51, 65, 85)
        };

        _lblSsidBytes = new Label
        {
            Text = "0/32 字节",
            Location = new Point(280, 110),
            Size = new Size(140, 22),
            TextAlign = ContentAlignment.MiddleRight,
            ForeColor = Color.FromArgb(100, 116, 139),
            Font = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Regular)
        };

        _txtSsid = new TextBox
        {
            Location = new Point(20, 134),
            Size = new Size(400, 28),
            PlaceholderText = "请输入热点名称（支持中文，最多 32 字节）"
        };
        _txtSsid.TextChanged += (_, _) =>
        {
            UpdateSsidByteCounter();
            if (!_suppressControlEvents)
            {
                _isEditingCredentials = true;
            }
        };

        // 3. Password section
        var lblPassword = new Label
        {
            Text = "热点密码 (8~63 位英文/数字/符号)",
            Location = new Point(20, 174),
            Size = new Size(300, 22),
            ForeColor = Color.FromArgb(51, 65, 85)
        };

        _txtPassword = new TextBox
        {
            Location = new Point(20, 198),
            Size = new Size(326, 28),
            UseSystemPasswordChar = true,
            PlaceholderText = "请输入 8~63 位密码"
        };
        _txtPassword.TextChanged += (_, _) =>
        {
            if (!_suppressControlEvents)
            {
                _isEditingCredentials = true;
            }
        };

        _btnTogglePassword = new Button
        {
            Text = "显示",
            Location = new Point(354, 197),
            Size = new Size(66, 29),
            FlatStyle = FlatStyle.System
        };
        _btnTogglePassword.Click += (_, _) =>
        {
            _txtPassword.UseSystemPasswordChar = !_txtPassword.UseSystemPasswordChar;
            _btnTogglePassword.Text = _txtPassword.UseSystemPasswordChar ? "显示" : "隐藏";
        };

        // 4. Band + Save button row
        var lblBand = new Label
        {
            Text = "广播频段",
            Location = new Point(20, 238),
            Size = new Size(180, 22),
            ForeColor = Color.FromArgb(51, 65, 85)
        };

        _cmbBand = new ComboBox
        {
            Location = new Point(20, 262),
            Size = new Size(256, 28),
            DropDownStyle = ComboBoxStyle.DropDownList
        };
        PopulateBands(new HashSet<HotspotBand> { HotspotBand.Auto, HotspotBand.TwoPointFourGHz, HotspotBand.FiveGHz });
        _cmbBand.SelectedIndexChanged += (_, _) =>
        {
            if (!_suppressControlEvents)
            {
                _isEditingCredentials = true;
            }
        };

        _btnSaveConfig = new Button
        {
            Text = "保存配置",
            Location = new Point(288, 261),
            Size = new Size(132, 30),
            FlatStyle = FlatStyle.System
        };
        _btnSaveConfig.Click += async (_, _) => await OnSaveConfigClickedAsync();

        _lblValidationMsg = new Label
        {
            Text = string.Empty,
            Location = new Point(20, 296),
            Size = new Size(400, 20),
            ForeColor = Color.FromArgb(220, 38, 38),
            Font = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Regular)
        };

        // 5. Primary toggle button
        _btnPrimaryToggle = new Button
        {
            Text = "立即开启热点",
            Location = new Point(20, 322),
            Size = new Size(400, 42),
            BackColor = Color.FromArgb(37, 99, 235),
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Microsoft YaHei UI", 10.5f, FontStyle.Bold),
            Cursor = Cursors.Hand
        };
        _btnPrimaryToggle.FlatAppearance.BorderSize = 0;
        _btnPrimaryToggle.Click += async (_, _) => await OnPrimaryToggleClickedAsync();

        // 6. Divider + Checkboxes + Log link
        var divider = new Label
        {
            BorderStyle = BorderStyle.Fixed3D,
            Location = new Point(20, 378),
            Size = new Size(400, 2)
        };

        _chkAutoStart = new CheckBox
        {
            Text = "开机自动开启热点（静默驻留右下角托盘）",
            Location = new Point(20, 392),
            Size = new Size(390, 24),
            ForeColor = Color.FromArgb(30, 41, 59)
        };
        _chkAutoStart.CheckedChanged += async (_, _) =>
        {
            if (_suppressControlEvents) return;
            await _orchestrator.SetAutoStartAsync(_chkAutoStart.Checked);
        };

        _chkKeepAlive = new CheckBox
        {
            Text = "热点常开守护（断线 / 休眠 / 唤醒自动重开）",
            Location = new Point(20, 420),
            Size = new Size(320, 24),
            ForeColor = Color.FromArgb(30, 41, 59)
        };
        _chkKeepAlive.CheckedChanged += async (_, _) =>
        {
            if (_suppressControlEvents) return;
            await _orchestrator.SetKeepAliveAsync(_chkKeepAlive.Checked);
        };

        _lnkOpenLog = new LinkLabel
        {
            Text = "查看日志",
            Location = new Point(350, 423),
            Size = new Size(70, 22),
            TextAlign = ContentAlignment.MiddleRight,
            LinkColor = Color.FromArgb(37, 99, 235)
        };
        _lnkOpenLog.LinkClicked += (_, _) => _onOpenLog();

        Controls.AddRange(new Control[]
        {
            _statusCard,
            lblSsid,
            _lblSsidBytes,
            _txtSsid,
            lblPassword,
            _txtPassword,
            _btnTogglePassword,
            lblBand,
            _cmbBand,
            _btnSaveConfig,
            _lblValidationMsg,
            _btnPrimaryToggle,
            divider,
            _chkAutoStart,
            _chkKeepAlive,
            _lnkOpenLog
        });

        SyncConfigCheckboxes(_orchestrator.CurrentConfig);
        ApplySnapshot(_orchestrator.CurrentSnapshot);
    }

    public void PrepareForExit()
    {
        _isExiting = true;
    }

    public void ShowAndActivate()
    {
        if (!Visible)
        {
            Show();
        }

        if (WindowState == FormWindowState.Minimized)
        {
            WindowState = FormWindowState.Normal;
        }

        BringToFront();
        Activate();
    }

    public void UpdateSupportedBands(IReadOnlySet<HotspotBand> supportedBands)
    {
        if (InvokeRequired)
        {
            BeginInvoke(() => UpdateSupportedBands(supportedBands));
            return;
        }

        _suppressControlEvents = true;
        try
        {
            var currentSelected = (_cmbBand.SelectedItem as BandOption)?.Band ?? _orchestrator.CurrentConfig.PreferredBand;
            PopulateBands(supportedBands);
            SelectBand(currentSelected);
        }
        finally
        {
            _suppressControlEvents = false;
        }
    }

    public void ApplySnapshotThreadSafe(HotspotSnapshot snapshot)
    {
        if (IsDisposed)
        {
            return;
        }

        if (InvokeRequired)
        {
            BeginInvoke(() => ApplySnapshot(snapshot));
            return;
        }

        ApplySnapshot(snapshot);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!_isExiting && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            Hide();
            _onMinimizeToTray();
            return;
        }

        base.OnFormClosing(e);
    }

    private void SyncConfigCheckboxes(AppConfig config)
    {
        _suppressControlEvents = true;
        try
        {
            _chkAutoStart.Checked = config.AutoStartOnBoot;
            _chkKeepAlive.Checked = config.KeepAliveEnabled;
            if (!string.IsNullOrWhiteSpace(config.LastKnownSsid) && string.IsNullOrWhiteSpace(_txtSsid.Text))
            {
                _txtSsid.Text = config.LastKnownSsid;
                UpdateSsidByteCounter();
            }
            SelectBand(config.PreferredBand);
        }
        finally
        {
            _suppressControlEvents = false;
        }
    }

    private void ApplySnapshot(HotspotSnapshot snapshot)
    {
        _currentSnapshot = snapshot;
        Icon = _iconFactory.GetIcon(snapshot.State);

        _lblStatusTitle.Text = snapshot.StatusTitle;
        _lblStatusDetail.Text = snapshot.StatusDetail;
        _lblStatusDot.ForeColor = snapshot.State switch
        {
            HotspotState.Running => Color.FromArgb(22, 163, 74),
            HotspotState.WaitingForNetwork or HotspotState.Transitioning => Color.FromArgb(217, 119, 6),
            HotspotState.Error => Color.FromArgb(220, 38, 38),
            _ => Color.FromArgb(107, 114, 128)
        };

        var busy = snapshot.State == HotspotState.Transitioning;
        _btnPrimaryToggle.Enabled = !busy;
        _btnSaveConfig.Enabled = !busy;

        if (snapshot.State == HotspotState.Running)
        {
            _btnPrimaryToggle.Text = "关闭热点";
            _btnPrimaryToggle.BackColor = Color.FromArgb(220, 38, 38);
        }
        else if (busy)
        {
            _btnPrimaryToggle.Text = snapshot.StatusTitle;
            _btnPrimaryToggle.BackColor = Color.FromArgb(148, 163, 184);
        }
        else
        {
            _btnPrimaryToggle.Text = "立即开启热点";
            _btnPrimaryToggle.BackColor = Color.FromArgb(37, 99, 235);
        }

        // Never overwrite inputs while the user is actively editing credentials
        if (snapshot.Credentials is not null &&
            !_isEditingCredentials &&
            !_txtSsid.Focused &&
            !_txtPassword.Focused &&
            !_cmbBand.Focused)
        {
            _suppressControlEvents = true;
            try
            {
                _txtSsid.Text = snapshot.Credentials.Ssid;
                _txtPassword.Text = snapshot.Credentials.Passphrase;
                SelectBand(snapshot.Credentials.Band);
                UpdateSsidByteCounter();
            }
            finally
            {
                _suppressControlEvents = false;
            }
        }
    }

    private async Task OnPrimaryToggleClickedAsync()
    {
        _lblValidationMsg.Text = string.Empty;
        if (_currentSnapshot.State == HotspotState.Running)
        {
            await _orchestrator.StopManualAsync();
        }
        else
        {
            await _orchestrator.StartManualAsync();
        }
    }

    private async Task OnSaveConfigClickedAsync()
    {
        var selectedBand = (_cmbBand.SelectedItem as BandOption)?.Band ?? HotspotBand.Auto;
        var credentials = new ApCredentials(_txtSsid.Text.Trim(), _txtPassword.Text, selectedBand);
        var validation = ApConfigValidator.Validate(credentials);
        if (!validation.IsValid)
        {
            _lblValidationMsg.ForeColor = Color.FromArgb(220, 38, 38);
            _lblValidationMsg.Text = validation.ErrorMessage;
            return;
        }

        _lblValidationMsg.ForeColor = Color.FromArgb(100, 116, 139);
        _lblValidationMsg.Text = "正在保存配置...";

        var result = await _orchestrator.UpdateCredentialsAsync(credentials);
        if (result.Success)
        {
            _isEditingCredentials = false;
            _lblValidationMsg.ForeColor = Color.FromArgb(22, 163, 74);
            _lblValidationMsg.Text = string.IsNullOrWhiteSpace(result.UserMessage)
                ? "热点配置已保存并生效。"
                : result.UserMessage;
        }
        else
        {
            _lblValidationMsg.ForeColor = Color.FromArgb(220, 38, 38);
            _lblValidationMsg.Text = result.UserMessage;
        }
    }

    private void PopulateBands(IReadOnlySet<HotspotBand> supported)
    {
        _cmbBand.Items.Clear();
        _cmbBand.Items.Add(new BandOption(HotspotBand.Auto, "自动 (推荐)"));
        if (supported.Contains(HotspotBand.TwoPointFourGHz))
        {
            _cmbBand.Items.Add(new BandOption(HotspotBand.TwoPointFourGHz, "2.4 GHz（兼容性好）"));
        }
        if (supported.Contains(HotspotBand.FiveGHz))
        {
            _cmbBand.Items.Add(new BandOption(HotspotBand.FiveGHz, "5 GHz（速度更快）"));
        }
        if (_cmbBand.Items.Count > 0)
        {
            _cmbBand.SelectedIndex = 0;
        }
    }

    private void SelectBand(HotspotBand band)
    {
        for (var i = 0; i < _cmbBand.Items.Count; i++)
        {
            if (_cmbBand.Items[i] is BandOption opt && opt.Band == band)
            {
                _cmbBand.SelectedIndex = i;
                return;
            }
        }
        if (_cmbBand.Items.Count > 0)
        {
            _cmbBand.SelectedIndex = 0;
        }
    }

    private void UpdateSsidByteCounter()
    {
        var bytes = ApConfigValidator.GetSsidByteCount(_txtSsid.Text.Trim());
        _lblSsidBytes.Text = $"{bytes}/32 字节";
        _lblSsidBytes.ForeColor = bytes is >= 1 and <= 32
            ? Color.FromArgb(100, 116, 139)
            : Color.FromArgb(220, 38, 38);
    }
}
