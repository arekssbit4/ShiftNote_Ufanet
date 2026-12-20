using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using ShiftNote.Api.Data;
using ShiftNote.Api.Domain;
using ShiftNote.Api.Infrastructure;

namespace ShiftNote.Api.Auth;

public sealed class JwtTokenService
{
    private readonly JwtOptions _options;
    private readonly SymmetricSecurityKey _key;

    public JwtTokenService(JwtOptions options)
    {
        _options = options;
        _key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(options.Key));
    }

    public int RefreshTokenDays => _options.RefreshTokenDays;

    public (string Token, DateTimeOffset ExpiresAt) CreateAccessToken(User user, DateTimeOffset now)
    {
        var expiresAt = now.AddMinutes(_options.AccessTokenMinutes);
        var claims = new[]
        {
            new Claim(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
            new Claim(JwtRegisteredClaimNames.UniqueName, user.Login),
            new Claim("name", user.Name),
            // Волна v0.5: роль учётной записи в токене; по ней политика "Admin" пускает в /api/admin/users.
            new Claim(UserRoles.RoleClaim, UserRoles.Normalize(user.Role))
        };
        var token = new JwtSecurityToken(
            issuer: _options.Issuer,
            audience: _options.Audience,
            claims: claims,
            notBefore: now.UtcDateTime,
            expires: expiresAt.UtcDateTime,
            signingCredentials: new SigningCredentials(_key, SecurityAlgorithms.HmacSha256));
        return (new JwtSecurityTokenHandler().WriteToken(token), expiresAt);
    }

    public TokenValidationParameters CreateValidationParameters() => new()
    {
        ValidateIssuer = true,
        ValidIssuer = _options.Issuer,
        ValidateAudience = true,
        ValidAudience = _options.Audience,
        ValidateIssuerSigningKey = true,
        IssuerSigningKey = _key,
        ValidateLifetime = true,
        ClockSkew = TimeSpan.FromSeconds(5),
        NameClaimType = "name",
        // Claim "role" — роль для RequireClaim/проверок; MapInboundClaims=false не переименовывает claim'ы.
        RoleClaimType = UserRoles.RoleClaim
    };

    public void ConfigureBearer(JwtBearerOptions bearer)
    {
        bearer.MapInboundClaims = false;
        bearer.TokenValidationParameters = CreateValidationParameters();
        bearer.Events = new JwtBearerEvents
        {
            OnChallenge = async context =>
            {
                context.HandleResponse();
                await Problems.WriteAsync(context.Response, StatusCodes.Status401Unauthorized, "Требуется авторизация",
                    "Нужен действующий токен доступа в заголовке Authorization: Bearer.");
            },
            OnForbidden = context =>
                Problems.WriteAsync(context.Response, StatusCodes.Status403Forbidden, "Доступ запрещён")
        };
    }
}
