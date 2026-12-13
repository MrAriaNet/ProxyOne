using ProxyOne.App.Ui;
using ProxyOne.Core.Models;
using ProxyOne.Core.Proxy;

namespace ProxyOne.App.Forms;

public sealed class WebFilterForm : Form
{
    private readonly ProxyHost _host;
    private readonly ListBox _list = new() { Dock = DockStyle.Left, Width = 180 };
    private readonly TextBox _name = new() { Width = 320 };
    private readonly ComboBox _mode = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 320 };
    private readonly TextBox _sites = new() { Width = 320, Height = 84, Multiline = true, ScrollBars = ScrollBars.Vertical };
    private readonly TextBox _extensions = new() { Width = 320 };
    private readonly TextBox _content = new() { Width = 320, Height = 72, Multiline = true, ScrollBars = ScrollBars.Vertical };
    private WebFilterRule? _current;

    public WebFilterForm(ProxyHost host)
    {
        _host = host;
        UiTheme.ApplyForm(this);
        Text = "Web Filter";
        FormBorderStyle = FormBorderStyle.Sizable;
        MaximizeBox = true;
        MinimizeBox = false;
        ClientSize = new Size(780, 480);
        UiLayout.KeepOnScreen(this, new Size(680, 420));
        _mode.Items.AddRange(["ForbiddenSites", "PermittedSites"]);
        _list.BackColor = UiTheme.Surface;
        _list.BorderStyle = BorderStyle.FixedSingle;
        _list.IntegralHeight = false;
        _sites.MinimumSize = new Size(160, 84);
        _content.MinimumSize = new Size(160, 72);
        UiTheme.StyleTextBox(_name);
        UiTheme.StyleTextBox(_sites);
        UiTheme.StyleTextBox(_extensions);
        UiTheme.StyleTextBox(_content);

        var editor = UiLayout.FieldGrid(160, UiTheme.AppBg);
        var row = 0;
        UiLayout.AddField(editor, ref row, "Name", _name);
        UiLayout.AddField(editor, ref row, "Site mode", _mode);
        UiLayout.AddField(editor, ref row, "Sites (; separated)", _sites, lockHeight: true);
        UiLayout.AddField(editor, ref row, "Forbidden extensions", _extensions);
        UiLayout.AddField(editor, ref row, "Forbidden content", _content, lockHeight: true);
        var body = UiLayout.HostFieldGrid(editor);

        var bottom = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            Height = 64,
            Padding = new Padding(12),
            BackColor = UiTheme.Surface
        };
        bottom.Controls.Add(Btn("New", NewRule, primary: true));
        bottom.Controls.Add(Btn("Save", SaveRule));
        bottom.Controls.Add(Btn("Delete", DeleteRule));
        bottom.Controls.Add(Btn("Close", (_, _) => Close()));

        Controls.Add(body);
        Controls.Add(RuleList(_list));
        Controls.Add(bottom);
        _list.SelectedIndexChanged += (_, _) => LoadSelected();
        Reload();
    }

    internal static Panel RuleList(ListBox list)
    {
        var side = new Panel
        {
            Dock = DockStyle.Left,
            Width = 196,
            BackColor = UiTheme.AppBg,
            Padding = new Padding(12, 12, 8, 12)
        };
        var title = new Label
        {
            Text = "Rules",
            Dock = DockStyle.Top,
            Height = 28,
            Font = UiTheme.BodyBoldFont,
            ForeColor = UiTheme.TextSecondary,
            Padding = new Padding(2, 4, 0, 0)
        };
        list.Dock = DockStyle.Fill;
        side.Controls.Add(list);
        side.Controls.Add(title);
        return side;
    }

    private static Button Btn(string text, EventHandler handler, bool primary = false)
    {
        var b = new Button { Text = text, AutoSize = true, Margin = new Padding(0, 0, 8, 0), MinimumSize = new Size(88, 36) };
        if (primary) UiTheme.StylePrimaryButton(b); else UiTheme.StyleSecondaryButton(b);
        b.Click += handler;
        return b;
    }

    private void Reload()
    {
        _list.Items.Clear();
        foreach (var rule in _host.Store.GetWebFilters())
        {
            _list.Items.Add(rule);
        }

        _list.DisplayMember = "Name";
    }

    private void LoadSelected()
    {
        _current = _list.SelectedItem as WebFilterRule;
        if (_current is null)
        {
            return;
        }

        _name.Text = _current.Name;
        UiLayout.SelectOrFirst(_mode, _current.SiteMode.ToString());
        _sites.Text = _current.Sites;
        _extensions.Text = _current.ForbiddenUrlExtensions;
        _content.Text = _current.ForbiddenContent;
    }

    private void NewRule(object? sender, EventArgs e)
    {
        _current = new WebFilterRule { Name = "New Filter", SiteMode = SiteFilterMode.ForbiddenSites };
        _name.Text = _current.Name;
        _mode.SelectedItem = "ForbiddenSites";
        _sites.Text = string.Empty;
        _extensions.Text = string.Empty;
        _content.Text = string.Empty;
    }

    private void SaveRule(object? sender, EventArgs e)
    {
        _current ??= new WebFilterRule();
        if (string.IsNullOrWhiteSpace(_name.Text))
        {
            MessageBox.Show(this, "Name is required.", "ProxyOne", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        _current.Name = _name.Text.Trim();
        _current.SiteMode = Enum.Parse<SiteFilterMode>(_mode.SelectedItem?.ToString() ?? "ForbiddenSites");
        _current.Sites = _sites.Text.Trim();
        _current.ForbiddenUrlExtensions = _extensions.Text.Trim();
        _current.ForbiddenContent = _content.Text.Trim();
        _host.Store.SaveWebFilter(_current);
        Reload();
    }

    private void DeleteRule(object? sender, EventArgs e)
    {
        if (_current is null || _current.Id == 0)
        {
            return;
        }

        _host.Store.DeleteWebFilter(_current.Id);
        _current = null;
        Reload();
    }
}
