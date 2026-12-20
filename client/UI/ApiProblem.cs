using System.Net;
using System.Reflection;
using System.Text.Json;

namespace ShiftNote.UI;

/// <summary>
/// Сведения об ошибке API из problem+json, которые UI показывает пользователю.
/// Реализация на стороне Host (ApiException) позволяет передать errors по полям без ссылки UI на Host.
/// </summary>
public interface IApiProblemDetails
{
    HttpStatusCode StatusCode { get; }
    IReadOnlyDictionary<string, string[]>? Errors { get; }
}

/// <summary>
/// Разбор ошибок problem+json на стороне UI: errors по полям (label/color/...), HTTP-статус и понятный текст.
/// UI-проект не ссылается на Host, поэтому сведения читаются по цепочке: IApiProblemDetails →
/// одноимённые публичные свойства StatusCode/Errors исключения (ApiException) → JSON problem+json в Message.
/// </summary>
public static class ApiProblem
{
    private static readonly IReadOnlyDictionary<string, string[]> Empty =
        new Dictionary<string, string[]>(StringComparer.Ordinal);

    private static readonly string[] TagFieldOrder = { "label", "color", "body" };

    private static readonly HashSet<string> GenericMessages = new(StringComparer.OrdinalIgnoreCase)
    {
        "Проверьте значения полей.",
        "Ошибка валидации",
        "Проверьте введённые данные.",
        "Bad Request",
        "One or more validation errors occurred."
    };

    internal sealed record ProblemPayload(int? Status, IReadOnlyDictionary<string, string[]> Errors);

    public static HttpStatusCode? ReadStatus(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        if (exception is IApiProblemDetails details)
            return details.StatusCode;
        if (exception is HttpRequestException { StatusCode: { } httpStatus })
            return httpStatus;

        var fromProperty = ReadStatusCodeProperty(exception);
        if (fromProperty is not null)
            return fromProperty;

        var payload = ParseProblemJson(exception.Message);
        return payload?.Status is { } code ? (HttpStatusCode)code : null;
    }

    public static IReadOnlyDictionary<string, string[]> ReadErrors(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        if (exception is IApiProblemDetails { Errors: { Count: > 0 } detailsErrors })
            return detailsErrors;

        var fromProperty = ReadErrorsProperty(exception);
        if (fromProperty is { Count: > 0 })
            return fromProperty;

        return ParseProblemJson(exception.Message)?.Errors ?? Empty;
    }

    /// <summary>Первое непустое сообщение поля из errors (имя поля без учёта регистра) или null.</summary>
    public static string? FieldError(IReadOnlyDictionary<string, string[]>? errors, string field)
    {
        if (errors is null || errors.Count == 0 || string.IsNullOrWhiteSpace(field))
            return null;

        foreach (var pair in errors)
        {
            if (!string.Equals(pair.Key, field, StringComparison.OrdinalIgnoreCase))
                continue;
            if (pair.Value is null)
                continue;

            foreach (var value in pair.Value)
            {
                var text = value?.Trim();
                if (!string.IsNullOrEmpty(text))
                    return text;
            }
        }

        return null;
    }

    /// <summary>Точный текст ошибки создания тега: errors.label/errors.color, иначе — по статусу или сообщению.</summary>
    public static string DescribeTagCreateError(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        var status = ReadStatus(exception);
        if (status == HttpStatusCode.Unauthorized)
            return "Сессия истекла. Войдите снова.";

        var errors = ReadErrors(exception);
        if (errors.Count > 0)
        {
            var parts = new List<string>(4);
            foreach (var field in TagFieldOrder)
                AppendField(errors, field, parts);
            foreach (var pair in errors)
            {
                if (Array.IndexOf(TagFieldOrder, pair.Key) >= 0) continue;
                AppendValues(pair.Value, parts);
            }
            if (parts.Count > 0)
                return string.Join(" ", parts);
        }

        var message = exception.Message?.Trim();

        if (status == HttpStatusCode.BadRequest)
        {
            return exception is HttpRequestException || string.IsNullOrEmpty(message) || IsGenericMessage(message)
                ? "Не удалось создать тег: такое название уже есть или не подходит."
                : message;
        }

        if (status == HttpStatusCode.Conflict)
            return "Тег с таким названием уже есть.";

        if (exception is TaskCanceledException)
            return "Сервер не ответил. Проверьте подключение.";

        if (exception is HttpRequestException)
            return "Нет связи с сервером. Проверьте подключение.";

        return string.IsNullOrEmpty(message) ? "Не удалось создать тег." : message;
    }

    internal static ProblemPayload? ParseProblemJson(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;

        var trimmed = text.Trim();
        if (trimmed[0] != '{')
            return null;

        try
        {
            using var document = JsonDocument.Parse(trimmed);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return null;

            int? status = null;
            if (root.TryGetProperty("status", out var statusElement) &&
                statusElement.ValueKind == JsonValueKind.Number &&
                statusElement.TryGetInt32(out var code))
            {
                status = code;
            }

            var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
            if (root.TryGetProperty("errors", out var errorsElement) && errorsElement.ValueKind == JsonValueKind.Object)
            {
                foreach (var field in errorsElement.EnumerateObject())
                {
                    if (field.Value.ValueKind != JsonValueKind.Array)
                        continue;

                    var messages = new List<string>();
                    foreach (var item in field.Value.EnumerateArray())
                    {
                        if (item.ValueKind != JsonValueKind.String)
                            continue;
                        var value = item.GetString()?.Trim();
                        if (!string.IsNullOrEmpty(value))
                            messages.Add(value);
                    }

                    if (messages.Count > 0)
                        errors[field.Name] = messages.ToArray();
                }
            }

            return new ProblemPayload(status, errors);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static void AppendField(IReadOnlyDictionary<string, string[]> errors, string field, List<string> parts)
    {
        if (errors.TryGetValue(field, out var values))
            AppendValues(values, parts);
    }

    private static void AppendValues(string[]? values, List<string> parts)
    {
        if (values is null) return;
        foreach (var value in values)
        {
            var text = value?.Trim();
            if (!string.IsNullOrEmpty(text) && !parts.Contains(text, StringComparer.Ordinal))
                parts.Add(text);
        }
    }

    private static bool IsGenericMessage(string message) => GenericMessages.Contains(message);

    private static IReadOnlyDictionary<string, string[]>? ReadErrorsProperty(Exception exception)
    {
        var value = ReadPublicProperty(exception, "Errors");
        return value switch
        {
            IReadOnlyDictionary<string, string[]> readOnly => readOnly,
            IDictionary<string, string[]> dictionary => new Dictionary<string, string[]>(dictionary, StringComparer.Ordinal),
            IEnumerable<KeyValuePair<string, string[]>> pairs => ToDictionary(pairs),
            _ => null
        };
    }

    private static Dictionary<string, string[]> ToDictionary(IEnumerable<KeyValuePair<string, string[]>> pairs)
    {
        var result = new Dictionary<string, string[]>(StringComparer.Ordinal);
        foreach (var pair in pairs)
            result[pair.Key] = pair.Value;
        return result;
    }

    private static HttpStatusCode? ReadStatusCodeProperty(Exception exception)
    {
        return ReadPublicProperty(exception, "StatusCode") switch
        {
            HttpStatusCode status => status,
            int code => (HttpStatusCode)code,
            _ => null
        };
    }

    private static object? ReadPublicProperty(Exception exception, string name)
    {
        var property = exception.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
        if (property is null || property.GetIndexParameters().Length != 0)
            return null;

        try
        {
            return property.GetValue(exception);
        }
        catch
        {
            return null;
        }
    }
}
