using ProxyOne.Core.Storage;

namespace ProxyOne.Core.Proxy;

public sealed class AccessLog
{
    private readonly object _sync = new();
    private bool _enabled = true;

    public void SetEnabled(bool enabled) => _enabled = enabled;

    public void Write(string message)
    {
        if (!_enabled)
        {
            return;
        }

        var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {message}";
        lock (_sync)
        {
            File.AppendAllText(AppPaths.AccessLogPath, line + Environment.NewLine);
        }
    }

    public void WriteUser(string userName, string message)
    {
        if (!_enabled)
        {
            return;
        }

        var now = DateTime.Now;
        var path = AppPaths.UserLogPath(userName, now);
        var line = $"{now:yyyy-MM-dd HH:mm:ss}  {message}";
        lock (_sync)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.AppendAllText(path, line + Environment.NewLine);
            }
            catch (IOException)
            {
                // A log viewer holding the file must not break proxying.
            }
        }
    }
}
