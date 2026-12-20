using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using ShiftNote.Api.Infrastructure;
using Xunit;

namespace ShiftNote.Api.Tests.Api;

public class StartupConfigurationTests
{
    private const string ValidKey = "startup-test-signing-key-0123456789-abcdefghijklmnopqrstuvwxyz";
    private const string ValidConnection = "Server=127.0.0.1;Port=3306;Database=shiftnote;User ID=test;Password=test";

    private static IConfiguration Config(string? jwtKey = ValidKey, string? connection = ValidConnection) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Jwt:Key"] = jwtKey,
                ["ConnectionStrings:Default"] = connection
            })
            .Build();

    private static Dictionary<string, string?> Values(string? jwtKey = ValidKey, string? connection = ValidConnection) => new()
    {
        ["Jwt:Key"] = jwtKey,
        ["Jwt:Issuer"] = "ShiftNote",
        ["Jwt:Audience"] = "ShiftNote.Client",
        ["ConnectionStrings:Default"] = connection
    };

    private sealed class ConfigWebFactory(Dictionary<string, string?> values) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment(Environments.Production);
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(values));
        }
    }

    private static Exception? FindStartupError(Exception? exception, string marker)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is InvalidOperationException && current.Message.Contains(marker, StringComparison.Ordinal))
                return current;
        }
        return null;
    }

    private static Exception StartFailure(Dictionary<string, string?> values)
    {
        using var factory = new ConfigWebFactory(values);
        var exception = Record.Exception(() => factory.CreateClient());
        Assert.NotNull(exception);
        return exception!;
    }

    [Fact]
    public void Validate_accepts_valid_configuration()
    {
        var exception = Record.Exception(() => StartupConfiguration.Validate(Config()));

        Assert.Null(exception);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Validate_rejects_missing_jwt_key(string? jwtKey)
    {
        var error = Assert.Throws<InvalidOperationException>(() => StartupConfiguration.Validate(Config(jwtKey: jwtKey)));

        Assert.Contains("Jwt:Key", error.Message);
    }

    [Fact]
    public void Validate_rejects_short_jwt_key_without_echoing_its_value()
    {
        const string shortKey = "short-key-marker-123";

        var error = Assert.Throws<InvalidOperationException>(() => StartupConfiguration.Validate(Config(jwtKey: shortKey)));

        Assert.Contains("Jwt:Key", error.Message);
        Assert.DoesNotContain(shortKey, error.Message);
    }

    [Fact]
    public void Validate_rejects_overlong_and_non_numeric_jwt_timings()
    {
        var minutes = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Jwt:Key"] = ValidKey,
                ["Jwt:AccessTokenMinutes"] = "0",
                ["ConnectionStrings:Default"] = ValidConnection
            })
            .Build();
        var days = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Jwt:Key"] = ValidKey,
                ["Jwt:RefreshTokenDays"] = "abc",
                ["ConnectionStrings:Default"] = ValidConnection
            })
            .Build();

        Assert.Contains("Jwt:AccessTokenMinutes", Assert.Throws<InvalidOperationException>(() => StartupConfiguration.Validate(minutes)).Message);
        Assert.Contains("Jwt:RefreshTokenDays", Assert.Throws<InvalidOperationException>(() => StartupConfiguration.Validate(days)).Message);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Validate_rejects_missing_connection_string(string? connection)
    {
        var error = Assert.Throws<InvalidOperationException>(() => StartupConfiguration.Validate(Config(connection: connection)));

        Assert.Contains("ConnectionStrings:Default", error.Message);
    }

    [Fact]
    public void Validate_rejects_malformed_connection_string_without_echoing_it()
    {
        const string malformed = "definitely-not-a-connection-string;Password=leak-marker-value";

        var error = Assert.Throws<InvalidOperationException>(() => StartupConfiguration.Validate(Config(connection: malformed)));

        Assert.Contains("ConnectionStrings:Default", error.Message);
        Assert.DoesNotContain("leak-marker-value", error.Message);
        Assert.DoesNotContain(malformed, error.Message);
    }

    [Theory]
    [InlineData("Database=shiftnote;User ID=test")]
    [InlineData("Server=127.0.0.1;Port=3306;User ID=test")]
    [InlineData("Server=   ;Database=shiftnote")]
    public void Validate_rejects_connection_string_without_server_or_database(string connection)
    {
        var error = Assert.Throws<InvalidOperationException>(() => StartupConfiguration.Validate(Config(connection: connection)));

        Assert.Contains("ConnectionStrings:Default", error.Message);
        Assert.DoesNotContain("User ID=test", error.Message);
    }

    [Theory]
    [InlineData(null, ValidConnection, "Jwt:Key")]
    [InlineData("", ValidConnection, "Jwt:Key")]
    [InlineData("short-key-marker-123", ValidConnection, "Jwt:Key")]
    [InlineData(ValidKey, null, "ConnectionStrings:Default")]
    [InlineData(ValidKey, "", "ConnectionStrings:Default")]
    [InlineData(ValidKey, "not-a-connection-string;Password=leak-marker-value", "ConnectionStrings:Default")]
    [InlineData(ValidKey, "Database=shiftnote;User ID=test", "ConnectionStrings:Default")]
    public void Host_startup_fails_fast_when_required_configuration_is_missing_or_bad(string? jwtKey, string? connection, string marker)
    {
        var error = StartFailure(Values(jwtKey, connection));

        Assert.NotNull(FindStartupError(error, marker));
        Assert.DoesNotContain("leak-marker-value", error.ToString());
        Assert.DoesNotContain("short-key-marker-123", error.ToString());
    }

    [Fact]
    public async Task Host_boots_and_serves_health_with_valid_configuration_and_unreachable_database()
    {
        // Строка подключения валидна, но БД на порту 1 недоступна: /health обязан работать без соединения с БД.
        using var factory = new ConfigWebFactory(Values(connection: "Server=127.0.0.1;Port=1;Database=shiftnote;User ID=test;Password=test"));
        var client = factory.CreateClient();

        var response = await client.GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
