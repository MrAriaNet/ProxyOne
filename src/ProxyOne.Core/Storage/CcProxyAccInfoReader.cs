using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using ProxyOne.Core.Models;

namespace ProxyOne.Core.Storage;

public static class CcProxyAccInfoReader
{
    private static readonly Regex UserSection = new(@"^User\d+$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static bool LooksLikeAccInfo(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var hasUserSection = false;
        var hasUserName = false;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim().TrimEnd('\r');
            if (line.Length >= 3 && line[0] == '[' && line[^1] == ']' && UserSection.IsMatch(line[1..^1]))
            {
                hasUserSection = true;
            }
            else if (line.StartsWith("UserName=", StringComparison.OrdinalIgnoreCase))
            {
                hasUserName = true;
            }

            if (hasUserSection && hasUserName)
            {
                return true;
            }
        }

        return false;
    }

    public static string DecodeBytes(byte[] bytes)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        }

        try
        {
            return Encoding.GetEncoding("utf-8", EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback)
                .GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return Encoding.GetEncoding(0).GetString(bytes);
        }
    }

    public static List<Account> Parse(string text)
    {
        var accounts = new List<Account>();
        foreach (var section in ParseSections(text))
        {
            if (!UserSection.IsMatch(section.Name))
            {
                continue;
            }

            var userName = Get(section, "UserName");
            if (string.IsNullOrWhiteSpace(userName))
            {
                continue;
            }

            accounts.Add(MapAccount(section, userName.Trim()));
        }

        return accounts;
    }

    /// <summary>
    /// CCProxy stores each password character as three digits: character = 999 - code.
    /// Plain text is left unchanged when the value is not a 3-digit digit string.
    /// </summary>
    public static string DecodePassword(string? encoded)
    {
        if (string.IsNullOrEmpty(encoded))
        {
            return string.Empty;
        }

        var value = encoded.Trim();
        if (value.Length < 3 || value.Length % 3 != 0 || !value.All(char.IsAsciiDigit))
        {
            return encoded;
        }

        var chars = new char[value.Length / 3];
        for (var i = 0; i < chars.Length; i++)
        {
            var code = int.Parse(value.AsSpan(i * 3, 3), NumberStyles.None, CultureInfo.InvariantCulture);
            chars[i] = (char)(999 - code);
        }

        return new string(chars);
    }

    public static IEnumerable<string> DistinctGroupNames(IEnumerable<Account> accounts)
    {
        return accounts
            .Select(a => a.GroupName)
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Distinct(StringComparer.OrdinalIgnoreCase);
    }

    private static Account MapAccount(IniSection section, string userName)
    {
        var enableIp = IsOn(section, "EnableIPAddress");
        var enableMac = IsOn(section, "EnableMACAddress");
        var enableUser = IsOn(section, "EnableUserPassword");
        var ipLow = NormalizeIp(Get(section, "IPAddressLow"), enableIp);
        var ipHigh = NormalizeIp(Get(section, "IPAddressHigh"), enableIp);
        var isRange = enableIp && ipLow.Length > 0 && ipHigh.Length > 0 &&
                      !string.Equals(ipLow, ipHigh, StringComparison.OrdinalIgnoreCase);

        var bandwidth1 = ParseLong(Get(section, "BandWidth"), -1);
        var bandwidth2 = ParseLong(Get(section, "BandWidth2"), bandwidth1);

        var account = new Account
        {
            Enabled = !IsOff(section, "Enable"),
            UserName = userName,
            PasswordProtected = PasswordProtector.Protect(DecodePassword(Get(section, "Password"))),
            AuthType = MapAuth(enableUser, enableIp, enableMac, isRange),
            IpAddress = isRange ? string.Empty : ipLow,
            IpRangeStart = isRange ? ipLow : string.Empty,
            IpRangeEnd = isRange ? ipHigh : string.Empty,
            MacAddress = enableMac ? Get(section, "MACAddress").Trim() : string.Empty,
            IsGroup = IsOn(section, "IsGroup"),
            GroupName = Get(section, "BelongsGroupName").Trim(),
            MaxConnections = ParseInt(Get(section, "MaxConn"), -1),
            MaxConcurrentClients = -1,
            BandwidthBytesPerSecond = CombineBandwidth(bandwidth1, bandwidth2),
            AllowedServices = MapServices(ParseInt(Get(section, "ServiceMask"), 254)),
            AutoDisableAt = MapExpiry(section)
        };

        return account;
    }

    private static AuthType MapAuth(bool user, bool ip, bool mac, bool isRange)
    {
        if (user && ip && !mac)
        {
            return isRange ? AuthType.IpRange : AuthType.IpAndUserPassword;
        }

        if (user && mac && !ip)
        {
            return AuthType.MacAndUserPassword;
        }

        if (user && ip && mac)
        {
            return isRange ? AuthType.IpRange : AuthType.IpAndUserPassword;
        }

        if (user)
        {
            return AuthType.UserPassword;
        }

        if (ip && mac)
        {
            return AuthType.IpAndMac;
        }

        if (mac)
        {
            return AuthType.MacAddress;
        }

        if (ip)
        {
            return isRange ? AuthType.IpRange : AuthType.IpAddress;
        }

        return AuthType.UserPassword;
    }

    private static ProxyServices MapServices(int mask)
    {
        if (mask is 254 or 255 or -1)
        {
            return ProxyServices.All;
        }

        var services = ProxyServices.None;
        if ((mask & 2) != 0 || (mask & 4) != 0)
        {
            services |= ProxyServices.Http;
        }

        if ((mask & 8) != 0)
        {
            services |= ProxyServices.Ftp;
        }

        if ((mask & 32) != 0)
        {
            services |= ProxyServices.Socks;
        }

        return services == ProxyServices.None ? ProxyServices.All : services;
    }

    private static long CombineBandwidth(long first, long second)
    {
        var positives = new[] { first, second }.Where(v => v > 0).ToArray();
        return positives.Length == 0 ? -1 : positives.Min();
    }

    private static DateTime? MapExpiry(IniSection section)
    {
        if (!IsOn(section, "AutoDisable"))
        {
            return null;
        }

        var raw = Get(section, "DisableDateTime");
        if (DateTime.TryParseExact(raw, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var exact))
        {
            return exact;
        }

        return DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
            ? parsed
            : null;
    }

    private static string NormalizeIp(string raw, bool enabled)
    {
        var value = raw.Trim();
        if (!enabled || value.Length == 0)
        {
            return string.Empty;
        }

        if (value is "255.255.255.255" or "0.0.0.0")
        {
            return string.Empty;
        }

        return IPAddress.TryParse(value, out _) ? value : string.Empty;
    }

    private static bool IsOn(IniSection section, string key) => ParseInt(Get(section, key), 0) != 0;

    private static bool IsOff(IniSection section, string key)
    {
        var raw = Get(section, key);
        return raw.Length > 0 && ParseInt(raw, 1) == 0;
    }

    private static int ParseInt(string raw, int fallback) =>
        int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : fallback;

    private static long ParseLong(string raw, long fallback) =>
        long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : fallback;

    private static string Get(IniSection section, string key) =>
        section.Values.TryGetValue(key, out var value) ? value : string.Empty;

    private static List<IniSection> ParseSections(string text)
    {
        var sections = new List<IniSection>();
        IniSection? current = null;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim().TrimEnd('\r');
            if (line.Length == 0 || line.StartsWith(';') || line.StartsWith('#'))
            {
                continue;
            }

            if (line.Length >= 2 && line[0] == '[' && line[^1] == ']')
            {
                current = new IniSection(line[1..^1].Trim());
                sections.Add(current);
                continue;
            }

            if (current is null)
            {
                continue;
            }

            var eq = line.IndexOf('=');
            if (eq <= 0)
            {
                continue;
            }

            current.Values[line[..eq].Trim()] = line[(eq + 1)..];
        }

        return sections;
    }

    private sealed class IniSection
    {
        public IniSection(string name) => Name = name;

        public string Name { get; }
        public Dictionary<string, string> Values { get; } = new(StringComparer.OrdinalIgnoreCase);
    }
}
