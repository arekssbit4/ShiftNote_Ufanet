using ShiftNote.Shared;

namespace ShiftNote.Api.Auth;

public static class AuthEndpoints
{
    public static void MapAuthEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/auth");

        group.MapPost("/register", async (RegisterRequest? request, AuthService auth, CancellationToken ct) =>
        {
            var response = await auth.RegisterAsync(request, ct);
            return Results.Json(response, statusCode: StatusCodes.Status201Created);
        });

        group.MapPost("/login", async (LoginRequest? request, AuthService auth, CancellationToken ct) =>
            Results.Ok(await auth.LoginAsync(request, ct)));

        group.MapPost("/refresh", async (RefreshRequest? request, AuthService auth, CancellationToken ct) =>
            Results.Ok(await auth.RefreshAsync(request, ct)));

        group.MapPost("/logout", async (RefreshRequest? request, AuthService auth, CancellationToken ct) =>
        {
            await auth.LogoutAsync(request, ct);
            return Results.NoContent();
        });
    }
}
