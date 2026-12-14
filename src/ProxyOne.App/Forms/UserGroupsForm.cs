using ProxyOne.App.Ui;
using ProxyOne.Core.Models;
using ProxyOne.Core.Proxy;

namespace ProxyOne.App.Forms;

public sealed class UserGroupsForm : Form
{
    private static readonly string[] PolicyLabels =
    [
        "Allow all sites except the blocked list",
        "Block all sites except the allowed list"
    ];

    private readonly ProxyHost _host;
    private readonly ListBox _list = new() { DisplayMember = nameof(UserGroup.Name) };
    private readonly TextBox _name = new() { Width = 320 };
    private readonly TextBox _description = new() { Width = 320 };
    private readonly NumericUpDown _upload = QuotaBox();
    private readonly NumericUpDown _download = QuotaBox();
    private readonly ComboBox _policy = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 320 };
    private readonly TextBox _allowed = new() { Width = 320, Height = 130, Multiline = true, ScrollBars = ScrollBars.Vertical, AcceptsReturn = true };
    private readonly TextBox _blocked = new() { Width = 320, Height = 130, Multiline = true, ScrollBars = ScrollBars.Vertical, AcceptsReturn = true };
    private readonly Label _members = new() { AutoSize = true, MaximumSize = new Size(520, 0) };
    private UserGroup? _current;

    public UserGroupsForm(ProxyHost host)
    {
        _host = host;
        UiTheme.ApplyForm(this);
        Text = "User Groups";
        FormBorderStyle = FormBorderStyle.Sizable;
        MaximizeBox = true;
        MinimizeBox = false;
        ClientSize = new Size(860, 680);
        UiLayout.KeepOnScreen(this, new Size(700, 480));

        _policy.Items.AddRange(PolicyLabels);
        _allowed.MinimumSize = new Size(160, 130);
        _blocked.MinimumSize = new Size(160, 130);
        foreach (var box in new[] { _name, _description, _allowed, _blocked })
        {
            UiTheme.StyleTextBox(box);
        }

        _members.ForeColor = UiTheme.TextSecondary;
        var hint = UiTheme.CreateMutedLabel(
            "One site per line, e.g. instagram.com — this also covers www.instagram.com and every other subdomain. " +
            "Wildcards (*.example.com) work too. If a site matches both lists, the more specific entry wins, " +
            "so you can block google.com and still allow mail.google.com. Rules apply to new connections.");

        var editor = UiLayout.FieldGrid(150, UiTheme.AppBg);
        var row = 0;
        UiLayout.AddField(editor, ref row, "Group name", _name);
        UiLayout.AddField(editor, ref row, "Description", _description);
        UiLayout.AddField(editor, ref row, "Upload MB", _upload);
        UiLayout.AddField(editor, ref row, "Download MB", _download);
        var allowance = UiTheme.CreateMutedLabel(
            "Megabytes for each member who does not have their own allowance. -1 means unlimited. 0 blocks that direction. A member's own allowance is used instead when it is set.");
        UiLayout.AddField(editor, ref row, "", allowance);
        UiLayout.AddField(editor, ref row, "Site policy", _policy);
        UiLayout.AddField(editor, ref row, "Allowed sites", _allowed, lockHeight: true);
        UiLayout.AddField(editor, ref row, "Blocked sites", _blocked, lockHeight: true);
        UiLayout.AddField(editor, ref row, "", hint);
        UiLayout.AddField(editor, ref row, "Members", _members);
        foreach (var label in new[] { allowance, hint, _members })
        {
            label.MinimumSize = Size.Empty;
            label.MaximumSize = new Size(520, 0);
            label.AutoSize = true;
            label.Anchor = AnchorStyles.Left | AnchorStyles.Top;
            label.Margin = new Padding(0, 6, 12, 6);
        }

        var body = UiLayout.HostFieldGrid(editor);

        var side = new Panel
        {
            Dock = DockStyle.Left,
            Width = 210,
            BackColor = UiTheme.AppBg,
            Padding = new Padding(12, 12, 8, 12)
        };
        _list.Dock = DockStyle.Fill;
        _list.BackColor = UiTheme.Surface;
        _list.BorderStyle = BorderStyle.FixedSingle;
        _list.IntegralHeight = false;
        side.Controls.Add(_list);
        side.Controls.Add(new Label
        {
            Text = "Groups",
            Dock = DockStyle.Top,
            Height = 28,
            Font = UiTheme.BodyBoldFont,
            ForeColor = UiTheme.TextSecondary,
            Padding = new Padding(2, 4, 0, 0)
        });

        var bottom = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            Height = 64,
            Padding = new Padding(12),
            BackColor = UiTheme.Surface
        };
        bottom.Controls.Add(Btn("New group", NewGroup, primary: true));
        bottom.Controls.Add(Btn("Save", SaveGroup));
        var delete = Btn("Delete", DeleteGroup);
        delete.ForeColor = UiTheme.Danger;
        bottom.Controls.Add(delete);
        bottom.Controls.Add(Btn("Close", (_, _) => Close()));

        Controls.Add(body);
        Controls.Add(side);
        Controls.Add(bottom);
        _list.SelectedIndexChanged += (_, _) => LoadSelected();
        Reload();
        if (_list.Items.Count > 0)
        {
            _list.SelectedIndex = 0;
        }
        else
        {
            NewGroup(null, EventArgs.Empty);
        }
    }

    private static Button Btn(string text, EventHandler handler, bool primary = false)
    {
        var b = new Button { Text = text, AutoSize = true, Margin = new Padding(0, 0, 8, 0), MinimumSize = new Size(88, 36) };
        if (primary) UiTheme.StylePrimaryButton(b); else UiTheme.StyleSecondaryButton(b);
        b.Click += handler;
        return b;
    }

    private void Reload(int? selectId = null)
    {
        _list.Items.Clear();
        foreach (var group in _host.Store.GetUserGroups())
        {
            _list.Items.Add(group);
            if (group.Id == selectId)
            {
                _list.SelectedItem = group;
            }
        }
    }

    private void LoadSelected()
    {
        if (_list.SelectedItem is not UserGroup group)
        {
            return;
        }

        _current = group;
        _name.Text = group.Name;
        _description.Text = group.Description;
        _upload.Value = UiLayout.Clamp(TrafficQuota.ToMegabytes(group.MaxUploadBytes), _upload.Minimum, _upload.Maximum);
        _download.Value = UiLayout.Clamp(TrafficQuota.ToMegabytes(group.MaxDownloadBytes), _download.Minimum, _download.Maximum);
        _policy.SelectedIndex = (int)group.Policy;
        _allowed.Text = ToLines(group.AllowedSites);
        _blocked.Text = ToLines(group.BlockedSites);
        ShowMembers(group.Name);
    }

    private void ShowMembers(string groupName)
    {
        var members = _host.Store.GetAccounts()
            .Where(a => !a.IsGroup && groupName.Length > 0 &&
                        string.Equals(a.GroupName, groupName, StringComparison.OrdinalIgnoreCase))
            .Select(a => a.UserName)
            .ToList();
        _members.Text = members.Count == 0
            ? "No accounts yet. Assign accounts to this group from Accounts → Edit → Group."
            : $"{members.Count} account(s): {string.Join(", ", members)}";
    }

    private void NewGroup(object? sender, EventArgs e)
    {
        _list.ClearSelected();
        _current = new UserGroup { Policy = GroupSitePolicy.AllowAllExceptBlocked };
        _name.Text = "New group";
        _description.Text = string.Empty;
        _upload.Value = -1;
        _download.Value = -1;
        _policy.SelectedIndex = 0;
        _allowed.Text = string.Empty;
        _blocked.Text = string.Empty;
        _members.Text = "Save the group, then assign accounts to it from Accounts → Edit → Group.";
        _name.Focus();
        _name.SelectAll();
    }

    private void SaveGroup(object? sender, EventArgs e)
    {
        _current ??= new UserGroup();
        var name = _name.Text.Trim();
        if (name.Length == 0)
        {
            MessageBox.Show(this, "Group name is required.", "ProxyOne", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        var current = _current;
        if (_host.Store.GetUserGroups().Any(g => g.Id != current.Id &&
                                                  string.Equals(g.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            MessageBox.Show(this, $"A group named '{name}' already exists.", "ProxyOne",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        var policy = (GroupSitePolicy)Math.Max(0, _policy.SelectedIndex);
        var allowed = GroupPolicyEngine.ParseSites(_allowed.Text);
        if (policy == GroupSitePolicy.BlockAllExceptAllowed && allowed.Count == 0 &&
            MessageBox.Show(this,
                "The allowed list is empty, so members of this group will not be able to open any site. Save anyway?",
                "ProxyOne", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
        {
            return;
        }

        current.Name = name;
        current.Description = _description.Text.Trim();
        current.MaxUploadBytes = TrafficQuota.FromMegabytes((long)_upload.Value);
        current.MaxDownloadBytes = TrafficQuota.FromMegabytes((long)_download.Value);
        current.Policy = policy;
        current.AllowedSites = string.Join(Environment.NewLine, allowed);
        current.BlockedSites = string.Join(Environment.NewLine, GroupPolicyEngine.ParseSites(_blocked.Text));
        _host.Store.SaveUserGroup(current);
        Reload(current.Id);
        LoadSelected();
    }

    private void DeleteGroup(object? sender, EventArgs e)
    {
        if (_current is null || _current.Id == 0)
        {
            return;
        }

        if (MessageBox.Show(this,
                $"Delete group '{_current.Name}'? Its accounts are kept but will no longer have site rules from this group.",
                "ProxyOne", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
        {
            return;
        }

        _host.Store.DeleteUserGroup(_current.Id);
        _current = null;
        Reload();
        if (_list.Items.Count > 0)
        {
            _list.SelectedIndex = 0;
        }
        else
        {
            NewGroup(null, EventArgs.Empty);
        }
    }

    private static NumericUpDown QuotaBox() => new()
    {
        Minimum = -1,
        Maximum = 10_000_000,
        Value = -1,
        Increment = 1,
        DecimalPlaces = 0,
        Width = 140,
        TextAlign = HorizontalAlignment.Left,
        BorderStyle = BorderStyle.FixedSingle,
        Font = UiTheme.BodyFont
    };

    private static string ToLines(string sites) =>
        string.Join(Environment.NewLine, GroupPolicyEngine.ParseSites(sites));
}
