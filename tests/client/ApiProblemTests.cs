using System.Net;
using ShiftNote.UI;
using Xunit;

namespace ShiftNote.Client.Tests;

/// <summary>
/// P2-3: точный текст ошибки создания тега из problem+json (errors.label / errors.color)
/// и корректный fallback, когда UI доступны только статус/сообщение.
/// </summary>
public class ApiProblemTests
{
    private const string GenericDetail = "Проверьте значения полей.";

    private sealed class ProblemException : Exception, IApiProblemDetails
    {
        public ProblemException(HttpStatusCode status, string message, IReadOnlyDictionary<string, string[]>? errors = null)
            : base(message)
        {
            StatusCode = status;
            Errors = errors;
        }

        public HttpStatusCode StatusCode { get; }
        public IReadOnlyDictionary<string, string[]>? Errors { get; }
    }

    // Эмуляция ApiException из Host ПОСЛЕ добавления публичного свойства Errors —
    // без реализации интерфейса UI (UI не ссылается на Host).
    private sealed class DuckTypedApiException : Exception
    {
        public DuckTypedApiException(HttpStatusCode statusCode, string message, IReadOnlyDictionary<string, string[]>? errors = null)
            : base(message)
        {
            StatusCode = statusCode;
            Errors = errors;
        }

        public HttpStatusCode StatusCode { get; }
        public IReadOnlyDictionary<string, string[]>? Errors { get; }
    }

    private static Dictionary<string, string[]> Errors(string field, string message)
        => new(StringComparer.Ordinal) { [field] = new[] { message } };

    [Fact]
    public void Label_error_is_shown_verbatim_instead_of_generic_text()
    {
        var ex = new ProblemException(HttpStatusCode.BadRequest, GenericDetail,
            Errors("label", "Название тега — от 1 до 32 символов."));

        Assert.Equal("Название тега — от 1 до 32 символов.", ApiProblem.DescribeTagCreateError(ex));
    }

    [Fact]
    public void Duplicate_and_system_label_errors_are_shown_verbatim()
    {
        var duplicate = new ProblemException(HttpStatusCode.BadRequest, GenericDetail,
            Errors("label", "Тег с таким названием уже есть."));
        Assert.Equal("Тег с таким названием уже есть.", ApiProblem.DescribeTagCreateError(duplicate));

        var system = new ProblemException(HttpStatusCode.BadRequest, GenericDetail,
            Errors("label", "Такой системный тег уже существует."));
        Assert.Equal("Такой системный тег уже существует.", ApiProblem.DescribeTagCreateError(system));
    }

    [Fact]
    public void Color_error_is_shown_and_label_comes_first_when_both_fields_fail()
    {
        var colorOnly = new ProblemException(HttpStatusCode.BadRequest, GenericDetail,
            Errors("color", "Цвет — в формате #RRGGBB."));
        Assert.Equal("Цвет — в формате #RRGGBB.", ApiProblem.DescribeTagCreateError(colorOnly));

        var both = new ProblemException(HttpStatusCode.BadRequest, GenericDetail,
            new Dictionary<string, string[]>
            {
                ["color"] = new[] { "Цвет — в формате #RRGGBB." },
                ["label"] = new[] { "Такой системный тег уже существует." }
            });
        Assert.Equal(
            "Такой системный тег уже существует. Цвет — в формате #RRGGBB.",
            ApiProblem.DescribeTagCreateError(both));
    }

    [Fact]
    public void Duck_typed_Errors_and_StatusCode_properties_are_supported()
    {
        var ex = new DuckTypedApiException(HttpStatusCode.BadRequest, GenericDetail,
            Errors("label", "Тег с таким названием уже есть."));

        Assert.Equal(HttpStatusCode.BadRequest, ApiProblem.ReadStatus(ex));
        Assert.Equal(new[] { "Тег с таким названием уже есть." }, ApiProblem.ReadErrors(ex)["label"]);
        Assert.Equal("Тег с таким названием уже есть.", ApiProblem.DescribeTagCreateError(ex));
    }

    [Fact]
    public void Problem_json_body_in_message_is_parsed_when_no_Errors_property_exists()
    {
        const string json = """
            {"type":"https://tools.ietf.org/html/rfc9110#section-15.5.1","title":"Ошибка валидации","status":400,
             "detail":"Проверьте значения полей.","errors":{"color":["Цвет — в формате #RRGGBB."]}}
            """;
        var ex = new Exception(json);

        Assert.Equal(HttpStatusCode.BadRequest, ApiProblem.ReadStatus(ex));
        Assert.Equal(new[] { "Цвет — в формате #RRGGBB." }, ApiProblem.ReadErrors(ex)["color"]);
        Assert.Equal("Цвет — в формате #RRGGBB.", ApiProblem.DescribeTagCreateError(ex));
    }

    [Fact]
    public void Broken_json_in_message_does_not_throw()
    {
        var ex = new Exception("{ not json");

        Assert.Null(ApiProblem.ReadStatus(ex));
        Assert.Empty(ApiProblem.ReadErrors(ex));
        Assert.Equal("{ not json", ApiProblem.DescribeTagCreateError(ex));
    }

    [Fact]
    public void Generic_validation_detail_is_not_shown_when_field_errors_are_unavailable()
    {
        // Текущее состояние Host: ApiException(400, "Проверьте значения полей.") без errors.
        var ex = new DuckTypedApiException(HttpStatusCode.BadRequest, GenericDetail);

        Assert.Empty(ApiProblem.ReadErrors(ex));
        Assert.Equal(
            "Не удалось создать тег: такое название уже есть или не подходит.",
            ApiProblem.DescribeTagCreateError(ex));
    }

    [Fact]
    public void Specific_server_message_for_400_is_shown_when_it_is_not_generic()
    {
        // Если Host начнёт отдавать текст errors в Message — UI покажет его и без разбора Errors.
        var ex = new DuckTypedApiException(HttpStatusCode.BadRequest, "Тег с таким названием уже есть.");

        Assert.Equal("Тег с таким названием уже есть.", ApiProblem.DescribeTagCreateError(ex));
    }

    [Fact]
    public void Status_and_transport_errors_map_to_readable_messages()
    {
        Assert.Equal("Сессия истекла. Войдите снова.",
            ApiProblem.DescribeTagCreateError(new DuckTypedApiException(HttpStatusCode.Unauthorized, "Требуется вход в систему.")));
        Assert.Equal("Тег с таким названием уже есть.",
            ApiProblem.DescribeTagCreateError(new HttpRequestException("conflict", null, HttpStatusCode.Conflict)));
        Assert.Equal("Не удалось создать тег: такое название уже есть или не подходит.",
            ApiProblem.DescribeTagCreateError(new HttpRequestException("bad request", null, HttpStatusCode.BadRequest)));
        Assert.Equal("Сервер не ответил. Проверьте подключение.",
            ApiProblem.DescribeTagCreateError(new TaskCanceledException()));
        Assert.Equal("Нет связи с сервером. Проверьте подключение.",
            ApiProblem.DescribeTagCreateError(new HttpRequestException("connection refused")));
        Assert.Equal("Сервер временно недоступен. Попробуйте позже.",
            ApiProblem.DescribeTagCreateError(new DuckTypedApiException(HttpStatusCode.InternalServerError, "Сервер временно недоступен. Попробуйте позже.")));
        Assert.Equal("Не удалось создать тег.",
            ApiProblem.DescribeTagCreateError(new DuckTypedApiException(HttpStatusCode.InternalServerError, "")));
    }
}
