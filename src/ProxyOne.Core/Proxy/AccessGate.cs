using System.Net;
using ProxyOne.Core.Models;
using ProxyOne.Core.Networking;
using ProxyOne.Core.Storage;

namespace ProxyOne.Core.Proxy;

public sealed class AccessContext
{
    public Account? Account { get; init; }
    public string UserName { get; init; } = string.Empty;
    public string ClientIp { get; init; } = string.Empty;
    public AccessDecision Decision { get; init; }
    public string Reason { get; init; } = string.Empty;
    public bool UsesClientSlot { get; init; }
    public WebFilterRule? WebFilter { get; init; }
    public UserGroup? Group { get; init; }
    public BandwidthLimiter? BandwidthLimiter { get; init; }
    public TrafficBudget? TrafficBudget { get; init; }

    public void AddUpload(LiveConnection live, long bytes)
    {
        if (bytes <= 0)
        {
            return;
        }

        live.BytesUp += bytes;
        TrafficBudget?.Charge(download: false, bytes, live);
    }

    public void AddDownload(LiveConnection live, long bytes)
    {
        if (bytes <= 0)
        {
            return;
        }

        live.BytesDown += bytes;
        TrafficBudget?.Charge(download: true, bytes, live);
    }

    public bool IsHostAllowed(string host, out string reason)
    {
        if (WebFilter is not null && !WebFilterEngine.IsHostAllowed(WebFilter, host))
        {
            reason = $"web filter '{WebFilter.Name}'";
            return false;
        }

        if (!GroupPolicyEngine.IsHostAllowed(Group, host))
        {
            reason = $"group '{Group!.Name}'";
            return false;
        }

        reason = string.Empty;
        return true;
    }
}

public sealed class AccessGate
{
    private readonly DataStore _store;
    private readonly ClientSessionManager _sessions;
    private readonly ConnectionTracker _connections;
    private readonly AccessLog _log;
    private readonly TrafficLedger _ledger = new();
    private AppSettings _settings;

    public AccessGate(
        DataStore store,
        ClientSessionManager sessions,
        ConnectionTracker connections,
        AccessLog log,
        AppSettings settings)
    {
        _store = store;
        _sessions = sessions;
        _connections = connections;
        _log = log;
        _settings = settings;
    }

    public void UpdateSettings(AppSettings settings) => _settings = settings;

