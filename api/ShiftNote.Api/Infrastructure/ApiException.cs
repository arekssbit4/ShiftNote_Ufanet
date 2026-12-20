namespace ShiftNote.Api.Infrastructure;

public sealed class ApiException : Exception
{
    public int StatusCode { get; }
    public string Title { get; }
    public string? Detail { get; }
    public IDictionary<string, string[]>? Errors { get; }

    public ApiException(int statusCode, string title, string? detail = null, IDictionary<string, string[]>? errors = null)
        : base(detail ?? title)
    {
        StatusCode = statusCode;
        Title = title;
        Detail = detail;
        Errors = errors;
    }

    public static ApiException Validation(IDictionary<string, string[]> errors) =>
        new(400, "Ошибка валидации", "Проверьте значения полей.", errors);

    public static ApiException Unauthorized(string detail) =>
        new(401, "Требуется авторизация", detail);

    public static ApiException NotFound() => NotFound("Заметка не найдена.");

    public static ApiException NotFound(string detail) =>
        new(404, "Ресурс не найден", detail);

    public static ApiException Conflict(string detail) =>
        new(409, "Конфликт", detail);
}
