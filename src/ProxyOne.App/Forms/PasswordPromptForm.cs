using ProxyOne.App.Ui;

namespace ProxyOne.App.Forms;

public sealed class PasswordPromptForm : Form
{
    private readonly PasswordEntry _password = new();

    public string Password => _password.Value;

    public PasswordPromptForm(string title, string prompt)
    {
        UiTheme.ApplyForm(this);
        Text = title;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ClientSize = new Size(420, 168);
        UiLayout.KeepOnScreen(this, new Size(380, 168));

        var label = new Label
        {
            Text = prompt,
            AutoSize = true,
            Font = UiTheme.BodyFont,
            ForeColor = UiTheme.TextSecondary,
            Location = new Point(20, 18)
        };
        _password.Location = new Point(20, 44);
        _password.Width = 380;
        _password.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top;

        var cancel = new Button { Text = "Cancel", Size = new Size(96, 34) };
        var ok = new Button { Text = "OK", Size = new Size(96, 34) };
        UiTheme.StylePrimaryButton(ok);
        UiTheme.StyleSecondaryButton(cancel);
        AcceptButton = ok;
        CancelButton = cancel;
        ok.DialogResult = DialogResult.OK;
        cancel.DialogResult = DialogResult.Cancel;

        void PlaceButtons()
        {
            _password.Width = Math.Max(200, ClientSize.Width - 40);
            ok.Location = new Point(ClientSize.Width - ok.Width - 20, 44 + _password.Height + 16);
            cancel.Location = new Point(ok.Left - cancel.Width - 8, ok.Top);
        }

        Resize += (_, _) => PlaceButtons();
        PlaceButtons();

        Controls.Add(label);
        Controls.Add(_password);
        Controls.Add(ok);
        Controls.Add(cancel);
        Shown += (_, _) => _password.Focus();
    }
}
