using XrmPocket.Api.Auth;

namespace XrmPocket.Api.Auth;

public static class UserEndpoints
{
    public sealed record UserRequest(string? Username, string? Password, string[]? Permissions, bool? Enabled);

    public static void MapUserEndpoints(this WebApplication app)
    {
        app.MapGet("/api/users", (HttpContext context, UserStore users) =>
        {
            if (!AccessGate.Has(context, Permissions.Admin)) return Forbidden();
            return Results.Ok(new { users = users.List().Select(Describe) });
        });

        app.MapPost("/api/users", (UserRequest request, HttpContext context, UserStore users) =>
        {
            if (!AccessGate.Has(context, Permissions.Admin)) return Forbidden();
            return Guard(() => Results.Ok(Describe(users.Add(request.Username ?? "", request.Password ?? "", request.Permissions ?? []))));
        });

        app.MapPut("/api/users/{username}", (string username, UserRequest request, HttpContext context, UserStore users) =>
        {
            if (!AccessGate.Has(context, Permissions.Admin)) return Forbidden();
            return Guard(() =>
            {
                if (string.Equals(username, AccessGate.CurrentUsername(context), StringComparison.OrdinalIgnoreCase) && request.Enabled == false)
                    throw new ArgumentException("Je kunt je eigen account niet uitschakelen.");
                if (string.Equals(username, AccessGate.CurrentUsername(context), StringComparison.OrdinalIgnoreCase)
                    && request.Permissions is not null && !request.Permissions.Contains(Permissions.Admin))
                    throw new ArgumentException("Je kunt je eigen beheerdersrecht niet afnemen.");
                return Results.Ok(Describe(users.Update(username, request.Permissions, request.Enabled, request.Password)));
            });
        });

        app.MapDelete("/api/users/{username}", (string username, HttpContext context, UserStore users) =>
        {
            if (!AccessGate.Has(context, Permissions.Admin)) return Forbidden();
            return Guard(() =>
            {
                if (string.Equals(username, AccessGate.CurrentUsername(context), StringComparison.OrdinalIgnoreCase))
                    throw new ArgumentException("Je kunt je eigen account niet verwijderen.");
                users.Remove(username);
                return Results.Ok(new { removed = username });
            });
        });
    }

    private static object Describe(AppUser user) => new
    {
        username = user.Username,
        permissions = user.Permissions,
        enabled = user.Enabled,
        createdUtc = user.CreatedUtc
    };

    private static IResult Forbidden() => Results.Json(new { error = "Alleen beheerders kunnen gebruikers beheren." }, statusCode: StatusCodes.Status403Forbidden);

    private static IResult Guard(Func<IResult> action)
    {
        try
        {
            return action();
        }
        catch (ArgumentException ex)
        {
            return Results.BadRequest(new { error = ex.Message });
        }
    }
}
