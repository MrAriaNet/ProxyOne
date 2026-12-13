using System.Security.Cryptography;
using System.Text;
using ProxyOne.Core.Models;

namespace ProxyOne.Core.Proxy;

public sealed class HttpCache
{
    private AppSettings _settings;

    public HttpCache(AppSettings settings)
    {
        _settings = settings;
    }

    public void UpdateSettings(AppSettings settings) => _settings = settings;

    public bool TryGet(string url, out byte[]? headersAndBody)
    {
        headersAndBody = null;
        if (!_settings.CacheEnabled)
        {
            return false;
        }

        var path = GetPath(url);
        if (!File.Exists(path))
        {
            return false;
        }

        var info = new FileInfo(path);
        if (info.LastWriteTimeUtc.AddMinutes(_settings.CacheTtlMinutes) < DateTime.UtcNow)
        {
            try { File.Delete(path); } catch { /* ignore */ }
            return false;
        }

        headersAndBody = File.ReadAllBytes(path);
        return true;
    }

    public void Put(string url, byte[] headersAndBody)
    {
        if (!_settings.CacheEnabled || headersAndBody.Length == 0)
        {
            return;
        }

        Directory.CreateDirectory(_settings.CachePath);
        EnforceSizeLimit(headersAndBody.Length);
        File.WriteAllBytes(GetPath(url), headersAndBody);
    }

    public void Clear()
    {
        if (Directory.Exists(_settings.CachePath))
        {
            foreach (var file in Directory.GetFiles(_settings.CachePath))
            {
                try { File.Delete(file); } catch { /* ignore */ }
            }
        }
    }

    private string GetPath(string url)
    {
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(url))).ToLowerInvariant();
        return Path.Combine(_settings.CachePath, hash + ".cache");
    }

    private void EnforceSizeLimit(long incoming)
    {
        if (!Directory.Exists(_settings.CachePath))
        {
            return;
        }

        var files = new DirectoryInfo(_settings.CachePath).GetFiles().OrderBy(f => f.LastWriteTimeUtc).ToList();
        long total = files.Sum(f => f.Length) + incoming;
        foreach (var file in files)
        {
            if (total <= _settings.CacheMaxBytes)
            {
                break;
            }

            total -= file.Length;
            try { file.Delete(); } catch { /* ignore */ }
        }
    }
}
