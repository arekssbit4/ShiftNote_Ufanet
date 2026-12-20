using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Tokens;
using ShiftNote.Api.Auth;
using ShiftNote.Api.Data;
using ShiftNote.Api.Domain;
using Xunit;

namespace ShiftNote.Api.Tests.Auth;

public class AuthTokenTests
{
    private const string Key = "unit-test-signing-key-0123456789-abcdefghijklmnopqrstuvwxyz";
    private const string OtherKey = "another-signing-key-9876543210-zyxwvutsrqponmlkjihgfedcba";
        private static JwtOptions Options(string key = Key, string issuer = "ShiftNote", string audience = "ShiftNote.Client") =>
        new(key, issuer, audience, JwtOptions.DefaultAccessTokenMinutes, JwtOptions.DefaultRefreshTokenDays);

    private static User SampleUser() => new() { Id = 42, Login = "operator1", Name = "Оператор" };

    private static IConfiguration Config(params (string Key, string? Value)[] pairs) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(pairs.Select(p => new KeyValuePair<string, string?>(p.Key, p.Value)))
            .Build();

    [Fact]
    public void Refresh_token_is_random_url_safe_and_not_stored_as_is()
    {
        var first = RefreshTokenCodec.Generate();
        var second = RefreshTokenCodec.Generate();

        Assert.NotEqual(first, second);
        Assert.True(first.Length >= 80);
        Assert.DoesNotContain('+', first);
        Assert.DoesNotContain('/', first);
        Assert.DoesNotContain('=', first);

        var hash = RefreshTokenCodec.Hash(first);
        Assert.Equal(64, hash.Length);
        Assert.Equal(hash, RefreshTokenCodec.Hash(first));
        Assert.NotEqual(hash, RefreshTokenCodec.Hash(second));
        Assert.NotEqual(first, hash);
        Assert.Equal(hash.ToLowerInvariant(), hash);
    }

    [Fact]
    public void Access_token_contains_owner_claims_and_expires_in_configured_time()
    {
        var service = new JwtTokenService(Options());
        var now = DateTimeOffset.UtcNow;

        var (token, expiresAt) = service.CreateAccessToken(SampleUser(), now);

        Assert.Equal(now.AddMinutes(15), expiresAt);
        var handler = new JwtSecurityTokenHandler { MapInboundClaims = false };
        var principal = handler.ValidateToken(token, service.CreateValidationParameters(), out var validated);
        Assert.Equal("42", principal.FindFirstValue("sub"));
        Assert.Equal("operator1", principal.FindFirstValue(JwtRegisteredClaimNames.UniqueName));
        Assert.Equal("Оператор", principal.FindFirstValue("name"));
        // Волна v0.5: в токене всегда есть claim роли; у обычного пользователя по умолчанию — operator.
        Assert.Equal("operator", principal.FindFirstValue("role"));
        Assert.False(principal.IsInRole("admin"));
        Assert.Equal("ShiftNote", validated.Issuer);
        Assert.Equal(expiresAt.UtcDateTime, validated.ValidTo, TimeSpan.FromSeconds(1));
    }

    [Fact]
    public void Admin_user_token_carries_admin_role_claim_and_role_claim_type_is_configured()
    {
        var service = new JwtTokenService(Options());
        var admin = new User { Id = 1, Login = "admin", Name = "Администратор", Role = UserRoles.Admin };

        var (token, _) = service.CreateAccessToken(admin, DateTimeOffset.UtcNow);

        var parameters = service.CreateValidationParameters();
        Assert.Equal("role", parameters.RoleClaimType);
        var handler = new JwtSecurityTokenHandler { MapInboundClaims = false };
        var principal = handler.ValidateToken(token, parameters, out _);
        Assert.Equal("admin", principal.FindFirstValue("role"));
        Assert.True(principal.IsInRole("admin"));
    }

    [Fact]
    public void Expired_access_token_is_rejected()
    {
        var service = new JwtTokenService(Options());
        var (token, _) = service.CreateAccessToken(SampleUser(), DateTimeOffset.UtcNow.AddMinutes(-20));

        Assert.Throws<SecurityTokenExpiredException>(() =>
            new JwtSecurityTokenHandler().ValidateToken(token, service.CreateValidationParameters(), out _));
    }

    [Fact]
    public void Token_signed_with_foreign_key_is_rejected()
    {
        var issuer = new JwtTokenService(Options(key: OtherKey));
        var validator = new JwtTokenService(Options());
        var (token, _) = issuer.CreateAccessToken(SampleUser(), DateTimeOffset.UtcNow);

        Assert.ThrowsAny<SecurityTokenException>(() =>
            new JwtSecurityTokenHandler().ValidateToken(token, validator.CreateValidationParameters(), out _));
    }

    [Fact]
    public void Token_for_other_audience_is_rejected()
    {
        var issuer = new JwtTokenService(Options(audience: "Other.Client"));
        var validator = new JwtTokenService(Options());
        var (token, _) = issuer.CreateAccessToken(SampleUser(), DateTimeOffset.UtcNow);

        Assert.ThrowsAny<SecurityTokenException>(() =>
            new JwtSecurityTokenHandler().ValidateToken(token, validator.CreateValidationParameters(), out _));
    }

    [Fact]
    public void JwtOptions_requires_key_of_minimum_length()
    {
        Assert.Throws<InvalidOperationException>(() => JwtOptions.FromConfiguration(Config()));
        Assert.Throws<InvalidOperationException>(() => JwtOptions.FromConfiguration(Config(("Jwt:Key", "short-key"))));
        Assert.Throws<InvalidOperationException>(() => JwtOptions.FromConfiguration(Config(("Jwt:Key", "   "))));
    }

    [Fact]
    public void JwtOptions_uses_defaults_for_timings_and_issuer()
    {
        var options = JwtOptions.FromConfiguration(Config(("Jwt:Key", Key)));

        Assert.Equal(Key, options.Key);
        Assert.Equal("ShiftNote", options.Issuer);
        Assert.Equal("ShiftNote.Client", options.Audience);
        Assert.Equal(15, options.AccessTokenMinutes);
        Assert.Equal(14, options.RefreshTokenDays);
    }

    [Fact]
    public void JwtOptions_reads_custom_values_and_validates_ranges()
    {
        var options = JwtOptions.FromConfiguration(Config(
            ("Jwt:Key", Key),
            ("Jwt:Issuer", "Issuer"),
            ("Jwt:Audience", "Audience"),
            ("Jwt:AccessTokenMinutes", "5"),
            ("Jwt:RefreshTokenDays", "7")));

        Assert.Equal("Issuer", options.Issuer);
        Assert.Equal("Audience", options.Audience);
        Assert.Equal(5, options.AccessTokenMinutes);
        Assert.Equal(7, options.RefreshTokenDays);

        Assert.Throws<InvalidOperationException>(() =>
            JwtOptions.FromConfiguration(Config(("Jwt:Key", Key), ("Jwt:AccessTokenMinutes", "0"))));
        Assert.Throws<InvalidOperationException>(() =>
            JwtOptions.FromConfiguration(Config(("Jwt:Key", Key), ("Jwt:RefreshTokenDays", "abc"))));
    }
}
