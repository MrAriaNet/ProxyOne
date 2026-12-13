using ProxyOne.Core.Proxy;
using ProxyOne.Core.Storage;
using ProxyOne.App.Forms;

namespace ProxyOne.App;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();
        Application.SetHighDpiMode(HighDpiMode.SystemAware);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        var host = new ProxyHost();
        var settings = host.Settings;
        if (settings.RequirePasswordOnStartup)
        {
            var expected = PasswordProtector.Unprotect(settings.StartupPasswordProtected);
            using var dlg = new PasswordPromptForm("ProxyOne Startup", "Enter startup password:");
            if (dlg.ShowDialog() != DialogResult.OK || dlg.Password != expected)
            {
                MessageBox.Show("Invalid startup password.", "ProxyOne", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
        }

        Application.Run(new MainForm(host));
    }
}
