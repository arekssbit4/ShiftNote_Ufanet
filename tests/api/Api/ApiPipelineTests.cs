using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using ShiftNote.Api.Auth;
using ShiftNote.Api.Data;
using Xunit;

namespace ShiftNote.Api.Tests.Api;

public sealed class PipelineWebFactory : WebApplicationFactory<Program>
{
    internal const string TestJwtKey = "pipeline-test-signing-key-0123456789-abcdefghijklmnopqrstuvwxyz";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(Environments.Production);
        builder.ConfigureAppConfiguration((_, config) =>
        {
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Jwt:Key"] = TestJwtKey,
                ["Jwt:Issuer"] = "ShiftNote",
                ["Jwt:Audience"] = "ShiftNote.Client",
                ["ConnectionStrings:Default"] = "Server=localhost;Database=shiftnote_test;User=test;Password=test"
            });
        });
    }
}

public class ApiPipelineTests : IClassFixture<PipelineWebFactory>
{
    private readonly PipelineWebFactory _factory;

    public ApiPipelineTests(PipelineWebFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Health_returns_ok_without_database()
    {
        var client = _factory.CreateClient();

        var response = await client.GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("ok", json.RootElement.GetProperty("status").GetString());
    }

    [Theory]
    [InlineData("GET", "/api/notes")]
    [InlineData("POST", "/api/notes")]
    [InlineData("GET", "/api/notes/1")]
    [InlineData("PUT", "/api/notes/1")]
    [InlineData("DELETE", "/api/notes/1")]
    [InlineData("PATCH", "/api/notes/1/reminder")]
    [InlineData("PATCH", "/api/notes/1/status")]
    [InlineData("GET", "/api/tags")]
    [InlineData("POST", "/api/tags")]
    public async Task Notes_endpoints_require_token(string method, string path)
    {
        var client = _factory.CreateClient();
        using var request = new HttpRequestMessage(new HttpMethod(method), path);

        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(401, json.RootElement.GetProperty("status").GetInt32());
        Assert.False(string.IsNullOrWhiteSpace(json.RootElement.GetProperty("title").GetString()));
        Assert.False(json.RootElement.TryGetProperty("stackTrace", out _));
    }

    [Theory]
    [InlineData("GET", "/api/admin/users")]
    [InlineData("POST", "/api/admin/users")]
    [InlineData("PUT", "/api/admin/users/1")]
    [InlineData("DELETE", "/api/admin/users/1")]
    public async Task Admin_endpoints_require_token_with_401_problem_json(string method, string path)
    {
        var client = _factory.CreateClient();
        using var request = new HttpRequestMessage(new HttpMethod(method), path);

        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(401, json.RootElement.GetProperty("status").GetInt32());
        Assert.False(string.IsNullOrWhiteSpace(json.RootElement.GetProperty("title").GetString()));
        Assert.False(json.RootElement.TryGetProperty("stackTrace", out _));
    }

    [Fact]
    public async Task Garbage_bearer_token_is_rejected_with_problem_details()
    {
        var client = _factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/notes");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "not-a-jwt");

        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Token_signed_with_unknown_key_is_rejected()
    {
        var client = _factory.CreateClient();
        var foreignService = new JwtTokenService(new JwtOptions(
            "foreign-signing-key-0123456789-abcdefghijklmnopqrstuvwxyz", "ShiftNote", "ShiftNote.Client", 15, 14));
        var (token, _) = foreignService.CreateAccessToken(new User { Id = 1, Login = "ghost", Name = "Ghost" }, DateTimeOffset.UtcNow);
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/notes");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Unknown_route_returns_404()
    {
        var client = _factory.CreateClient();

        var response = await client.GetAsync("/api/unknown");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
