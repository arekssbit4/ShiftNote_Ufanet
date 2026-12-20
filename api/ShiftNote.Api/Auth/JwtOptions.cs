using System.Text;

namespace ShiftNote.Api.Auth;

public sealed record JwtOptions(string Key, string Issuer, string Audience, int AccessTokenMinutes, int RefreshTokenDays)
{
    public const int MinKeyBytes = 32;
    public const int DefaultAccessTokenMinutes = 15;
    public const int DefaultRefreshTokenDays = 14;

    public static JwtOptions FromConfiguration(IConfiguration configuration)
    {
        var section = configuration.GetSection("Jwt");
        var key = section["Key"];
        if (string.IsNullOrWhiteSpace(key))
            throw new InvalidOperationException("Не задан Jwt:Key (user-secrets или переменная окружения Jwt__Key).");
        if (Encoding.UTF8.GetByteCount(key) < MinKeyBytes)
            throw new InvalidOperationException($"Jwt:Key должен быть не короче {MinKeyBytes} байт.");

        var issuer = string.IsNullOrWhiteSpace(section["Issuer"]) ? "ShiftNote" : section["Issuer"]!.Trim();
        var audience = string.IsNullOrWhiteSpace(section["Audience"]) ? "ShiftNote.Client" : section["Audience"]!.Trim();
        var minutes = ReadInt(section, "AccessTokenMinutes", DefaultAccessTokenMinutes, 1, 24 * 60);
        var days = ReadInt(section, "RefreshTokenDays", DefaultRefreshTokenDays, 1, 365);
        return new JwtOptions(key, issuer, audience, minutes, days);
    }

    private static int ReadInt(IConfigurationSection section, string name, int fallback, int min, int max)
    {
        var raw = section[name];
        if (string.IsNullOrWhiteSpace(raw)) return fallback;
        if (!int.TryParse(raw, out var value) || value < min || value > max)
            throw new InvalidOperationException($"Jwt:{name} должен быть числом от {min} до {max}.");
        return value;
    }
}