    public AccessContext Authorize(
        IPAddress clientIp,
        ProxyServices service,
        string? userName,
        string? password,
        bool authProvided)
    {
        var ipText = clientIp.MapToIPv4().ToString();
        var accounts = _store.GetAccounts().Where(a => !a.IsGroup).ToList();
        DisableExpired(accounts);

        if (_settings.PermitMode == PermitMode.PermitAll && !authProvided &&
            accounts.All(a => a.AuthType is AuthType.IpAddress or AuthType.IpRange or AuthType.MacAddress or AuthType.IpAndMac))
        {
            // Open mode with no password requirement.
            if (accounts.Count == 0)
            {
                return AllowAnonymous(ipText, service);
            }
        }

        Account? matched = null;
        if (!string.IsNullOrWhiteSpace(userName))
        {
            matched = accounts.FirstOrDefault(a =>
                string.Equals(a.UserName, userName, StringComparison.OrdinalIgnoreCase));
        }

        matched ??= FindByNetworkIdentity(accounts, clientIp, ipText);

        if (_settings.PermitMode == PermitMode.PermitOnly)
        {
            if (matched is null)
            {
                if (RequiresPassword(accounts) && !authProvided)
                {
                    return NeedAuth(ipText);
                }

                _log.Write($"denied ip={ipText} reason=no-account");
                return Deny(ipText, AccessDecision.Deny, "Access denied");
            }
        }
        else if (matched is null)
        {
            return AllowAnonymous(ipText, service);
        }

        if (!matched.Enabled)
        {
            return Deny(ipText, AccessDecision.Disabled, "Account disabled", matched);
        }

        if (!ValidateIdentity(matched, clientIp, ipText, userName, password, authProvided, out var decision, out var reason))
        {
            if (decision == AccessDecision.NeedAuth)
            {
                return NeedAuth(ipText, matched);
            }

            _log.Write($"denied user={matched.UserName} ip={ipText} reason={reason}");
            return Deny(ipText, decision, reason, matched);
        }

        if ((matched.AllowedServices & service) == 0)
        {
            return Deny(ipText, AccessDecision.Deny, "Service not allowed", matched);
        }

        var schedule = GetSchedule(matched.TimeScheduleName);
        if (!TimeScheduleEngine.IsAllowed(schedule, DateTime.Now))
        {
            _log.Write($"schedule-blocked user={matched.UserName} ip={ipText}");
            return Deny(ipText, AccessDecision.ScheduleBlocked, "Outside allowed time", matched);
        }

        if (matched.MaxConnections >= 0 &&
            _connections.CountForAccount(matched.UserName) >= matched.MaxConnections)
        {
            return Deny(ipText, AccessDecision.ConnectionLimit, "Connection limit reached", matched);
        }

        var group = GetGroup(matched.GroupName);
        var maxUpload = TrafficQuota.Effective(matched.MaxUploadBytes, group?.MaxUploadBytes ?? -1);
        var maxDownload = TrafficQuota.Effective(matched.MaxDownloadBytes, group?.MaxDownloadBytes ?? -1);
        if (matched.Id > 0)
        {
            _ledger.Seed(matched.Id, matched.BytesUploaded, matched.BytesDownloaded);
            var used = _ledger.Read(matched.Id);
            if (TrafficQuota.IsExhausted(used.Upload, maxUpload))
            {
                _log.Write($"quota-blocked user={matched.UserName} ip={ipText} direction=upload");
                return Deny(ipText, AccessDecision.QuotaExceeded, "Upload allowance reached", matched);
            }

            if (TrafficQuota.IsExhausted(used.Download, maxDownload))
            {
                _log.Write($"quota-blocked user={matched.UserName} ip={ipText} direction=download");
                return Deny(ipText, AccessDecision.QuotaExceeded, "Download allowance reached", matched);
            }
        }

        var usesSlot = UsesPasswordAuth(matched.AuthType);
        if (usesSlot)
        {
            if (!_sessions.TryAcquire(matched.UserName, ipText, matched.MaxConcurrentClients, out var busyReason))
            {
                _log.Write($"rejected-busy user={matched.UserName} ip={ipText}");
                return Deny(ipText, AccessDecision.Busy, busyReason, matched);
            }
        }

        var filter = GetFilter(matched.WebFilterName);
        BandwidthLimiter? limiter = null;
        if (matched.BandwidthBytesPerSecond > 0)
        {
            limiter = new BandwidthLimiter(matched.BandwidthBytesPerSecond, _settings.BandwidthDirection);
        }

        TrafficBudget? budget = matched.Id > 0
            ? new TrafficBudget(_ledger, matched.Id, maxUpload, maxDownload)
            : null;

        return new AccessContext
        {
            Account = matched,
            UserName = matched.UserName,
            ClientIp = ipText,
            Decision = AccessDecision.Allow,
            UsesClientSlot = usesSlot,
            WebFilter = filter,
            Group = group,
            BandwidthLimiter = limiter,
            TrafficBudget = budget
        };
    }

    public void Release(AccessContext context)
    {
        if (context.UsesClientSlot && !string.IsNullOrEmpty(context.UserName))
        {
            _sessions.Release(context.UserName, context.ClientIp);
        }
    }

    private AccessContext AllowAnonymous(string ipText, ProxyServices service)
    {
        _ = service;
        return new AccessContext
        {
            UserName = string.Empty,
            ClientIp = ipText,
            Decision = AccessDecision.Allow
        };
    }

    private static AccessContext NeedAuth(string ipText, Account? account = null) => new()
    {
        Account = account,
        UserName = account?.UserName ?? string.Empty,
        ClientIp = ipText,
        Decision = AccessDecision.NeedAuth,
        Reason = "Authentication required"
    };

    private static AccessContext Deny(string ipText, AccessDecision decision, string reason, Account? account = null) => new()
    {
        Account = account,
        UserName = account?.UserName ?? string.Empty,
        ClientIp = ipText,
        Decision = decision,
        Reason = reason
    };

    private void DisableExpired(List<Account> accounts)
    {
        var now = DateTime.Now;
        foreach (var account in accounts.Where(a => a.Enabled && a.AutoDisableAt.HasValue && a.AutoDisableAt <= now))
        {
            account.Enabled = false;
            _store.SaveAccount(account);
        }
    }

