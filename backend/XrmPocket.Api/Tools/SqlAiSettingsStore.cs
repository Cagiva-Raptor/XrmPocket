using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;

namespace XrmPocket.Api.Tools;

public sealed record SqlAiSettingsRequest(string Provider, string BaseUrl, string Model, string? ApiKey, bool ClearApiKey = false);
public sealed record SqlAiConfiguration(string Provider, string BaseUrl, string Model, string? ApiKey)
{
    public bool Configured => Provider != "none" && !string.IsNullOrWhiteSpace(Model) &&
        (Provider == "compatible" || !string.IsNullOrWhiteSpace(ApiKey));
}

public sealed class SqlAiSettingsStore
{
    private sealed record Stored(string Provider, string BaseUrl, string Model, string? ProtectedKey);
    private readonly string _path;
    private readonly IDataProtector _protector;
    private readonly object _gate = new();
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public SqlAiSettingsStore() : this(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config", "xrmpocket")) { }

    public SqlAiSettingsStore(string directory)
    {
        Directory.CreateDirectory(directory);
        _path = Path.Combine(directory, "ai-settings.json");
        _protector = DataProtectionProvider.Create(new DirectoryInfo(Path.Combine(directory, "ai-protection-keys")))
            .CreateProtector("XrmPocket.SqlAi.ApiKey.v1");
    }

    public SqlAiConfiguration Read()
    {
        lock (_gate)
        {
            if (File.Exists(_path))
            {
                var stored = JsonSerializer.Deserialize<Stored>(File.ReadAllText(_path), JsonOptions)
                    ?? throw new InvalidOperationException("AI-instellingen konden niet worden gelezen.");
                return new(stored.Provider, stored.BaseUrl, stored.Model,
                    stored.ProtectedKey is null ? null : _protector.Unprotect(stored.ProtectedKey));
            }
            return new("openai", Environment.GetEnvironmentVariable("XRMPOCKET_AI_BASE_URL") ?? "https://api.openai.com/v1/",
                Environment.GetEnvironmentVariable("XRMPOCKET_AI_MODEL") ?? "", Environment.GetEnvironmentVariable("XRMPOCKET_AI_API_KEY"));
        }
    }

    public object Describe()
    {
        var config = Read();
        return new { configured = config.Configured, provider = config.Provider, baseUrl = config.BaseUrl,
            model = config.Model, hasApiKey = !string.IsNullOrEmpty(config.ApiKey) };
    }

    public void Save(SqlAiSettingsRequest request)
    {
        if (request.Provider is not ("none" or "openai" or "compatible"))
            throw new ArgumentException("Kies Geen, OpenAI of OpenAI-compatible.");
        var baseUrl = (request.BaseUrl ?? "").Trim().TrimEnd('/') + "/";
        if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri) ||
            (uri.Scheme != "https" && !(uri.Scheme == "http" && uri.IsLoopback)) ||
            !string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment))
            throw new ArgumentException("Gebruik een HTTPS-basis-URL zonder sleutel, query of login. HTTP mag alleen voor localhost.");
        if ((request.Model?.Length ?? 0) > 200 || (request.ApiKey?.Length ?? 0) > 16000)
            throw new ArgumentException("Modelnaam of sleutel is te lang.");
        if (request.ApiKey?.Any(char.IsControl) == true)
            throw new ArgumentException("Een API-sleutel mag geen regeleinden of controletekens bevatten.");
        lock (_gate)
        {
            var previous = Read();
            // Never forward an old provider's secret to a newly configured endpoint.
            var sameEndpoint = string.Equals(previous.BaseUrl.TrimEnd('/'), baseUrl.TrimEnd('/'), StringComparison.OrdinalIgnoreCase)
                && previous.Provider == request.Provider;
            var key = request.ClearApiKey ? null : !string.IsNullOrWhiteSpace(request.ApiKey)
                ? request.ApiKey.Trim() : sameEndpoint ? previous.ApiKey : null;
            var stored = new Stored(request.Provider, baseUrl, (request.Model ?? "").Trim(), key is null ? null : _protector.Protect(key));
            var temporary = _path + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(stored, JsonOptions));
            if (File.Exists(_path)) File.Replace(temporary, _path, destinationBackupFileName: null);
            else File.Move(temporary, _path);
        }
    }
}
