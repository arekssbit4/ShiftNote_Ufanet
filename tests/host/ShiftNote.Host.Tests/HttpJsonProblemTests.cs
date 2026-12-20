using System.Net;
using System.Text;
using ShiftNote.Client;
using ShiftNote.UI;
using Xunit;

namespace ShiftNote.Host.Tests;

/// <summary>
/// P2-3: разбор problem+json в Host (HttpJson.CreateErrorAsync) — словарь errors по полям,
/// приоритет конкретного текста ошибки над generic detail и приоритет полей label → color → body → прочие.
/// </summary>
public sealed class HttpJsonProblemTests
{
    private static async Task<ApiException> CreateErrorAsync(HttpStatusCode status, string? body, string mediaType = "application/problem+json")
    {
        using var response = new HttpResponseMessage(status)
        {
            Content = body is null ? null : new StringContent(body, Encoding.UTF8, mediaType)
        };
        return await HttpJson.CreateErrorAsync(response, CancellationToken.None);
    }

    [Fact]
    public async Task ValidationProblem_PopulatesErrors_AndUsesFieldErrorTextAsMessage()
    {
        const string body = """
            {
              "type": "https://tools.ietf.org/html/rfc9110#section-15.5.1",
              "title": "Ошибка валидации",
              "status": 400,
              "detail": "Проверьте значения полей.",
              "errors": { "label": ["Тег с таким названием уже есть."] }
            }
            """;

        var error = await CreateErrorAsync(HttpStatusCode.BadRequest, body);

        Assert.Equal(HttpStatusCode.BadRequest, error.StatusCode);
        Assert.Equal("Тег с таким названием уже есть.", error.Message);
        Assert.NotNull(error.Errors);
        Assert.Equal(new[] { "Тег с таким названием уже есть." }, error.Errors!["label"]);

        // Host реализует контракт UI напрямую (IApiProblemDetails)
        var problem = Assert.IsAssignableFrom<IApiProblemDetails>(error);
        Assert.Equal(HttpStatusCode.BadRequest, problem.StatusCode);
        Assert.Same(error.Errors, problem.Errors);
    }

    [Theory]
    [InlineData("""{"label":["Название"],"color":["Цвет"],"body":["Текст"],"other":["Прочее"]}""", "Название")]
    [InlineData("""{"color":["Цвет"],"body":["Текст"],"other":["Прочее"]}""", "Цвет")]
    [InlineData("""{"other":["Прочее"],"body":["Текст"]}""", "Текст")]
    [InlineData("""{"other":["Прочее"],"extra":["Дополнительное"]}""", "Прочее")]
    public async Task MultipleFields_UseStablePriority_LabelColorBodyThenOthers(string errorsJson, string expected)
    {
        var body = $$"""
            {"title":"Ошибка валидации","status":400,"detail":"Проверьте значения полей.","errors":{{errorsJson}}}
            """;

        var error = await CreateErrorAsync(HttpStatusCode.BadRequest, body);

        Assert.Equal(expected, error.Message);
        Assert.NotNull(error.Errors);
    }

    [Fact]
    public async Task Errors_TrimValues_DropEmptyAndNonStrings_IgnoreNonArrays()
    {
        const string body = """
            {
              "title": "Ошибка валидации",
              "status": 400,
              "detail": "Проверьте значения полей.",
              "errors": {
                "label": ["   ", "  Тег уже есть  ", 42, null, ""],
                "color": "не массив",
                "body": [],
                "empty": [null, "   "]
              }
            }
            """;

        var error = await CreateErrorAsync(HttpStatusCode.BadRequest, body);

        Assert.NotNull(error.Errors);
        Assert.Equal(new[] { "label" }, error.Errors!.Keys.ToArray());
        Assert.Equal(new[] { "Тег уже есть" }, error.Errors["label"]);
        Assert.Equal("Тег уже есть", error.Message);
    }

    [Theory]
    [InlineData("\"строка\"")]
    [InlineData("[\"label\"]")]
    [InlineData("null")]
    [InlineData("42")]
    public async Task Errors_NonObject_IsIgnored_AndMessageFallsBackToDetail(string errorsJson)
    {
        var body = $$"""
            {"title":"Ошибка валидации","status":400,"detail":"Проверьте значения полей.","errors":{{errorsJson}}}
            """;

        var error = await CreateErrorAsync(HttpStatusCode.BadRequest, body);

        Assert.Null(error.Errors);
        Assert.Equal("Проверьте значения полей.", error.Message);
    }

    [Fact]
    public async Task ValidationProblem_WithoutDetail_PrefersErrorsOverGenericTitle()
    {
        const string body = """{"title":"Ошибка валидации","status":400,"errors":{"color":["Цвет — в формате #RRGGBB."]}}""";

        var error = await CreateErrorAsync(HttpStatusCode.BadRequest, body);

        Assert.Equal("Цвет — в формате #RRGGBB.", error.Message);
        Assert.Equal(new[] { "Цвет — в формате #RRGGBB." }, error.Errors!["color"]);
    }

    [Fact]
    public async Task WithoutErrors_UsesDetailAsBefore()
    {
        const string body = """{"title":"Ошибка валидации","status":400,"detail":"Проверьте значения полей."}""";

        var error = await CreateErrorAsync(HttpStatusCode.BadRequest, body);

        Assert.Null(error.Errors);
        Assert.Equal("Проверьте значения полей.", error.Message);
    }

    [Fact]
    public async Task SpecificDetail_WinsOverErrors()
    {
        const string body = """
            {"title":"Конфликт","status":409,"detail":"Логин уже занят.","errors":{"login":["Другой текст"]}}
            """;

        var error = await CreateErrorAsync(HttpStatusCode.Conflict, body);

        Assert.Equal("Логин уже занят.", error.Message);
        Assert.NotNull(error.Errors);
        Assert.Equal(new[] { "Другой текст" }, error.Errors!["login"]);
    }

    [Fact]
    public async Task GenericTitle_IsSkipped_AndFallbackMessageIsUsed()
    {
        const string body = """{"title":"Bad Request","status":400}""";

        var error = await CreateErrorAsync(HttpStatusCode.BadRequest, body);

        Assert.Equal("Проверьте введённые данные.", error.Message);
        Assert.Null(error.Errors);
    }

    [Fact]
    public async Task BrokenJson_ReturnsFallback_WithoutThrowing()
    {
        var error = await CreateErrorAsync(HttpStatusCode.BadRequest, "{ not json");

        Assert.Equal("Проверьте введённые данные.", error.Message);
        Assert.Null(error.Errors);
    }

    [Fact]
    public async Task EmptyBody_ReturnsFallback_WithoutErrors()
    {
        var error = await CreateErrorAsync(HttpStatusCode.NotFound, null);

        Assert.Equal("Запись не найдена.", error.Message);
        Assert.Null(error.Errors);
    }
}
