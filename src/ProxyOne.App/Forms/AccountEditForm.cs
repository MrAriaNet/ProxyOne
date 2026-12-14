using ProxyOne.App.Ui;
using ProxyOne.Core.Models;
using ProxyOne.Core.Proxy;
using ProxyOne.Core.Storage;

namespace ProxyOne.App.Forms;

public sealed class AccountEditForm : Form
{
    private readonly ProxyHost _host;
    private readonly Account _account;
    private readonly CheckBox _enabled = new() { Text = "Enabled", AutoSize = true };
    private readonly TextBox _userName = new() { Width = 220 };
    private readonly PasswordEntry _password = new() { Width = 220 };
    private readonly ComboBox _authType = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 220 };
    private readonly TextBox _ip = new() { Width = 220 };
    private readonly TextBox _ipStart = new() { Width = 100 };
    private readonly TextBox _ipEnd = new() { Width = 100 };
    private readonly TextBox _mac = new() { Width = 220 };
    private readonly ComboBox _group = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 220 };
    private readonly NumericUpDown _maxClients = new() { Minimum = -1, Maximum = 100000, Width = 220 };
    private readonly NumericUpDown _maxConn = new() { Minimum = -1, Maximum = 100000, Width = 220 };
    private readonly NumericUpDown _bandwidth = new() { Minimum = -1, Maximum = 10_000_000, DecimalPlaces = 0, Increment = 1, Width = 120 };
    private readonly NumericUpDown _upload = QuotaBox();
    private readonly NumericUpDown _download = QuotaBox();
    private readonly CheckBox _svcHttp = new() { Text = "HTTP", AutoSize = true, Margin = new Padding(0, 2, 16, 2) };
    private readonly CheckBox _svcSocks = new() { Text = "SOCKS", AutoSize = true, Margin = new Padding(0, 2, 16, 2) };
    private readonly CheckBox _svcFtp = new() { Text = "FTP", AutoSize = true, Margin = new Padding(0, 2, 16, 2) };
    private readonly CheckBox _svcMail = new() { Text = "Mail", AutoSize = true, Margin = new Padding(0, 2, 16, 2) };
    private readonly CheckBox _svcMap = new() { Text = "Port map", AutoSize = true, Margin = new Padding(0, 2, 16, 2) };
    private readonly ComboBox _filter = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 220 };
    private readonly ComboBox _schedule = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 220 };
    private readonly DateTimePicker _autoDisable = new()
    {
        Width = 176,
        ShowCheckBox = true,
        Checked = false,
        Format = DateTimePickerFormat.Custom,
        CustomFormat = "yyyy-MM-dd HH:mm"
    };

    public AccountEditForm(ProxyHost host, Account account)
    {
        _host = host;
        _account = account;
        UiTheme.ApplyForm(this);
        Text = account.Id == 0 ? "New Account" : "Edit Account";
        FormBorderStyle = FormBorderStyle.Sizable;
        MaximizeBox = true;
        MinimizeBox = false;
        ClientSize = new Size(860, 640);
        UiLayout.KeepOnScreen(this, new Size(720, 460));

        _authType.Items.AddRange(Enum.GetNames<AuthType>());
        _filter.Items.Add("");
        foreach (var rule in host.Store.GetWebFilters())
        {
            _filter.Items.Add(rule.Name);
        }

        _schedule.Items.Add("");
        foreach (var rule in host.Store.GetTimeSchedules())
        {
            _schedule.Items.Add(rule.Name);
        }

        _group.Items.Add("");
        foreach (var group in host.Store.GetUserGroups())
        {
            _group.Items.Add(group.Name);
        }

        var header = new Panel
        {
            Dock = DockStyle.Top,
            Height = 58,
            BackColor = UiTheme.Surface
        };
        UiTheme.AttachHeaderChrome(header);
        header.Controls.Add(new Label
        {
            Text = account.Id == 0 ? "Create account" : "Edit account",
            Font = UiTheme.SectionFont,
            ForeColor = UiTheme.TextPrimary,
            AutoSize = true,
            Location = new Point(18, 18)
        });

        var panel = UiLayout.TwoColumnGrid(UiTheme.AppBg);
        var row = 0;
        UiLayout.AddSpan(panel, ref row, "", _enabled);
        UiLayout.AddPair(panel, ref row, "User name", _userName, "Password", _password);
        UiLayout.AddPair(panel, ref row, "Auth type", _authType, "Group", _group);
        UiLayout.AddPair(panel, ref row, "IP address", _ip, "MAC address", _mac);
        var fieldHeight = UiLayout.StandardFieldHeight;
        var range = new Panel
        {
            Height = fieldHeight,
            MinimumSize = new Size(240, fieldHeight)
        };
        var to = new Label
        {
            Text = "to",
            AutoSize = true,
            ForeColor = UiTheme.TextMuted
        };
        range.Controls.Add(_ipStart);
        range.Controls.Add(to);
        range.Controls.Add(_ipEnd);
        void LayoutRange()
        {
            const int gap = 8;
            var boxWidth = Math.Max(80, (range.ClientSize.Width - to.PreferredWidth - gap * 2) / 2);
            _ipStart.SetBounds(0, 0, boxWidth, fieldHeight);
            to.Location = new Point(_ipStart.Right + gap, Math.Max(0, (fieldHeight - to.Height) / 2));
            _ipEnd.SetBounds(to.Right + gap, 0, Math.Max(80, range.ClientSize.Width - (to.Right + gap)), fieldHeight);
        }
        range.Resize += (_, _) => LayoutRange();
        range.HandleCreated += (_, _) => LayoutRange();
        UiLayout.AddSpan(panel, ref row, "IP range", range, lockHeight: true);
        UiLayout.AddPair(panel, ref row, "Max clients", _maxClients, "Max connections", _maxConn);
        UiLayout.AddPair(panel, ref row, "Bandwidth KB/s", _bandwidth, "Auto disable at", _autoDisable);
        UiLayout.AddPair(panel, ref row, "Upload MB", _upload, "Download MB", _download);
        var allowanceHint = UiTheme.CreateMutedLabel(
            "Allowances are megabytes. -1 uses the group allowance, or unlimited when the group has none. 0 blocks that direction.");
        UiLayout.AddSpan(panel, ref row, "", allowanceHint);
        allowanceHint.MinimumSize = Size.Empty;
        allowanceHint.MaximumSize = new Size(640, 0);
        allowanceHint.AutoSize = true;
        allowanceHint.Anchor = AnchorStyles.Left | AnchorStyles.Top;
        allowanceHint.Margin = new Padding(0, 4, 12, 4);
        UiLayout.AddPair(panel, ref row, "Web filter", _filter, "Time schedule", _schedule);
        var services = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = true,
            FlowDirection = FlowDirection.LeftToRight,
            Padding = new Padding(0),
            Margin = new Padding(0),
            BackColor = Color.Transparent
        };
        services.Controls.AddRange(new Control[] { _svcHttp, _svcSocks, _svcFtp, _svcMail, _svcMap });
        UiLayout.AddSpan(panel, ref row, "Services", services);

        foreach (var box in new TextBox[] { _userName, _ip, _ipStart, _ipEnd, _mac })
        {
            UiTheme.StyleTextBox(box);
        }

        var body = UiLayout.HostFieldGrid(panel);

        var buttons = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = 64,
            BackColor = UiTheme.Surface,
            Padding = new Padding(16, 12, 16, 12)
        };
        buttons.Paint += (_, e) =>
        {
            using var pen = new Pen(UiTheme.Border);
            e.Graphics.DrawLine(pen, 0, 0, buttons.Width, 0);
        };
        var flow = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            Margin = new Padding(0),
            Padding = new Padding(0),
            Anchor = AnchorStyles.Top | AnchorStyles.Right
        };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Width = 100, Height = 36, Margin = new Padding(0, 0, 8, 0) };
        var save = new Button { Text = "Save", Width = 100, Height = 36, Margin = new Padding(0) };
        UiTheme.StyleSecondaryButton(cancel);
        UiTheme.StylePrimaryButton(save);
        save.Click += (_, _) => Save();
        flow.Controls.Add(cancel);
        flow.Controls.Add(save);
        buttons.Controls.Add(flow);
        buttons.Resize += (_, _) =>
        {
            var wanted = flow.Height + 24;
            if (wanted > 64 && buttons.Height != wanted)
            {
                buttons.Height = wanted;
            }

            flow.Left = Math.Max(8, buttons.ClientSize.Width - flow.Width - 16);
            flow.Top = Math.Max(8, (buttons.ClientSize.Height - flow.Height) / 2);
        };
        AcceptButton = save;
        CancelButton = cancel;

        Controls.Add(body);
        Controls.Add(buttons);
        Controls.Add(header);
        LoadAccount();
    }

    private static NumericUpDown QuotaBox() => new()
    {
        Minimum = -1,
        Maximum = 10_000_000,
        Value = -1,
        Increment = 1,
        DecimalPlaces = 0,
        Width = 120,
        TextAlign = HorizontalAlignment.Left,
        BorderStyle = BorderStyle.FixedSingle,
        Font = UiTheme.BodyFont
    };

    private void LoadAccount()
    {
        _enabled.Checked = _account.Enabled;
        _userName.Text = _account.UserName;
        _password.Value = PasswordProtector.Unprotect(_account.PasswordProtected);
        UiLayout.SelectOrFirst(_authType, _account.AuthType.ToString());
        _ip.Text = _account.IpAddress;
        _ipStart.Text = _account.IpRangeStart;
        _ipEnd.Text = _account.IpRangeEnd;
        _mac.Text = _account.MacAddress;
        UiLayout.SelectOrFirst(_group, _account.GroupName);
        _maxClients.Value = UiLayout.Clamp(_account.MaxConcurrentClients, _maxClients.Minimum, _maxClients.Maximum);
        _maxConn.Value = UiLayout.Clamp(_account.MaxConnections, _maxConn.Minimum, _maxConn.Maximum);
        _bandwidth.Value = UiLayout.Clamp(
            BandwidthRate.ToKilobytesPerSecond(_account.BandwidthBytesPerSecond),
            _bandwidth.Minimum,
            _bandwidth.Maximum);
        _upload.Value = UiLayout.Clamp(TrafficQuota.ToMegabytes(_account.MaxUploadBytes), _upload.Minimum, _upload.Maximum);
        _download.Value = UiLayout.Clamp(TrafficQuota.ToMegabytes(_account.MaxDownloadBytes), _download.Minimum, _download.Maximum);
        _svcHttp.Checked = (_account.AllowedServices & ProxyServices.Http) != 0;
        _svcSocks.Checked = (_account.AllowedServices & ProxyServices.Socks) != 0;
        _svcFtp.Checked = (_account.AllowedServices & ProxyServices.Ftp) != 0;
        _svcMail.Checked = (_account.AllowedServices & ProxyServices.Mail) != 0;
        _svcMap.Checked = (_account.AllowedServices & ProxyServices.PortMap) != 0;
        UiLayout.SelectOrFirst(_filter, _account.WebFilterName);
        UiLayout.SelectOrFirst(_schedule, _account.TimeScheduleName);
        if (_account.AutoDisableAt is { } disableAt && disableAt >= _autoDisable.MinDate && disableAt <= _autoDisable.MaxDate)
        {
            _autoDisable.Checked = true;
            _autoDisable.Value = disableAt;
        }
    }

    private void Save()
    {
        if (string.IsNullOrWhiteSpace(_userName.Text))
        {
            MessageBox.Show(this, "User name is required.", "ProxyOne", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        var previousName = _account.UserName;
        _account.Enabled = _enabled.Checked;
        _account.UserName = _userName.Text.Trim();
        _account.PasswordProtected = PasswordProtector.Protect(_password.Value);
        _account.AuthType = Enum.Parse<AuthType>(_authType.SelectedItem?.ToString() ?? nameof(AuthType.UserPassword));
        _account.IpAddress = _ip.Text.Trim();
        _account.IpRangeStart = _ipStart.Text.Trim();
        _account.IpRangeEnd = _ipEnd.Text.Trim();
        _account.MacAddress = _mac.Text.Trim();
        _account.GroupName = _group.SelectedItem?.ToString() ?? string.Empty;
        _account.MaxConcurrentClients = (int)_maxClients.Value;
        _account.MaxConnections = (int)_maxConn.Value;
        _account.BandwidthBytesPerSecond = BandwidthRate.FromKilobytesPerSecond((long)_bandwidth.Value);
        _account.MaxUploadBytes = TrafficQuota.FromMegabytes((long)_upload.Value);
        _account.MaxDownloadBytes = TrafficQuota.FromMegabytes((long)_download.Value);
        var services = ProxyServices.None;
        if (_svcHttp.Checked) services |= ProxyServices.Http;
        if (_svcSocks.Checked) services |= ProxyServices.Socks;
        if (_svcFtp.Checked) services |= ProxyServices.Ftp;
        if (_svcMail.Checked) services |= ProxyServices.Mail;
        if (_svcMap.Checked) services |= ProxyServices.PortMap;
        _account.AllowedServices = services;
        _account.WebFilterName = _filter.SelectedItem?.ToString() ?? string.Empty;
        _account.TimeScheduleName = _schedule.SelectedItem?.ToString() ?? string.Empty;
        _account.AutoDisableAt = _autoDisable.Checked ? _autoDisable.Value : null;
        _host.Store.SaveAccount(_account);
        if (!string.Equals(previousName, _account.UserName, StringComparison.OrdinalIgnoreCase))
        {
            _host.DisconnectUser(previousName);
        }

        if (!_account.Enabled)
        {
            _host.DisconnectUser(_account.UserName);
        }

        DialogResult = DialogResult.OK;
    }
}
