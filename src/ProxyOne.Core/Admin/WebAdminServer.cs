using System.Net;
using System.Text;
using ProxyOne.Core.Models;
using ProxyOne.Core.Proxy;
using ProxyOne.Core.Storage;

namespace ProxyOne.Core.Admin;

public sealed class WebAdminServer : IDisposable
{
    private readonly ProxyHost _host;
    private HttpListener? _listener;
    private CancellationTokenSource? _cts;

    public WebAdminServer(ProxyHost host)
    {
        _host = host;
    }

    public void Start()
    {
        var settings = _host.Settings;
        _listener = new HttpListener();
        _listener.Prefixes.Add($"http://+:{settings.AdminPort}/");
        try
        {
            _listener.Start();
        }
        catch
        {
            _listener.Prefixes.Clear();
            _listener.Prefixes.Add($"http://127.0.0.1:{settings.AdminPort}/");
            _listener.Start();
        }

        _cts = new CancellationTokenSource();
        _ = Task.Run(() => LoopAsync(_cts.Token));
    }

    private async Task LoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && _listener is not null)
        {
            HttpListenerContext context;
            try
            {
                context = await _listener.GetContextAsync().ConfigureAwait(false);
            }
            catch
            {
                break;
            }

            _ = Task.Run(() => HandleAsync(context), ct);
        }
    }

    private async Task HandleAsync(HttpListenerContext context)
    {
        try
        {
            if (!TryAuthenticate(context, out var isAdmin, out var userName))
            {
                context.Response.StatusCode = 401;
                context.Response.Headers["WWW-Authenticate"] = "Basic realm=\"ProxyOne Admin\"";
                await WriteAsync(context, "Authentication required").ConfigureAwait(false);
                return;
            }

            var path = context.Request.Url?.AbsolutePath ?? "/";
            if (context.Request.HttpMethod == "POST")
            {
                await HandlePostAsync(context, isAdmin, userName).ConfigureAwait(false);
                return;
            }

            if (path.Equals("/logout", StringComparison.OrdinalIgnoreCase))
            {
                context.Response.StatusCode = 401;
                context.Response.Headers["WWW-Authenticate"] = "Basic realm=\"ProxyOne Admin\"";
                await WriteAsync(context, "Logged out").ConfigureAwait(false);
                return;
            }

            var editId = 0;
            var editRaw = context.Request.QueryString["edit"];
            if (!string.IsNullOrWhiteSpace(editRaw))
            {
                int.TryParse(editRaw, out editId);
            }

            var html = isAdmin ? BuildAdminPage(editId) : BuildUserPage(userName);
            await WriteAsync(context, html, "text/html; charset=utf-8").ConfigureAwait(false);
        }
        catch
        {
            try { context.Response.Abort(); } catch { /* ignore */ }
        }
    }

    private async Task HandlePostAsync(HttpListenerContext context, bool isAdmin, string userName)
    {
        using var reader = new StreamReader(context.Request.InputStream, context.Request.ContentEncoding);
        var body = await reader.ReadToEndAsync().ConfigureAwait(false);
        var form = ParseForm(body, out var bulkIds);
        var action = form.GetValueOrDefault("action");

        if (!isAdmin)
        {
            if (action == "change-password")
            {
                var account = _host.Store.GetAccountByUserName(userName);
                if (account is not null)
                {
                    account.PasswordProtected = PasswordProtector.Protect(form.GetValueOrDefault("password") ?? string.Empty);
                    _host.Store.SaveAccount(account);
                }
            }

            context.Response.Redirect("/");
            context.Response.Close();
            return;
        }

        switch (action)
        {
            case "create":
            case "update":
            case "save":
                SaveFromForm(form);
                break;
            case "bulk-limits":
                ApplyBulkLimits(form, bulkIds);
                break;
            case "toggle":
                ToggleFromForm(form);
                break;
            case "delete":
                DeleteFromForm(form);
                break;
            case "disconnect":
            {
                var u = form.GetValueOrDefault("username") ?? string.Empty;
                var ip = form.GetValueOrDefault("ip") ?? string.Empty;
                _host.DisconnectSlot(u, ip);
                break;
            }
        }

        context.Response.Redirect("/");
        context.Response.Close();
    }

    private bool TryAuthenticate(HttpListenerContext context, out bool isAdmin, out string userName)
    {
        isAdmin = false;
        userName = string.Empty;
        var header = context.Request.Headers["Authorization"];
        if (string.IsNullOrWhiteSpace(header) || !header.StartsWith("Basic ", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string decoded;
        try
        {
            decoded = Encoding.UTF8.GetString(Convert.FromBase64String(header[6..].Trim()));
        }
        catch
        {
            return false;
        }

        var parts = decoded.Split(':', 2);
        var user = parts[0];
        var pass = parts.Length > 1 ? parts[1] : string.Empty;
        userName = user;

        if (string.Equals(user, "admin", StringComparison.OrdinalIgnoreCase))
        {
            var expected = PasswordProtector.Unprotect(_host.Settings.AdminPasswordProtected);
            if (expected.Length == 0)
            {
                expected = "admin";
            }

            if (pass == expected)
            {
                isAdmin = true;
                return true;
            }

            return false;
        }

        var account = _host.Store.GetAccountByUserName(user);
        if (account is null || !account.Enabled)
        {
            return false;
        }

        return PasswordProtector.Unprotect(account.PasswordProtected) == pass;
    }

    private void SaveFromForm(Dictionary<string, string> form)
    {
        var id = int.TryParse(form.GetValueOrDefault("id"), out var parsed) ? parsed : 0;
        var account = id > 0 ? _host.Store.GetAccountById(id) ?? new Account() : new Account();
        var previousName = account.UserName;
        var userName = (form.GetValueOrDefault("username") ?? string.Empty).Trim();
        if (userName.Length == 0)
        {
            if (account.Id == 0)
            {
                return;
            }
        }
        else
        {
            account.UserName = userName;
        }

        account.Enabled = IsOn(form, "enabled");
        var password = form.GetValueOrDefault("password");
        if (!string.IsNullOrEmpty(password))
        {
            account.PasswordProtected = PasswordProtector.Protect(password);
        }

        if (Enum.TryParse<AuthType>(form.GetValueOrDefault("authtype"), out var auth))
        {
            account.AuthType = auth;
        }
        else if (account.Id == 0)
        {
            account.AuthType = AuthType.UserPassword;
        }

        account.IpAddress = form.GetValueOrDefault("ip") ?? string.Empty;
        account.IpRangeStart = form.GetValueOrDefault("ipstart") ?? string.Empty;
        account.IpRangeEnd = form.GetValueOrDefault("ipend") ?? string.Empty;
        account.MacAddress = form.GetValueOrDefault("mac") ?? string.Empty;
        account.GroupName = form.GetValueOrDefault("group") ?? string.Empty;
        account.MaxConnections = int.TryParse(form.GetValueOrDefault("maxconn"), out var maxConn) ? maxConn : -1;
        account.MaxConcurrentClients = int.TryParse(form.GetValueOrDefault("maxclients"), out var maxClients) ? maxClients : 1;
        account.BandwidthBytesPerSecond = long.TryParse(form.GetValueOrDefault("bandwidth"), out var bandwidthKb)
            ? BandwidthRate.FromKilobytesPerSecond(bandwidthKb)
            : -1;
        if (long.TryParse(form.GetValueOrDefault("uploadmb"), out var uploadMb))
        {
            account.MaxUploadBytes = TrafficQuota.FromMegabytes(uploadMb);
        }

        if (long.TryParse(form.GetValueOrDefault("downloadmb"), out var downloadMb))
        {
            account.MaxDownloadBytes = TrafficQuota.FromMegabytes(downloadMb);
        }
        account.AllowedServices = ReadServices(form);
        account.WebFilterName = form.GetValueOrDefault("filter") ?? string.Empty;
        account.TimeScheduleName = form.GetValueOrDefault("schedule") ?? string.Empty;
        var autoDisable = form.GetValueOrDefault("autodisable");
        if (string.IsNullOrWhiteSpace(autoDisable))
        {
            account.AutoDisableAt = null;
        }
        else if (DateTime.TryParse(autoDisable, out var when))
        {
            account.AutoDisableAt = when;
        }

        _host.Store.SaveAccount(account);
        if (!string.Equals(previousName, account.UserName, StringComparison.OrdinalIgnoreCase))
        {
            _host.DisconnectUser(previousName);
        }

        if (!account.Enabled)
        {
            _host.DisconnectUser(account.UserName);
        }
    }

    private void ToggleFromForm(Dictionary<string, string> form)
    {
        if (!int.TryParse(form.GetValueOrDefault("id"), out var id))
        {
            return;
        }

        var account = _host.Store.GetAccountById(id);
        if (account is null)
        {
            return;
        }

        account.Enabled = !account.Enabled;
        _host.Store.SaveAccount(account);
        if (!account.Enabled)
        {
            _host.DisconnectUser(account.UserName);
        }
    }

    private void DeleteFromForm(Dictionary<string, string> form)
    {
        if (!int.TryParse(form.GetValueOrDefault("id"), out var id))
        {
            return;
        }

        var account = _host.Store.GetAccountById(id);
        if (account is null)
        {
            return;
        }

        _host.DisconnectUser(account.UserName);
        _host.Store.DeleteAccount(id);
    }

    private void ApplyBulkLimits(Dictionary<string, string> form, List<string> bulkIds)
    {
        var maxClients = -1;
        var maxConnections = -1;
        var bandwidthKb = -1L;
        var uploadMb = -1L;
        var downloadMb = -1L;
        var setClients = IsOn(form, "setclients") && int.TryParse(form.GetValueOrDefault("maxclients"), out maxClients);
        var setConnections = IsOn(form, "setconn") && int.TryParse(form.GetValueOrDefault("maxconn"), out maxConnections);
        var setBandwidth = IsOn(form, "setbandwidth") && long.TryParse(form.GetValueOrDefault("bandwidth"), out bandwidthKb);
        var setUpload = IsOn(form, "setupload") && long.TryParse(form.GetValueOrDefault("uploadmb"), out uploadMb);
        var setDownload = IsOn(form, "setdownload") && long.TryParse(form.GetValueOrDefault("downloadmb"), out downloadMb);
        if (!setClients && !setConnections && !setBandwidth && !setUpload && !setDownload)
        {
            return;
        }

        var patch = new AccountLimitPatch
        {
            SetMaxClients = setClients,
            MaxClients = maxClients,
            SetMaxConnections = setConnections,
            MaxConnections = maxConnections,
            SetBandwidth = setBandwidth,
            BandwidthKilobytesPerSecond = bandwidthKb,
            SetMaxUpload = setUpload,
            MaxUploadMegabytes = uploadMb,
            SetMaxDownload = setDownload,
            MaxDownloadMegabytes = downloadMb
        };

        var accounts = _host.Store.GetAccounts();
        var scope = form.GetValueOrDefault("scope") ?? "checked";
        var groupName = (form.GetValueOrDefault("group") ?? string.Empty).Trim();
        var selected = bulkIds.ToHashSet(StringComparer.Ordinal);
        IEnumerable<Account> targets = scope switch
        {
            "all" => accounts,
            "group" => accounts.Where(account =>
                string.Equals(account.GroupName.Trim(), groupName, StringComparison.OrdinalIgnoreCase)),
            _ => accounts.Where(account => selected.Contains(account.Id.ToString()))
        };

        foreach (var account in targets)
        {
            patch.ApplyTo(account);
            _host.Store.SaveAccount(account);
        }
    }

    private static bool IsOn(Dictionary<string, string> form, string key) =>
        form.TryGetValue(key, out var value) &&
        (value.Equals("on", StringComparison.OrdinalIgnoreCase) ||
         value.Equals("true", StringComparison.OrdinalIgnoreCase) ||
         value == "1");

    private static ProxyServices ReadServices(Dictionary<string, string> form)
    {
        var services = ProxyServices.None;
        if (IsOn(form, "svcHttp")) services |= ProxyServices.Http;
        if (IsOn(form, "svcSocks")) services |= ProxyServices.Socks;
        if (IsOn(form, "svcFtp")) services |= ProxyServices.Ftp;
        if (IsOn(form, "svcMail")) services |= ProxyServices.Mail;
        if (IsOn(form, "svcMap")) services |= ProxyServices.PortMap;
        return services;
    }

    private string BuildAdminPage(int editId)
    {
        var accounts = _host.Store.GetAccounts();
        var groups = _host.Store.GetUserGroups()
            .GroupBy(group => group.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);
        var slots = _host.Sessions.Snapshot;
        var editing = editId > 0 ? _host.Store.GetAccountById(editId) : null;
        var services = editing?.AllowedServices ?? ProxyServices.All;
        var sb = new StringBuilder();
        AppendDocumentStart(sb, "ProxyOne Admin");
        AppendHeader(
            sb,
            "Administration",
            _host.IsRunning
                ? "<span class=\"pill\">Running</span>"
                : "<span class=\"pill off\">Stopped</span>");

        sb.Append("<section class=\"stats\">");
        AppendStat(sb, "Accounts", accounts.Count.ToString());
        AppendStat(sb, "Active", accounts.Count(a => a.Enabled).ToString());
        AppendStat(sb, "Online", slots.Count.ToString());
        AppendStat(sb, "Connections", _host.Connections.Count.ToString());
        sb.Append("</section>");

        sb.Append("""
            <section class="card">
            <h2>Accounts</h2>
            <p class="sub">Check users to change their limits together, or edit one account. Bandwidth is the speed cap. Upload and download are traffic allowances in MB.</p>
            <script>function proxyoneToggleAll(source){document.querySelectorAll('#accounts input[name=ids]').forEach(function(el){el.checked=source.checked;});}function proxyoneBulk(scope){var form=document.getElementById('bulk-limits');var names=['setclients','setconn','setbandwidth','setupload','setdownload'];var any=names.some(function(name){var el=form.querySelector('input[name='+name+']');return el&&el.checked;});if(!any){alert('Check at least one limit to change.');return false;}if(scope==='checked'&&!document.querySelector('#accounts input[name=ids]:checked')){alert('Check at least one account, or apply to a group or to everyone.');return false;}if(scope==='group'&&!confirm('Apply the checked limits to every account in this group?'))return false;if(scope==='all'&&!confirm('Apply the checked limits to every account?'))return false;return true;}</script>
            <div class="table-wrap"><table id="accounts">
            <thead><tr><th class="pick"><input type="checkbox" aria-label="Select all" onclick="proxyoneToggleAll(this)"/></th><th>User</th><th>Status</th><th>Auth</th><th>Clients</th><th>Connections</th><th>Bandwidth</th><th>Upload</th><th>Download</th><th></th></tr></thead>
            <tbody>
            """);
        if (accounts.Count == 0)
        {
            sb.Append("<tr><td class=\"empty\" colspan=\"10\">No accounts yet.</td></tr>");
        }

        foreach (var account in accounts)
        {
            var status = account.Enabled
                ? "<span class=\"pill\">Active</span>"
                : "<span class=\"pill off\">Disabled</span>";
            var toggleLabel = account.Enabled ? "Disable" : "Enable";
            var toggleConfirm = account.Enabled
                ? "Disable this account and disconnect its sessions?"
                : "Enable this account?";
            sb.Append("<tr><td class=\"pick\"><input type=\"checkbox\" name=\"ids\" value=\"").Append(account.Id)
                .Append("\" form=\"bulk-limits\" aria-label=\"Select ").Append(Html(account.UserName)).Append("\"/></td><td><strong>")
                .Append(Html(account.UserName)).Append("</strong></td><td>")
                .Append(status)
                .Append("</td><td>").Append(Html(account.AuthType.ToString()))
                .Append("</td><td>").Append(account.MaxConcurrentClients)
                .Append("</td><td>").Append(account.MaxConnections)
                .Append("</td><td>").Append(Html(FormatSpeed(account.BandwidthBytesPerSecond)))
                .Append("</td><td>").Append(Html(FormatAllowance(account, groups, upload: true)))
                .Append("</td><td>").Append(Html(FormatAllowance(account, groups, upload: false)))
                .Append("</td><td><div class=\"row-actions\">")
                .Append("<a class=\"btn\" href=\"/?edit=").Append(account.Id).Append("#editor\">Edit</a>")
                .Append("<form method=\"post\" class=\"inline\" onsubmit=\"return confirm('").Append(toggleConfirm).Append("')\">")
                .Append("<input type=\"hidden\" name=\"action\" value=\"toggle\"/>")
                .Append("<input type=\"hidden\" name=\"id\" value=\"").Append(account.Id).Append("\"/>")
                .Append("<button type=\"submit\">").Append(toggleLabel).Append("</button></form>")
                .Append("<form method=\"post\" class=\"inline\" onsubmit=\"return confirm('Delete this account?')\">")
                .Append("<input type=\"hidden\" name=\"action\" value=\"delete\"/>")
                .Append("<input type=\"hidden\" name=\"id\" value=\"").Append(account.Id).Append("\"/>")
                .Append("<button class=\"danger\" type=\"submit\">Delete</button></form>")
                .Append("</div></td></tr>");
        }

        sb.Append("</tbody></table></div></section>");
        AppendBulkLimits(sb);
        AppendEditor(sb, editing, services);

        sb.Append("""
            <section class="card">
            <h2>Online users</h2>
            <p class="sub">Sessions currently holding a client slot.</p>
            <div class="table-wrap"><table>
            <thead><tr><th>User</th><th>IP</th><th>Connections</th><th></th></tr></thead><tbody>
            """);
        if (slots.Count == 0)
        {
            sb.Append("<tr><td class=\"empty\" colspan=\"4\">No one is online.</td></tr>");
        }

        foreach (var slot in slots)
        {
            sb.Append("<tr><td>").Append(Html(slot.UserName)).Append("</td><td>").Append(Html(slot.ClientIp))
                .Append("</td><td>").Append(slot.OpenConnections)
                .Append("</td><td><form method=\"post\" class=\"inline\"><input type=\"hidden\" name=\"action\" value=\"disconnect\"/>")
                .Append("<input type=\"hidden\" name=\"username\" value=\"").Append(Html(slot.UserName))
                .Append("\"/><input type=\"hidden\" name=\"ip\" value=\"").Append(Html(slot.ClientIp))
                .Append("\"/><button class=\"danger\" type=\"submit\">Disconnect</button></form></td></tr>");
        }

        sb.Append("</tbody></table></div></section></main></body></html>");
        return sb.ToString();
    }

    private void AppendEditor(StringBuilder sb, Account? editing, ProxyServices services)
    {
        var isEdit = editing is not null;
        sb.Append("<section class=\"card\" id=\"editor\"><h2>");
        sb.Append(isEdit ? "Edit account" : "New account");
        sb.Append("</h2><p class=\"sub\">");
        sb.Append(isEdit
            ? "Update this user. Leave the password blank to keep the current one. Bandwidth is kilobytes per second. Upload and download allowances are megabytes. -1 uses the group allowance, or unlimited when the group has none."
            : "Add a user. Bandwidth is kilobytes per second. Upload and download allowances are megabytes. Use -1 where a limit should be unlimited or inherited from the group.");
        sb.Append("</p><form method=\"post\">");
        sb.Append("<input type=\"hidden\" name=\"action\" value=\"save\"/>");
        sb.Append("<input type=\"hidden\" name=\"id\" value=\"").Append(editing?.Id ?? 0).Append("\"/>");
        sb.Append("<div class=\"fields\">");
        AppendTextField(sb, "Username", "username", editing?.UserName ?? string.Empty, required: true);
        AppendPasswordField(sb, isEdit);
        sb.Append("<label>Auth<select name=\"authtype\">");
        foreach (var name in Enum.GetNames<AuthType>())
        {
            var selected = string.Equals(name, (editing?.AuthType ?? AuthType.UserPassword).ToString(), StringComparison.Ordinal);
            sb.Append("<option");
            if (selected)
            {
                sb.Append(" selected");
            }

            sb.Append('>').Append(Html(name)).Append("</option>");
        }

        sb.Append("</select></label>");
        AppendTextField(sb, "IP address", "ip", editing?.IpAddress ?? string.Empty);
        AppendTextField(sb, "IP range start", "ipstart", editing?.IpRangeStart ?? string.Empty);
        AppendTextField(sb, "IP range end", "ipend", editing?.IpRangeEnd ?? string.Empty);
        AppendTextField(sb, "MAC address", "mac", editing?.MacAddress ?? string.Empty);
        AppendTextField(sb, "Group", "group", editing?.GroupName ?? string.Empty);
        AppendTextField(sb, "Max clients", "maxclients", (editing?.MaxConcurrentClients ?? 1).ToString());
        AppendTextField(sb, "Max connections", "maxconn", (editing?.MaxConnections ?? -1).ToString());
        AppendTextField(sb, "Bandwidth KB/s", "bandwidth", BandwidthRate.ToKilobytesPerSecond(editing?.BandwidthBytesPerSecond ?? -1).ToString());
        AppendTextField(sb, "Upload MB", "uploadmb", TrafficQuota.ToMegabytes(editing?.MaxUploadBytes ?? -1).ToString());
        AppendTextField(sb, "Download MB", "downloadmb", TrafficQuota.ToMegabytes(editing?.MaxDownloadBytes ?? -1).ToString());
        sb.Append("<label>Web filter<select name=\"filter\">");
        AppendNamedOptions(sb, _host.Store.GetWebFilters().Select(rule => rule.Name), editing?.WebFilterName ?? string.Empty);
        sb.Append("</select></label><label>Time schedule<select name=\"schedule\">");
        AppendNamedOptions(sb, _host.Store.GetTimeSchedules().Select(rule => rule.Name), editing?.TimeScheduleName ?? string.Empty);
        sb.Append("</select></label>");
        AppendTextField(sb, "Auto disable", "autodisable", editing?.AutoDisableAt?.ToString("yyyy-MM-ddTHH:mm") ?? string.Empty, inputType: "datetime-local");
        sb.Append("<div class=\"span checks\">");
        AppendCheck(sb, "enabled", "Account is active", editing is null || editing.Enabled);
        AppendCheck(sb, "svcHttp", "HTTP", (services & ProxyServices.Http) != 0);
        AppendCheck(sb, "svcSocks", "SOCKS", (services & ProxyServices.Socks) != 0);
        AppendCheck(sb, "svcFtp", "FTP", (services & ProxyServices.Ftp) != 0);
        AppendCheck(sb, "svcMail", "Mail", (services & ProxyServices.Mail) != 0);
        AppendCheck(sb, "svcMap", "Port map", (services & ProxyServices.PortMap) != 0);
        sb.Append("</div></div><div class=\"form-actions\"><button class=\"primary\" type=\"submit\">");
        sb.Append(isEdit ? "Save changes" : "Create account");
        sb.Append("</button>");
        if (isEdit)
        {
            sb.Append("<a class=\"btn\" href=\"/\">Cancel</a>");
        }

        sb.Append("</div></form></section>");
    }

    private void AppendBulkLimits(StringBuilder sb)
    {
        var groups = _host.Store.GetUserGroups().Select(group => group.Name)
            .Concat(_host.Store.GetAccounts().Select(account => account.GroupName))
            .Select(name => name.Trim())
            .Where(name => name.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        sb.Append("""
            <section class="card" id="bulk">
            <h2>Bulk limits</h2>
            <p class="sub">Check the accounts above, then set the limits to change. Speed is kilobytes per second. Upload and download are megabytes saved on each account. -1 is unlimited for speed, and inherits the group allowance for traffic. 0 blocks that direction. Only checked limits are changed.</p>
            <form id="bulk-limits" method="post">
            <input type="hidden" name="action" value="bulk-limits"/>
            <div class="limits">
            <div class="limit"><label class="check"><input type="checkbox" name="setclients" value="1"/>Apply</label>
            """);
        AppendTextField(sb, "Max clients", "maxclients", "-1");
        sb.Append("</div><div class=\"limit\"><label class=\"check\"><input type=\"checkbox\" name=\"setconn\" value=\"1\"/>Apply</label>");
        AppendTextField(sb, "Max connections", "maxconn", "-1");
        sb.Append("</div><div class=\"limit\"><label class=\"check\"><input type=\"checkbox\" name=\"setbandwidth\" value=\"1\"/>Apply</label>");
        AppendTextField(sb, "Bandwidth KB/s", "bandwidth", "-1");
        sb.Append("</div><div class=\"limit\"><label class=\"check\"><input type=\"checkbox\" name=\"setupload\" value=\"1\"/>Apply</label>");
        AppendTextField(sb, "Upload MB", "uploadmb", "-1");
        sb.Append("</div><div class=\"limit\"><label class=\"check\"><input type=\"checkbox\" name=\"setdownload\" value=\"1\"/>Apply</label>");
        AppendTextField(sb, "Download MB", "downloadmb", "-1");
        sb.Append("</div></div><label class=\"group-pick\">Group<select name=\"group\">");
        if (groups.Count == 0)
        {
            sb.Append("<option value=\"\">No groups</option>");
        }

        foreach (var name in groups)
        {
            sb.Append("<option>").Append(Html(name)).Append("</option>");
        }

        sb.Append("""
            </select></label>
            <div class="form-actions">
            <button class="primary" type="submit" name="scope" value="checked" onclick="return proxyoneBulk('checked')">Apply to checked</button>
            <button type="submit" name="scope" value="group" onclick="return proxyoneBulk('group')">Apply to group</button>
            <button type="submit" name="scope" value="all" onclick="return proxyoneBulk('all')">Apply to all</button>
            </div></form></section>
            """);
    }

    private string BuildUserPage(string userName)
    {
        var sb = new StringBuilder();
        AppendDocumentStart(sb, "ProxyOne");
        AppendHeader(sb, "Account", "<span class=\"pill\">Signed in</span>");
        sb.Append("<section class=\"card narrow\"><h2>Change password</h2><p class=\"sub\">Signed in as <strong>");
        sb.Append(Html(userName));
        sb.Append("""
            </strong></p>
            <form method="post">
            <input type="hidden" name="action" value="change-password"/>
            <div class="fields">
            <label>New password<input type="password" name="password" autocomplete="new-password" required/></label>
            </div>
            <div class="form-actions"><button class="primary" type="submit">Save password</button></div>
            </form></section></main></body></html>
            """);
        return sb.ToString();
    }

    private static void AppendDocumentStart(StringBuilder sb, string title)
    {
        sb.Append("<!DOCTYPE html><html lang=\"en\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width, initial-scale=1\"><title>");
        sb.Append(Html(title));
        sb.Append("</title><style>");
        sb.Append(SharedCss);
        sb.Append("</style></head><body>");
    }

    private static void AppendHeader(StringBuilder sb, string eyebrow, string statusHtml)
    {
        sb.Append("""
            <header class="top"><div class="brand"><span class="mark">P</span><div><strong>ProxyOne</strong><span>
            """);
        sb.Append(Html(eyebrow));
        sb.Append("</span></div></div><div class=\"top-meta\">");
        sb.Append(statusHtml);
        sb.Append("<a class=\"signout\" href=\"/logout\">Sign out</a></div></header><main class=\"wrap\">");
    }

    private static void AppendStat(StringBuilder sb, string caption, string value)
    {
        sb.Append("<article class=\"stat\"><span>").Append(Html(caption))
            .Append("</span><strong>").Append(Html(value)).Append("</strong></article>");
    }

    private static void AppendTextField(StringBuilder sb, string caption, string name, string value, bool required = false, string inputType = "text")
    {
        sb.Append("<label>").Append(Html(caption)).Append("<input name=\"").Append(Html(name))
            .Append("\" type=\"").Append(Html(inputType)).Append("\" value=\"").Append(Html(value)).Append('"');
        if (required)
        {
            sb.Append(" required");
        }

        sb.Append("/></label>");
    }

    private static void AppendPasswordField(StringBuilder sb, bool optional)
    {
        sb.Append("<label>Password<input name=\"password\" type=\"password\" autocomplete=\"new-password\"");
        if (!optional)
        {
            sb.Append(" placeholder=\"Set a password\"");
        }
        else
        {
            sb.Append(" placeholder=\"Unchanged if blank\"");
        }

        sb.Append("/></label>");
    }

    private static void AppendCheck(StringBuilder sb, string name, string caption, bool isChecked)
    {
        sb.Append("<label class=\"check\"><input type=\"checkbox\" name=\"").Append(Html(name)).Append("\" value=\"1\"");
        if (isChecked)
        {
            sb.Append(" checked");
        }

        sb.Append("/>").Append(Html(caption)).Append("</label>");
    }

    private static void AppendNamedOptions(StringBuilder sb, IEnumerable<string> names, string selected)
    {
        sb.Append("<option value=\"\">None</option>");
        var matched = string.IsNullOrWhiteSpace(selected);
        foreach (var name in names.Where(name => !string.IsNullOrWhiteSpace(name)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var isSelected = string.Equals(name, selected, StringComparison.OrdinalIgnoreCase);
            matched |= isSelected;
            sb.Append("<option");
            if (isSelected)
            {
                sb.Append(" selected");
            }

            sb.Append('>').Append(Html(name)).Append("</option>");
        }

        if (!matched)
        {
            sb.Append("<option selected>").Append(Html(selected)).Append("</option>");
        }
    }

    private const string SharedCss = """
        :root{--bg:#f4f1ea;--surface:#fffcf8;--ink:#1c1a17;--muted:#5c544a;--faint:#8a8072;--line:#e4ddd2;--line-strong:#d0c6b8;--accent:#1c4e4a;--accent-dark:#143a37;--good:#1e7a4e;--good-soft:#e4f3ea;--bad:#9e3b32;--bad-soft:#f8ece9;--shadow:0 1px 2px rgba(28,26,23,.04),0 12px 32px rgba(28,26,23,.06);--radius:14px}
        *{box-sizing:border-box} html,body{min-height:100%}
        body{margin:0;font-family:"Segoe UI","Helvetica Neue",sans-serif;color:var(--ink);background:radial-gradient(1100px 380px at 8% -12%,rgba(28,78,74,.10),transparent 58%),var(--bg)}
        .top{background:#141816;color:#f6f3ec;display:flex;justify-content:space-between;align-items:center;gap:16px;padding:18px 28px;border-bottom:3px solid var(--accent)}
        .brand{display:flex;align-items:center;gap:14px}
        .mark{width:36px;height:36px;border-radius:10px;background:var(--accent);display:grid;place-items:center;font-weight:700}
        .brand strong{display:block;font-size:18px;letter-spacing:-.02em}
        .brand span{display:block;margin-top:2px;color:#a8a094;font-size:12px}
        .top-meta{display:flex;align-items:center;gap:12px}
        .signout{color:#f6f3ec;text-decoration:none;font-size:13px;font-weight:650;border:1px solid rgba(246,243,236,.22);padding:8px 12px;border-radius:999px}
        .signout:hover{background:rgba(246,243,236,.08)}
        .wrap{max-width:1120px;margin:0 auto;padding:28px 24px 64px}
        .stats{display:grid;grid-template-columns:repeat(4,minmax(0,1fr));gap:14px;margin-bottom:18px}
        .stat{position:relative;overflow:hidden;background:var(--surface);border:1px solid var(--line);border-radius:var(--radius);box-shadow:var(--shadow);padding:16px 18px 14px}
        .stat::before{content:"";position:absolute;left:0;top:0;bottom:0;width:3px;background:var(--accent)}
        .stat span{display:block;color:var(--faint);font-size:11px;font-weight:700;letter-spacing:.08em;text-transform:uppercase}
        .stat strong{display:block;margin-top:8px;font-size:26px;letter-spacing:-.03em}
        .card{background:var(--surface);border:1px solid var(--line);border-radius:var(--radius);box-shadow:var(--shadow);padding:22px 22px 18px;margin-bottom:18px}
        .card.narrow{max-width:520px}
        .card h2{margin:0;font-size:18px;letter-spacing:-.02em}
        .sub{margin:4px 0 16px;color:var(--muted);font-size:13px}
        .table-wrap{overflow-x:auto}
        table{width:100%;border-collapse:collapse;min-width:680px}
        th,td{padding:12px 10px;text-align:left;border-bottom:1px solid var(--line);font-size:13.5px;vertical-align:middle}
        th{color:var(--faint);font-size:11px;letter-spacing:.07em;text-transform:uppercase;font-weight:700;background:#f7f4ee}
        tbody tr:last-child td{border-bottom:0}
        tbody tr:hover td{background:#faf7f2}
        .pill{display:inline-flex;align-items:center;padding:4px 10px;border-radius:999px;font-size:12px;font-weight:700;background:var(--good-soft);color:var(--good)}
        .pill.off{background:var(--bad-soft);color:var(--bad)}
        .row-actions{display:flex;flex-wrap:wrap;gap:6px;justify-content:flex-end}
        form.inline{display:inline}
        .btn,button{display:inline-flex;align-items:center;justify-content:center;padding:8px 12px;border-radius:9px;border:1px solid var(--line-strong);background:#fff;color:var(--ink);font:inherit;font-size:13px;font-weight:650;text-decoration:none;cursor:pointer}
        a.btn{display:inline-flex}
        .btn:hover,button:hover{border-color:var(--accent)}
        button.primary{background:var(--accent);border-color:var(--accent);color:#f7f4ee}
        button.primary:hover{background:var(--accent-dark);border-color:var(--accent-dark)}
        button.danger{background:#fff;border-color:#e7c8c4;color:var(--bad)}
        button.danger:hover{background:var(--bad-soft);border-color:#e7c8c4}
        .fields{display:grid;grid-template-columns:repeat(3,minmax(0,1fr));gap:14px 16px}
        label{display:flex;flex-direction:column;gap:6px;font-size:12px;font-weight:700;color:var(--muted);min-width:0}
        input,select{width:100%;padding:10px 12px;border-radius:9px;border:1px solid var(--line-strong);background:#fff;color:var(--ink);font:inherit;font-weight:500}
        input:focus,select:focus{outline:2px solid rgba(28,78,74,.28);border-color:var(--accent)}
        .span{grid-column:1 / -1}
        .checks{display:flex;flex-wrap:wrap;gap:10px 18px;align-items:center;padding-top:4px}
        .check{flex-direction:row;align-items:center;gap:8px;font-weight:650;color:var(--ink)}
        .check input{width:16px;height:16px}
        th.pick,td.pick{width:36px;padding-right:0}
        th.pick input,td.pick input{width:16px;height:16px}
        .limits{display:grid;grid-template-columns:repeat(auto-fit,minmax(200px,1fr));gap:14px}
        .limit{display:flex;flex-direction:column;gap:8px;padding:12px;border:1px solid var(--line);border-radius:12px;background:#fff}
        .group-pick{max-width:280px;margin-top:14px}
        .form-actions{display:flex;gap:8px;align-items:center;margin-top:18px}
        .empty{color:var(--faint);padding:8px}
        @media (max-width:900px){.stats{grid-template-columns:1fr 1fr}.fields,.limits{grid-template-columns:1fr}.top{padding:16px 18px}}
        """;

    private static Dictionary<string, string> ParseForm(string body, out List<string> bulkIds)
    {
        var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        bulkIds = new List<string>();
        foreach (var pair in body.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = pair.Split('=', 2);
            var key = Uri.UnescapeDataString(parts[0].Replace('+', ' '));
            var value = parts.Length > 1 ? Uri.UnescapeDataString(parts[1].Replace('+', ' ')) : string.Empty;
            if (key.Equals("ids", StringComparison.OrdinalIgnoreCase))
            {
                if (value.Length > 0)
                {
                    bulkIds.Add(value);
                }

                continue;
            }

            dict[key] = value;
        }

        return dict;
    }

    private static string Html(string value) => WebUtility.HtmlEncode(value);

    private static string FormatSpeed(long bytesPerSecond)
    {
        if (bytesPerSecond <= 0)
        {
            return "Unlimited";
        }

        return BandwidthRate.ToKilobytesPerSecond(bytesPerSecond) + " KB/s";
    }

    private static string FormatAllowance(Account account, Dictionary<string, UserGroup> groups, bool upload)
    {
        var groupLimit = -1L;
        if (!string.IsNullOrWhiteSpace(account.GroupName) &&
            groups.TryGetValue(account.GroupName, out var group))
        {
            groupLimit = upload ? group.MaxUploadBytes : group.MaxDownloadBytes;
        }

        return upload
            ? TrafficQuota.FormatAllowance(account.BytesUploaded, account.MaxUploadBytes, groupLimit)
            : TrafficQuota.FormatAllowance(account.BytesDownloaded, account.MaxDownloadBytes, groupLimit);
    }

    private static async Task WriteAsync(HttpListenerContext context, string text, string contentType = "text/plain; charset=utf-8")
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        context.Response.ContentType = contentType;
        context.Response.ContentLength64 = bytes.Length;
        await context.Response.OutputStream.WriteAsync(bytes).ConfigureAwait(false);
        context.Response.Close();
    }

    public void Dispose()
    {
        try { _cts?.Cancel(); } catch { /* ignore */ }
        try { _listener?.Stop(); } catch { /* ignore */ }
        try { _listener?.Close(); } catch { /* ignore */ }
    }
}
