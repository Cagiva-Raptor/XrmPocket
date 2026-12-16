using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using XrmPocket.Api.Tools;

foreach (var variable in new[] { "XRMPOCKET_AI_API_KEY", "XRMPOCKET_AI_MODEL", "XRMPOCKET_AI_BASE_URL" })
    Environment.SetEnvironmentVariable(variable, null);
var directory = Path.Combine(Path.GetTempPath(), "opencode", "sql-ai-tests-" + Guid.NewGuid().ToString("N"));
var store = new SqlAiSettingsStore(directory);
const string testKey = "unit-test-placeholder-not-a-real-key";
void Check(bool condition, string name)
{
    if (!condition) throw new Exception("FAIL: " + name);
    Console.WriteLine("PASS: " + name);
}

Check(!store.Read().Configured, "empty settings are not configured");
store.Save(new("openai", "https://example.test/v1/", "test-model", testKey));
Check(store.Read().Configured, "provider/model/key configure OpenAI");
Check(!JsonSerializer.Serialize(store.Describe()).Contains(testKey), "API response never exposes the key");
Check(!File.ReadAllText(Path.Combine(directory, "ai-settings.json")).Contains(testKey), "key is encrypted on disk");
store.Save(new("openai", "https://example.test/v1/", "another-model", null));
Check(store.Read().ApiKey == testKey, "blank key retains existing key at same provider");
Check(new SqlAiSettingsStore(directory).Read().ApiKey == testKey, "encrypted key survives a new store instance");
store.Save(new("openai", "https://example.test/v1/", "test-model", null, ClearApiKey: true));
Check(store.Read().ApiKey is null && !store.Read().Configured, "key can be explicitly removed");
store.Save(new("openai", "https://example.test/v1/", "test-model", testKey));
store.Save(new("compatible", "http://localhost:11434/v1/", "local-model", null));
Check(store.Read().ApiKey is null, "provider change does not forward previous key");
Check(store.Read().Configured, "local compatible provider can omit API key");
try { store.Save(new("openai", "http://example.test/v1/", "test", null)); throw new Exception("Invalid URL accepted"); }
catch (ArgumentException) { Console.WriteLine("PASS: non-local HTTP endpoint rejected"); }

var builder = WebApplication.CreateBuilder(args);
builder.Logging.ClearProviders();
builder.WebHost.UseUrls("http://127.0.0.1:0");
builder.Services.AddSingleton(store);
await using var app = builder.Build();
app.MapSqlAiEndpoints();
string? receivedQuestion = null;
string? receivedAuthorization = null;
app.MapPost("/mock/chat/completions", async (HttpContext context) =>
{
    using var body = await JsonDocument.ParseAsync(context.Request.Body);
    receivedQuestion = body.RootElement.GetProperty("messages")[1].GetProperty("content").GetString();
    receivedAuthorization = context.Request.Headers.Authorization;
    return Results.Ok(new { choices = new[] { new { message = new { content = "NULLIF(value, '')" } } } });
});
await app.StartAsync();
using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
var baseUrl = client.BaseAddress + "mock/";
var saved = await client.PutAsJsonAsync("/api/sql-ai/settings", new SqlAiSettingsRequest("compatible", baseUrl, "mock-model", testKey));
Check(saved.IsSuccessStatusCode, "settings can be saved through API");
Check(!(await saved.Content.ReadAsStringAsync()).Contains(testKey), "save response does not return the key");
var answer = await client.PostAsJsonAsync("/api/sql-ai", new SqlAiEndpoints.Question("Hoe werkt NULLIF?", null, null));
Check(answer.IsSuccessStatusCode && (await answer.Content.ReadAsStringAsync()).Contains("NULLIF"), "saved settings are used immediately, no restart");
Check(receivedQuestion == "Hoe werkt NULLIF?", "only explicitly provided context is sent");
Check(receivedAuthorization == "Bearer " + testKey, "provider receives configured authorization");
await client.PutAsJsonAsync("/api/sql-ai/settings", new SqlAiSettingsRequest("none", baseUrl, "mock-model", null));
var disabled = await client.PostAsJsonAsync("/api/sql-ai", new SqlAiEndpoints.Question("test", null, null));
Check(disabled.StatusCode == HttpStatusCode.ServiceUnavailable, "disabled AI does not call provider");
await app.StopAsync();
Console.WriteLine("All AI settings tests passed. No external provider or Dataverse was called.");
