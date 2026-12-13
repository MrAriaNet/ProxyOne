using System.Text.RegularExpressions;
using ProxyOne.Core.Models;

namespace ProxyOne.Core.Proxy;

/// <summary>
/// A site entry such as "instagram.com" also covers every subdomain. When a host matches
/// both lists, the longer (more specific) entry wins; on a tie the blocked list wins.
/// </summary>
public static class GroupPolicyEngine
{
    public static bool IsHostAllowed(UserGroup? group, string host)
    {
        if (group is null)
        {
            return true;
        }

        var normalized = NormalizeHost(host);
        if (normalized.Length == 0)
        {
            return group.Policy == GroupSitePolicy.AllowAllExceptBlocked;
        }

        var allowed = BestMatch(ParseSites(group.AllowedSites), normalized);
        var blocked = BestMatch(ParseSites(group.BlockedSites), normalized);
        if (allowed < 0 && blocked < 0)
        {
            return group.Policy == GroupSitePolicy.AllowAllExceptBlocked;
        }

        return allowed > blocked;
    }

    public static string NormalizeHost(string value)
    {
        var text = value.Trim().ToLowerInvariant();
        var scheme = text.IndexOf("://", StringComparison.Ordinal);
        if (scheme >= 0)
        {
            text = text[(scheme + 3)..];
        }

        var end = text.IndexOfAny(['/', '?', '#']);
        if (end >= 0)
        {
            text = text[..end];
        }

        var at = text.LastIndexOf('@');
        if (at >= 0)
        {
            text = text[(at + 1)..];
        }

        if (text.StartsWith('['))
        {
            var close = text.IndexOf(']');
            return close > 0 ? text[1..close] : text.Trim('[', ']');
        }

        if (text.Count(c => c == ':') == 1)
        {
            text = text[..text.IndexOf(':')];
        }

        return text.TrimEnd('.');
    }

    public static List<string> ParseSites(string value) =>
        value.Split(['\r', '\n', ';', ',', ' ', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(NormalizeSite)
            .Where(s => s.Length > 0)
            .Distinct()
            .ToList();

    private static string NormalizeSite(string value)
    {
        var site = NormalizeHost(value);
        if (site.StartsWith("www.", StringComparison.Ordinal))
        {
            site = site[4..];
        }

        return site;
    }

    private static int BestMatch(List<string> sites, string host)
    {
        var best = -1;
        foreach (var site in sites)
        {
            if (Matches(host, site) && site.Length > best)
            {
                best = site.Length;
            }
        }

        return best;
    }

    private static bool Matches(string host, string site)
    {
        if (site == "*")
        {
            return true;
        }

        if (site.Contains('*') || site.Contains('?'))
        {
            var regex = "^" + Regex.Escape(site).Replace("\\*", ".*").Replace("\\?", ".") + "$";
            return Regex.IsMatch(host, regex, RegexOptions.IgnoreCase);
        }

        return host == site || host.EndsWith("." + site, StringComparison.Ordinal);
    }
}
