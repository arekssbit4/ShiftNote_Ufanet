using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using ShiftNote.Api.Auth;
using ShiftNote.Api.Data;
using ShiftNote.Api.Domain;
using ShiftNote.Api.Endpoints;
using ShiftNote.Api.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddSingleton<TimeProvider>(TimeProvider.System);
builder.Services.AddSingleton(sp => JwtOptions.FromConfiguration(sp.GetRequiredService<IConfiguration>()));
builder.Services.AddSingleton<JwtTokenService>();
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
builder.Services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
    .Configure<JwtTokenService>((options, tokens) => tokens.ConfigureBearer(options));
builder.Services.AddAuthorization(options =>
{
    // Волна v0.5: админка пользователей доступна только роли admin (claim "role" из access-токена).
    // Анонимный запрос получает 401, аутентифицированный не-админ — 403 problem+json (события JwtBearer).
    options.AddPolicy(UserRoles.AdminPolicy, policy => policy.RequireClaim(UserRoles.RoleClaim, UserRoles.Admin));
});

// Ошибки биндинга Minimal API (например, malformed JSON) пробрасываем исключением, чтобы ErrorHandlingMiddleware отдал problem+json.
builder.Services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = true);

builder.Services.AddDbContext<ShiftNoteDb>((sp, options) =>
{
    var connectionString = StartupConfiguration.RequireConnectionString(sp.GetRequiredService<IConfiguration>());
    options.UseMySql(connectionString, new MySqlServerVersion(new Version(8, 4, 9)));
});
builder.Services.AddScoped<AuthService>();

var app = builder.Build();

// Fail-fast: без валидных Jwt:Key и ConnectionStrings:Default приложение не стартует; секретные значения в сообщения не попадают.
StartupConfiguration.Validate(app.Configuration);

app.UseMiddleware<ErrorHandlingMiddleware>();
app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/health", () => Results.Ok(new { status = "ok" }));
app.MapAuthEndpoints();
app.MapNotesEndpoints();
app.MapTagsEndpoints();
app.MapScheduleEndpoints();
app.MapSoundEndpoints();
app.MapAdminUsersEndpoints();

app.Run();

public partial class Program { }
