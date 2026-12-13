namespace ProxyOne.Core.Storage;

public static class AppPaths
{
    public static string Root
    {
        get
        {
            var path = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                "ProxyOne");
            Directory.CreateDirectory(path);
            return path;
        }
    }

    public static string DatabasePath => Path.Combine(Root, "proxyone.db");
    public static string SettingsPath => Path.Combine(Root, "settings.json");
    public static string AccessLogPath => Path.Combine(Root, "access.log");
    public static string DefaultCachePath => Path.Combine(Root, "cache");
    public static string UserLogsRoot => Path.Combine(Root, "logs");

    public static string UserLogFolder(string userName)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var safe = new string(userName.Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim().TrimEnd('.');
        return Path.Combine(UserLogsRoot, safe.Length == 0 ? "_anonymous" : safe);
    }

    public static string UserLogPath(string userName, DateTime day) =>
        Path.Combine(UserLogFolder(userName), $"{day:yyyy-MM-dd}.log");
}
