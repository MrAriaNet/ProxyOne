using ProxyOne.App.Ui;
using ProxyOne.Core.Models;
using ProxyOne.Core.Proxy;

namespace ProxyOne.App.Forms;

public sealed class BulkLimitsForm : Form
{
    private readonly ProxyHost _host;
    private readonly HashSet<int> _selectedIds;
    private readonly ComboBox _scope = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 280 };
    private readonly ComboBox _group = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 280 };
    private readonly CheckBox _setClients = new() { AutoSize = true, Text = "Apply", Margin = new Padding(0, 6, 8, 0) };
    private readonly CheckBox _setConnections = new() { AutoSize = true, Text = "Apply", Margin = new Padding(0, 6, 8, 0) };
    private readonly CheckBox _setBandwidth = new() { AutoSize = true, Text = "Apply", Margin = new Padding(0, 6, 8, 0) };
    private readonly CheckBox _setUpload = new() { AutoSize = true, Text = "Apply", Margin = new Padding(0, 6, 8, 0) };
    private readonly CheckBox _setDownload = new() { AutoSize = true, Text = "Apply", Margin = new Padding(0, 6, 8, 0) };
    private readonly NumericUpDown _maxClients = LimitBox();
    private readonly NumericUpDown _maxConnections = LimitBox();
    private readonly NumericUpDown _bandwidth = LimitBox();
    private readonly NumericUpDown _upload = LimitBox();
    private readonly NumericUpDown _download = LimitBox();
    private readonly Label _targetHint = new()
    {
        AutoSize = true,
        ForeColor = UiTheme.TextSecondary,
        Font = UiTheme.SmallFont,
        Margin = new Padding(0, 4, 0, 0)
    };

    public BulkLimitsForm(ProxyHost host, IReadOnlyCollection<int> selectedIds)
    {
        _host = host;
        _selectedIds = selectedIds.ToHashSet();
        UiTheme.ApplyForm(this);
        Text = "Bulk edit limits";
        FormBorderStyle = FormBorderStyle.Sizable;
        MaximizeBox = true;
        MinimizeBox = false;
        ClientSize = new Size(680, 620);
        UiLayout.KeepOnScreen(this, new Size(560, 420));

        _scope.Items.AddRange([
            "Selected accounts",
            "All accounts",
            "User group"
        ]);
        foreach (var name in GroupNames())
        {
            _group.Items.Add(name);
        }

        if (_group.Items.Count > 0)
        {
            _group.SelectedIndex = 0;
        }

        WireLimit(_setClients, _maxClients);
        WireLimit(_setConnections, _maxConnections);
        WireLimit(_setBandwidth, _bandwidth);
        WireLimit(_setUpload, _upload);
        WireLimit(_setDownload, _download);

        var header = new Panel
        {
            Dock = DockStyle.Top,
            Height = 72,
            BackColor = UiTheme.Surface
        };
        UiTheme.AttachHeaderChrome(header);
        header.Controls.Add(new Label
        {
            Text = "Bulk edit limits",
            Font = UiTheme.SectionFont,
            ForeColor = UiTheme.TextPrimary,
            AutoSize = true,
            Location = new Point(18, 14)
        });
        header.Controls.Add(new Label
        {
            Text = "Set limits for many accounts at once, including upload and download allowances.",
            Font = UiTheme.SmallFont,
            ForeColor = UiTheme.TextSecondary,
            AutoSize = true,
            Location = new Point(18, 40)
        });

        var editor = UiLayout.FieldGrid(150, UiTheme.AppBg);
        var row = 0;
        UiLayout.AddField(editor, ref row, "Apply to", _scope);
        UiLayout.AddField(editor, ref row, "Group", _group);
        UiLayout.AddField(editor, ref row, "Max clients", LimitEditor(_setClients, _maxClients));
        UiLayout.AddField(editor, ref row, "Max connections", LimitEditor(_setConnections, _maxConnections));
        UiLayout.AddField(editor, ref row, "Bandwidth KB/s", LimitEditor(_setBandwidth, _bandwidth));
        UiLayout.AddField(editor, ref row, "Upload MB", LimitEditor(_setUpload, _upload));
        UiLayout.AddField(editor, ref row, "Download MB", LimitEditor(_setDownload, _download));
        var hint = UiTheme.CreateMutedLabel(
            "Speed is KB/s. Allowances are MB saved on each account. -1 means unlimited for speed, or inherit the group allowance for traffic. 0 blocks that direction. Only checked limits are saved.");
        UiLayout.AddField(editor, ref row, "", hint);
        UiLayout.AddField(editor, ref row, "", _targetHint);
        foreach (var label in new[] { hint, _targetHint })
        {
            label.MinimumSize = Size.Empty;
            label.MaximumSize = new Size(460, 0);
            label.AutoSize = true;
            label.Anchor = AnchorStyles.Left | AnchorStyles.Top;
            label.Margin = new Padding(0, 6, 12, 6);
        }

        var body = UiLayout.HostFieldGrid(editor);
        var buttons = ButtonBar(out var apply);
        apply.Click += (_, _) => Apply();
        AcceptButton = apply;

        _scope.SelectedIndexChanged += (_, _) => UpdateScope();
        _group.SelectedIndexChanged += (_, _) => RefreshTargetHint();
        _scope.SelectedIndex = _selectedIds.Count > 0 ? 0 : 1;

        Controls.Add(body);
        Controls.Add(buttons);
        Controls.Add(header);
        UpdateScope();
    }

    private static NumericUpDown LimitBox() => new()
    {
        Minimum = -1,
        Maximum = 10_000_000,
        Value = -1,
        Increment = 1,
        DecimalPlaces = 0,
        ThousandsSeparator = false,
        Width = 140,
        TextAlign = HorizontalAlignment.Left,
        BorderStyle = BorderStyle.FixedSingle,
        Font = UiTheme.BodyFont,
        Margin = new Padding(0, 2, 0, 0),
        Enabled = false
    };

    private static void WireLimit(CheckBox apply, NumericUpDown value)
    {
        apply.CheckedChanged += (_, _) => value.Enabled = apply.Checked;
    }

    private static FlowLayoutPanel LimitEditor(CheckBox apply, NumericUpDown value)
    {
        var row = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            FlowDirection = FlowDirection.LeftToRight,
            BackColor = Color.Transparent,
            Margin = new Padding(0),
            Padding = new Padding(0)
        };
        row.Controls.Add(apply);
        row.Controls.Add(value);
        return row;
    }

    private IEnumerable<string> GroupNames()
    {
        return _host.Store.GetUserGroups().Select(group => group.Name)
            .Concat(_host.Store.GetAccounts().Select(account => account.GroupName))
            .Select(name => name.Trim())
            .Where(name => name.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase);
    }

    private void UpdateScope()
    {
        _group.Enabled = _scope.SelectedIndex == 2 && _group.Items.Count > 0;
        RefreshTargetHint();
    }

    private void RefreshTargetHint()
    {
        var count = ResolveTargets().Count;
        _targetHint.Text = _scope.SelectedIndex switch
        {
            1 => $"{count} account(s) will be updated.",
            2 => _group.Items.Count == 0
                ? "No user groups yet. Choose another scope."
                : $"{count} account(s) in this group will be updated.",
            _ => count == 0
                ? "No accounts are selected. Hold Ctrl or Shift in the list, or choose another scope."
                : $"{count} selected account(s) will be updated."
        };
    }

    private List<Account> ResolveTargets()
    {
        var accounts = _host.Store.GetAccounts();
        return _scope.SelectedIndex switch
        {
            1 => accounts,
            2 => accounts.Where(account => SameGroup(account.GroupName, _group.SelectedItem?.ToString())).ToList(),
            _ => accounts.Where(account => _selectedIds.Contains(account.Id)).ToList()
        };
    }

    private static bool SameGroup(string? left, string? right) =>
        string.Equals((left ?? string.Empty).Trim(), (right ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase);

    private void Apply()
    {
        if (!_setClients.Checked && !_setConnections.Checked && !_setBandwidth.Checked &&
            !_setUpload.Checked && !_setDownload.Checked)
        {
            MessageBox.Show(this, "Check at least one limit to change.", "ProxyOne",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        if (_scope.SelectedIndex == 2 && _group.SelectedItem is null)
        {
            MessageBox.Show(this, "Choose a user group.", "ProxyOne",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var targets = ResolveTargets();
        if (targets.Count == 0)
        {
            MessageBox.Show(this, "No accounts match that selection.", "ProxyOne",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var patch = new AccountLimitPatch
        {
            SetMaxClients = _setClients.Checked,
            MaxClients = (int)_maxClients.Value,
            SetMaxConnections = _setConnections.Checked,
            MaxConnections = (int)_maxConnections.Value,
            SetBandwidth = _setBandwidth.Checked,
            BandwidthKilobytesPerSecond = (long)_bandwidth.Value,
            SetMaxUpload = _setUpload.Checked,
            MaxUploadMegabytes = (long)_upload.Value,
            SetMaxDownload = _setDownload.Checked,
            MaxDownloadMegabytes = (long)_download.Value
        };

        var summary = new List<string> { $"Update {targets.Count} account(s)?" };
        if (patch.SetMaxClients)
        {
            summary.Add("Max clients: " + FormatLimit(patch.MaxClients));
        }

        if (patch.SetMaxConnections)
        {
            summary.Add("Max connections: " + FormatLimit(patch.MaxConnections));
        }

        if (patch.SetBandwidth)
        {
            summary.Add("Bandwidth: " + FormatSpeed(patch.BandwidthKilobytesPerSecond));
        }

        if (patch.SetMaxUpload)
        {
            summary.Add("Upload: " + FormatAllowance(patch.MaxUploadMegabytes));
        }

        if (patch.SetMaxDownload)
        {
            summary.Add("Download: " + FormatAllowance(patch.MaxDownloadMegabytes));
        }

        if (MessageBox.Show(this, string.Join(Environment.NewLine, summary), "ProxyOne",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
        {
            return;
        }

        foreach (var account in targets)
        {
            patch.ApplyTo(account);
            _host.Store.SaveAccount(account);
        }

        DialogResult = DialogResult.OK;
    }

    private static string FormatLimit(int value) => value < 0 ? "Unlimited" : value.ToString();

    private static string FormatSpeed(long kilobytesPerSecond) =>
        kilobytesPerSecond <= 0 ? "Unlimited" : $"{kilobytesPerSecond} KB/s";

    private static string FormatAllowance(long megabytes) => megabytes switch
    {
        < 0 => "Use group / unlimited",
        0 => "Blocked",
        _ => $"{megabytes} MB"
    };

    private Panel ButtonBar(out Button apply)
    {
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
        apply = new Button { Text = "Apply", Width = 100, Height = 36, Margin = new Padding(0) };
        UiTheme.StyleSecondaryButton(cancel);
        UiTheme.StylePrimaryButton(apply);
        flow.Controls.Add(cancel);
        flow.Controls.Add(apply);
        buttons.Controls.Add(flow);
        buttons.Resize += (_, _) =>
        {
            flow.Left = Math.Max(8, buttons.ClientSize.Width - flow.Width - 16);
            flow.Top = Math.Max(8, (buttons.ClientSize.Height - flow.Height) / 2);
        };
        CancelButton = cancel;
        return buttons;
    }
}
