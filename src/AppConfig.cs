using System.Text.Json;
using System.Text.Json.Serialization;

namespace MusorDropHelper;

internal sealed class AppConfig
{
    public const string DefaultDomain = "musor.bar";
    public const string DefaultPagePath = "/";
    public const string DefaultWsPath = "/ws/";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    [JsonPropertyName("domain")]
    public string Domain { get; set; } = DefaultDomain;

    [JsonPropertyName("pagePath")]
    public string PagePath { get; set; } = DefaultPagePath;

    [JsonPropertyName("wsPath")]
    public string WsPath { get; set; } = DefaultWsPath;

    [JsonPropertyName("wsUrl")]
    public string WsUrl { get; set; } = "";

    [JsonIgnore]
    public string Origin => $"https://{NormalizedDomain}";

    [JsonIgnore]
    public string PageUrl => $"{Origin}{NormalizedPagePath}";

    [JsonIgnore]
    public string DefaultWebSocketUrl => $"wss://{NormalizedDomain}{NormalizedWsPath}";

    [JsonIgnore]
    public string NormalizedDomain => NormalizeDomain(Domain);

    [JsonIgnore]
    public string NormalizedPagePath => NormalizePath(PagePath, DefaultPagePath);

    [JsonIgnore]
    public string NormalizedWsPath => NormalizePath(WsPath, DefaultWsPath);

    public static string PrimaryConfigPath => Path.Combine(AppContext.BaseDirectory, "config.json");

    public static string FallbackConfigPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MusorDropHelper",
        "config.json");

    public static AppConfig Load()
    {
        foreach (var path in new[] { PrimaryConfigPath, FallbackConfigPath })
        {
            try
            {
                if (!File.Exists(path))
                    continue;

                var json = File.ReadAllText(path);
                var cfg = JsonSerializer.Deserialize<AppConfig>(json, JsonOptions);
                if (cfg != null)
                {
                    cfg.NormalizeInPlace();
                    return cfg;
                }
            }
            catch
            {
                // Try fallback path or defaults.
            }
        }

        var defaultCfg = new AppConfig();
        defaultCfg.NormalizeInPlace();
        return defaultCfg;
    }

    public string Save()
    {
        NormalizeInPlace();
        var json = JsonSerializer.Serialize(this, JsonOptions) + Environment.NewLine;

        try
        {
            File.WriteAllText(PrimaryConfigPath, json);
            return PrimaryConfigPath;
        }
        catch
        {
            var dir = Path.GetDirectoryName(FallbackConfigPath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            File.WriteAllText(FallbackConfigPath, json);
            return FallbackConfigPath;
        }
    }

    public void NormalizeInPlace()
    {
        Domain = NormalizeDomain(Domain);
        PagePath = NormalizePath(PagePath, DefaultPagePath);
        WsPath = NormalizePath(WsPath, DefaultWsPath);
        WsUrl = (WsUrl ?? "").Trim();
    }

    public static bool TryParseDomainInput(string? raw, out string domain, out string? pagePath)
    {
        domain = "";
        pagePath = null;
        if (string.IsNullOrWhiteSpace(raw))
            return false;

        var text = raw.Trim();
        if (!text.Contains("://", StringComparison.Ordinal))
            text = "https://" + text;

        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri))
            return false;

        if (string.IsNullOrWhiteSpace(uri.Host) || !uri.Host.Contains('.'))
            return false;

        domain = uri.IsDefaultPort ? uri.Host.ToLowerInvariant() : $"{uri.Host.ToLowerInvariant()}:{uri.Port}";
        if (!string.IsNullOrEmpty(uri.AbsolutePath) && uri.AbsolutePath != "/")
            pagePath = uri.AbsolutePath;

        return true;
    }

    private static string NormalizeDomain(string? raw)
    {
        if (TryParseDomainInput(raw, out var domain, out _))
            return domain;
        return DefaultDomain;
    }

    private static string NormalizePath(string? raw, string fallback)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return fallback;
        var p = raw.Trim();
        return p.StartsWith('/') ? p : "/" + p;
    }
}
