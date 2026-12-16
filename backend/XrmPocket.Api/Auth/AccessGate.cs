using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using XrmPocket.Api.Auth;

namespace XrmPocket.Api.Auth;

/// <summary>
/// Toegangsbeveiliging per gebruiker. Gebruikers staan in <see cref="UserStore"/>.
/// Bij de eerste start wordt het beheerdersaccount "admin" aangemaakt met het wachtwoord uit XRMPOCKET_PASSWORD.
/// Na inloggen krijgt de browser een httpOnly-sessiecookie die aan de gebruiker gekoppeld is.
/// </summary>
public static class AccessGate
{
    public const string CookieName = "xp_session";

    private sealed record Session(string Username, DateTimeOffset Expires);

    private static readonly ConcurrentDictionary<string, Session> Sessions = new();
    private static readonly TimeSpan SessionLifetime = TimeSpan.FromDays(7);

    private static readonly HashSet<string> OpenPaths = new(StringComparer.OrdinalIgnoreCase)
    {
        "/api/session",
        "/api/login",
        "/api/logout",
        "/api/health",
        "/api/auth/callback"
    };

    public static void MapAccessGate(this WebApplication app)
    {
        var users = app.Services.GetRequiredService<UserStore>();
        users.EnsureBootstrapAdmin(ReadPassword(app.Environment.ContentRootPath));

        app.Use(async (context, next) =>
        {
            var path = context.Request.Path.Value ?? "";

            if (!path.StartsWith("/api/", StringComparison.OrdinalIgnoreCase) || OpenPaths.Contains(path))
            {
                await next();
                return;
            }

            if (users.List().Count == 0)
            {
                context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
                await context.Response.WriteAsJsonAsync(new { error = "Er zijn nog geen gebruikers. Stel XRMPOCKET_PASSWORD in en herstart de server." });
                return;
            }

            var session = CurrentSession(context.Request.Cookies[CookieName]);
            if (session is not null)
            {
                var user = users.Find(session.Username);
                var required = RequiredPermission(context.Request.Method, path);
                if (user is null || !user.Enabled)
                {
                    context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                    await context.Response.WriteAsJsonAsync(new { error = "Niet ingelogd." });
                    return;
                }
                if (required is not null && !user.Permissions.Contains(required) && !user.Permissions.Contains(Permissions.Admin))
                {
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    await context.Response.WriteAsJsonAsync(new { error = $"Je hebt het recht '{required}' niet nodig voor deze actie." });
                    return;
                }
                await next();
                return;
            }

            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            await context.Response.WriteAsJsonAsync(new { error = "Niet ingelogd." });
        });

        app.MapGet("/api/session", (HttpContext context) =>
        {
            var session = CurrentSession(context.Request.Cookies[CookieName]);
            var user = session is null ? null : users.Find(session.Username);
            return Results.Ok(new
            {
                authenticated = user is not null,
                username = user?.Username,
                permissions = user?.Permissions ?? [],
                passwordConfigured = users.List().Count > 0
            });
        });

        app.MapPost("/api/login", async (LoginRequest request, HttpContext context) =>
        {
            if (users.List().Count == 0)
                return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);

            var username = string.IsNullOrWhiteSpace(request.Username) ? "admin" : request.Username.Trim();

            if (!users.Verify(username, request.Password ?? ""))
            {
                // Kleine vertraging tegen snel raden.
                await Task.Delay(TimeSpan.FromMilliseconds(800));
                return Results.Json(new { error = "Onjuiste gebruikersnaam of wachtwoord." }, statusCode: StatusCodes.Status401Unauthorized);
            }

            var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            var user = users.Find(username)!;
            Sessions[token] = new Session(user.Username, DateTimeOffset.UtcNow.Add(SessionLifetime));

            context.Response.Cookies.Append(CookieName, token, new CookieOptions
            {
                HttpOnly = true,
                SameSite = SameSiteMode.Strict,
                Secure = context.Request.IsHttps,
                Expires = DateTimeOffset.UtcNow.Add(SessionLifetime),
                Path = "/"
            });

            return Results.Ok(new { authenticated = true, username = user.Username, permissions = user.Permissions });
        });

