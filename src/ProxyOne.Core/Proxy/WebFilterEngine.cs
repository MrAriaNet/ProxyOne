using System.Text.RegularExpressions;
using ProxyOne.Core.Models;

namespace ProxyOne.Core.Proxy;

public static class WebFilterEngine
{
    public static bool IsHostAllowed(WebFilterRule? rule, string host)
    {
        if (rule is null || string.IsNullOrWhiteSpace(rule.Sites))
        {
            return true;
        }

        var patterns = SplitList(rule.Sites);
        var matched = patterns.Any(p => MatchWildcard(host, p) || MatchWildcard($"http://{host}", p) ||
                                        MatchWildcard($"https://{host}", p));
        return rule.SiteMode == SiteFilterMode.PermittedSites ? matched : !matched;
    }

    public static bool IsUrlAllowed(WebFilterRule? rule, string url)
    {
        if (rule is null)
        {
            return true;
        }

        if (!IsHostAllowed(rule, ExtractHost(url)))
        {
            return false;
        }

        var extensions = SplitList(rule.ForbiddenUrlExtensions);
        if (extensions.Count == 0)
        {
            return true;
        }

        var path = url;
        var q = path.IndexOf('?', StringComparison.Ordinal);
        if (q >= 0)
        {
            path = path[..q];
        }

        return !extensions.Any(ext =>
            path.EndsWith(ext.StartsWith('.') ? ext : "." + ext, StringComparison.OrdinalIgnoreCase));
    }

    public static bool IsContentAllowed(WebFilterRule? rule, string content)
    {
        if (rule is null || string.IsNullOrWhiteSpace(rule.ForbiddenContent))
        {
            return true;
        }

        var words = SplitList(rule.ForbiddenContent);
        return !words.Any(word => content.Contains(word, StringComparison.OrdinalIgnoreCase));
    }

    private static string ExtractHost(string url)
    {
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return uri.Host;
        }

        var slash = url.IndexOf('/');
        return slash >= 0 ? url[..slash] : url;
    }

    private static List<string> SplitList(string value) =>
        value.Split(new[] { ';', ',', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(x => x.Length > 0)
            .ToList();

    private static bool MatchWildcard(string input, string pattern)
    {
        var regex = "^" + Regex.Escape(pattern).Replace("\\*", ".*").Replace("\\?", ".") + "$";
        return Regex.IsMatch(input, regex, RegexOptions.IgnoreCase);
    }
}