    private Account? FindByNetworkIdentity(List<Account> accounts, IPAddress clientIp, string ipText)
    {
        foreach (var account in accounts)
        {
            if (account.AuthType is AuthType.UserPassword)
            {
                continue;
            }

            if (IpMatches(account, clientIp, ipText) || MacMatches(account, clientIp))
            {
                return account;
            }
        }

        return null;
    }

    private bool ValidateIdentity(
        Account account,
        IPAddress clientIp,
        string ipText,
        string? userName,
        string? password,
        bool authProvided,
        out AccessDecision decision,
        out string reason)
    {
        decision = AccessDecision.Deny;
        reason = "Access denied";
        var needUser = UsesPasswordAuth(account.AuthType);
        if (needUser)
        {
            if (!authProvided)
            {
                decision = AccessDecision.NeedAuth;
                reason = "Authentication required";
                return false;
            }

            if (!string.Equals(account.UserName, userName, StringComparison.OrdinalIgnoreCase) ||
                PasswordProtector.Unprotect(account.PasswordProtected) != (password ?? string.Empty))
            {
                reason = "Invalid username or password";
                return false;
            }
        }

        switch (account.AuthType)
        {
            case AuthType.IpAddress:
            case AuthType.IpAndUserPassword:
                if (!IpExact(account, ipText))
                {
                    reason = "IP not allowed";
                    return false;
                }

                break;
            case AuthType.IpRange:
                if (!IpInRange(account, clientIp))
                {
                    reason = "IP not in range";
                    return false;
                }

                break;
            case AuthType.MacAddress:
            case AuthType.MacAndUserPassword:
                if (!MacMatches(account, clientIp))
                {
                    reason = "MAC not allowed";
                    return false;
                }

                break;
            case AuthType.IpAndMac:
                if (!IpExact(account, ipText) || !MacMatches(account, clientIp))
                {
                    reason = "IP/MAC not allowed";
                    return false;
                }

                break;
            case AuthType.UserPassword:
                break;
        }

        decision = AccessDecision.Allow;
        reason = string.Empty;
        return true;
    }

    private static bool UsesPasswordAuth(AuthType type) =>
        type is AuthType.UserPassword or AuthType.IpAndUserPassword or AuthType.MacAndUserPassword;

    private bool RequiresPassword(List<Account> accounts) =>
        accounts.Any(a => UsesPasswordAuth(a.AuthType));

    private static bool IpMatches(Account account, IPAddress clientIp, string ipText) =>
        account.AuthType switch
        {
            AuthType.IpAddress or AuthType.IpAndUserPassword or AuthType.IpAndMac => IpExact(account, ipText),
            AuthType.IpRange => IpInRange(account, clientIp),
            _ => false
        };

    private static bool IpExact(Account account, string ipText) =>
        !string.IsNullOrWhiteSpace(account.IpAddress) &&
        string.Equals(account.IpAddress, ipText, StringComparison.OrdinalIgnoreCase);

    private static bool IpInRange(Account account, IPAddress clientIp)
    {
        if (!IPAddress.TryParse(account.IpRangeStart, out var start) ||
            !IPAddress.TryParse(account.IpRangeEnd, out var end))
        {
            return false;
        }

        var value = ToUInt(clientIp);
        return value >= ToUInt(start) && value <= ToUInt(end);
    }

    private static uint ToUInt(IPAddress address)
    {
        var bytes = address.MapToIPv4().GetAddressBytes();
        if (BitConverter.IsLittleEndian)
        {
            Array.Reverse(bytes);
        }

        return BitConverter.ToUInt32(bytes, 0);
    }

    private static bool MacMatches(Account account, IPAddress clientIp)
    {
        if (string.IsNullOrWhiteSpace(account.MacAddress))
        {
            return false;
        }

        var mac = ArpTable.GetMacForIp(clientIp);
        if (mac is null)
        {
            return false;
        }

        return NormalizeMac(mac) == NormalizeMac(account.MacAddress);
    }

    private static string NormalizeMac(string mac) =>
        new string(mac.Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant).ToArray());

    private WebFilterRule? GetFilter(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        return _store.GetWebFilters()
            .FirstOrDefault(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase));
    }

    private UserGroup? GetGroup(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        return _store.GetUserGroups()
            .FirstOrDefault(g => string.Equals(g.Name, name, StringComparison.OrdinalIgnoreCase));
    }

    private TimeScheduleRule? GetSchedule(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        return _store.GetTimeSchedules()
            .FirstOrDefault(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));
    }
}