        app.MapPost("/api/logout", (HttpContext context) =>
        {
            var token = context.Request.Cookies[CookieName];

            if (token != null)
                Sessions.TryRemove(token, out _);

            context.Response.Cookies.Delete(CookieName, new CookieOptions { Path = "/" });
            return Results.Ok(new { authenticated = false });
        });
    }

    /// <summary>
    /// Welk recht een route vereist. Null = alleen ingelogd. Onbekende /api-routes vereisen beheerder (fail closed).
    /// </summary>
    public static string? RequiredPermission(string method, string path)
    {
        var p = path.ToLowerInvariant();
        var read = method.Equals("GET", StringComparison.OrdinalIgnoreCase);

        if (p == "/api/environments") return null;
        if (p.StartsWith("/api/users")) return Permissions.Admin;
        if (p == "/api/query" || p == "/api/export/xlsx") return Permissions.SqlRead;
        if (p.StartsWith("/api/connections"))
        {
            if (read || p.EndsWith("/signin") || p.EndsWith("/signout") || p.EndsWith("/test") || p.EndsWith("/auth"))
                return Permissions.SqlRead;
            return Permissions.Admin;
        }
        if (p.StartsWith("/api/functions") || p.StartsWith("/api/statements"))
            return read ? Permissions.SqlRead : Permissions.SqlWrite;
        if (p == "/api/sql-ai/settings") return Permissions.Admin;
        if (p.StartsWith("/api/sql-ai")) return Permissions.Ai;
        if (p.StartsWith("/api/tools/fetchxml")) return Permissions.Fetch;
        if (p.StartsWith("/api/tools/ribbon")) return Permissions.Ribbon;
        if (p.StartsWith("/api/tools/import")) return Permissions.Transporter;
        if (p.StartsWith("/api/tools/roles") || p.StartsWith("/api/tools/users")) return Permissions.Security;
        if (p.StartsWith("/api/tools/entities") || p.StartsWith("/api/tools/metadata")) return Permissions.SqlRead;
        if (p == "/api/prt/validate") return Permissions.SqlRead;
            if (p.StartsWith("/api/prt/proposals"))
        {
            if (read) return Permissions.SqlRead;
            return p.EndsWith("/decision") || p.EndsWith("/retry") ? Permissions.PrtApprove : Permissions.Prt;
        }
        if (p.StartsWith("/api/prt")) return read ? Permissions.SqlRead : Permissions.PrtApprove;
        return Permissions.Admin;
    }

    public static bool Has(HttpContext context, string permission)
    {
        var session = CurrentSession(context.Request.Cookies[CookieName]);
        var user = session is null ? null : context.RequestServices.GetRequiredService<UserStore>().Find(session.Username);
        return user is { Enabled: true } && (user.Permissions.Contains(permission) || user.Permissions.Contains(Permissions.Admin));
    }

    public static string? CurrentUsername(HttpContext context) =>
        CurrentSession(context.Request.Cookies[CookieName])?.Username;

    private static string? ReadPassword(string contentRoot)
    {
        var fromEnvironment = Environment.GetEnvironmentVariable("XRMPOCKET_PASSWORD");

        if (!string.IsNullOrWhiteSpace(fromEnvironment))
            return fromEnvironment.Trim();

        // backend/XrmPocket.Api -> repo-root/secrets/wachtwoord.txt (map staat in .gitignore)
        var path = Path.GetFullPath(Path.Combine(contentRoot, "..", "..", "secrets", "wachtwoord.txt"));

        if (!File.Exists(path))
            return null;

        var value = File.ReadAllText(path).Trim();
        return value.Length == 0 || value == "VUL-HIER-JE-WACHTWOORD-IN" ? null : value;
    }

    private static Session? CurrentSession(string? token)
    {
        if (string.IsNullOrEmpty(token))
            return null;

        if (!Sessions.TryGetValue(token, out var session))
            return null;

        if (session.Expires > DateTimeOffset.UtcNow)
            return session;

        Sessions.TryRemove(token, out _);
        return null;
    }

    public sealed record LoginRequest(string? Username, string? Password);
}
