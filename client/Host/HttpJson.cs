using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace ShiftNote.Client;

internal static class HttpJson
{
    public const string OfflineMessage = "Нет связи с сервером. Проверьте подключение к сети.";
    public const string TimeoutMessage = "Сервер не отвечает. Попробуйте позже.";
    public const string InvalidResponseMessage = "Сервер вернул некорректный ответ.";
    public const string GenericValidationDetail = "Проверьте значения полей.";

    private static readonly string[] MessageProperties = { "message", "detail", "error", "title" };

    // Стабильный приоритет полевых ошибок для текста исключения: поля формы тега, затем остальные.
    private static readonly string[] FieldPriority = { "label", "color", "body" };

    private static readonly HashSet<string> GenericTitles = new(StringComparer.OrdinalIgnoreCase)
    {
        "Unauthorized", "Forbidden", "Not Found", "Bad Request", "Conflict",
        "Internal Server Error", "One or more validation errors occurred.",
        "Ошибка валидации"
    };

    public static readonly JsonSerializerOptions Options = CreateOptions();

    public static async Task<T> PostAsync<T>(HttpClient http, string relativeUrl, object body, CancellationToken cancellationToken)
    {
        using var request = CreateRequest(HttpMethod.Post, relativeUrl, body);
        using var response = await SendAsync(http, request, cancellationToken).ConfigureAwait(false);
        return await ReadAsync<T>(response, cancellationToken).ConfigureAwait(false);
    }

    public static async Task PostNoContentAsync(HttpClient http, string relativeUrl, object body, CancellationToken cancellationToken)
    {
        using var request = CreateRequest(HttpMethod.Post, relativeUrl, body);
        using var response = await SendAsync(http, request, cancellationToken).ConfigureAwait(false);
        await EnsureSuccessAsync(response, cancellationToken).ConfigureAwait(false);
    }

    public static HttpRequestMessage CreateRequest(HttpMethod method, string relativeUrl, object? body)
    {
        var request = new HttpRequestMessage(method, relativeUrl);
        if (body is not null)
            request.Content = JsonContent.Create(body, body.GetType(), options: Options);
        return request;
    }

    public static async Task<HttpResponseMessage> SendAsync(HttpClient http, HttpRequestMessage request, CancellationToken cancellationToken)
    {
        try
        {
            return await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (TaskCanceledException ex)
        {
            throw new ApiException((HttpStatusCode)0, TimeoutMessage, ex);
        }
        catch (HttpRequestException ex)
        {
            throw new ApiException((HttpStatusCode)0, OfflineMessage, ex);
        }
    }

    public static async Task<T> ReadAsync<T>(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        await EnsureSuccessAsync(response, cancellationToken).ConfigureAwait(false);
        try
        {
            var value = await response.Content.ReadFromJsonAsync<T>(Options, cancellationToken).ConfigureAwait(false);
            return value ?? throw new ApiException(HttpStatusCode.BadGateway, InvalidResponseMessage);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is JsonException or FormatException or NotSupportedException)
        {
            throw new ApiException(HttpStatusCode.BadGateway, InvalidResponseMessage, ex);
        }
        catch (HttpRequestException ex)
        {
            throw new ApiException((HttpStatusCode)0, OfflineMessage, ex);
        }
        catch (OperationCanceledException ex)
        {
            throw new ApiException((HttpStatusCode)0, TimeoutMessage, ex);
        }
    }

    public static async Task EnsureSuccessAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode)
            return;

        throw await CreateErrorAsync(response, cancellationToken).ConfigureAwait(false);
    }

    public static async Task<ApiException> CreateErrorAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        var payload = default(ProblemPayload);
        try
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            payload = ParseProblem(body);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException)
        {
        }

        var message = payload.Message ?? FallbackMessage(response.StatusCode);
        return new ApiException(response.StatusCode, message, errors: payload.Errors);
    }

    public static bool IsTransient(HttpStatusCode statusCode)
    {
        return statusCode == HttpStatusCode.RequestTimeout ||
               statusCode == HttpStatusCode.TooManyRequests ||
               statusCode >= HttpStatusCode.InternalServerError;
    }

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        options.Converters.Add(new UtcDateTimeOffsetConverter());
        return options;
    }

    // Разобранное тело problem+json: текст для Message и словарь errors по полям (null — если errors нет)
    private readonly record struct ProblemPayload(string? Message, IReadOnlyDictionary<string, string[]>? Errors);

    private static ProblemPayload ParseProblem(string? body)
    {
        if (string.IsNullOrWhiteSpace(body))
            return default;

        try
        {
            using var document = JsonDocument.Parse(body);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                return default;

            var root = document.RootElement;
            var errors = ExtractErrors(root);
            return new ProblemPayload(ExtractMessage(root, errors), errors);
        }
        catch (JsonException)
        {
            return default;
        }
    }

    // errors: объект «поле → массив строк»; значения trim, пустые и не-строки отбрасываются,
    // не-объект/не-массив игнорируются. Поля без единого сообщения в словарь не попадают.
    private static IReadOnlyDictionary<string, string[]>? ExtractErrors(JsonElement root)
    {
        if (!root.TryGetProperty("errors", out var errorsElement) || errorsElement.ValueKind != JsonValueKind.Object)
            return null;

        Dictionary<string, string[]>? result = null;
        foreach (var field in errorsElement.EnumerateObject())
        {
            if (field.Value.ValueKind != JsonValueKind.Array)
                continue;

            List<string>? messages = null;
            foreach (var item in field.Value.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.String)
                    continue;

                var text = item.GetString()?.Trim();
                if (string.IsNullOrEmpty(text))
                    continue;

                messages ??= new List<string>();
                messages.Add(text);
            }

            if (messages is null)
                continue;

            result ??= new Dictionary<string, string[]>(StringComparer.Ordinal);
            result[field.Name] = messages.ToArray();
        }

        return result;
    }

    // Приоритет текста: конкретные message/detail/error → конкретные errors → generic detail
    // («Проверьте значения полей.»). Generic title пропускается, как и раньше.
    private static string? ExtractMessage(JsonElement root, IReadOnlyDictionary<string, string[]>? errors)
    {
        string? genericDetail = null;

        foreach (var property in MessageProperties)
        {
            if (!root.TryGetProperty(property, out var value) || value.ValueKind != JsonValueKind.String)
                continue;

            var text = value.GetString()?.Trim();
            if (string.IsNullOrEmpty(text))
                continue;
            if (property == "title" && GenericTitles.Contains(text))
                continue;
            if (string.Equals(text, GenericValidationDetail, StringComparison.OrdinalIgnoreCase))
            {
                genericDetail ??= text;
                continue;
            }

            return text;
        }

        var fieldMessage = FirstFieldError(errors);
        return fieldMessage ?? genericDetail;
    }

    private static string? FirstFieldError(IReadOnlyDictionary<string, string[]>? errors)
    {
        if (errors is null || errors.Count == 0)
            return null;

        foreach (var field in FieldPriority)
        {
            var message = FindFieldMessage(errors, field);
            if (message is not null)
                return message;
        }

        foreach (var pair in errors)
        {
            if (IsPriorityField(pair.Key))
                continue;

            var message = FirstMessage(pair.Value);
            if (message is not null)
                return message;
        }

        return null;
    }

    private static bool IsPriorityField(string name)
    {
        foreach (var field in FieldPriority)
        {
            if (string.Equals(field, name, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    private static string? FindFieldMessage(IReadOnlyDictionary<string, string[]> errors, string field)
    {
        if (errors.TryGetValue(field, out var direct))
            return FirstMessage(direct);

        foreach (var pair in errors)
        {
            if (string.Equals(pair.Key, field, StringComparison.OrdinalIgnoreCase))
                return FirstMessage(pair.Value);
        }

        return null;
    }

    private static string? FirstMessage(string[]? values)
    {
        if (values is null)
            return null;

        foreach (var value in values)
        {
            var text = value?.Trim();
            if (!string.IsNullOrEmpty(text))
                return text;
        }

        return null;
    }

    private static string FallbackMessage(HttpStatusCode statusCode) => statusCode switch
    {
        HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity => "Проверьте введённые данные.",
        HttpStatusCode.Unauthorized => "Неверный логин или пароль.",
        HttpStatusCode.Forbidden => "Доступ запрещён.",
        HttpStatusCode.NotFound => "Запись не найдена.",
        HttpStatusCode.Conflict => "Такая запись уже существует.",
        HttpStatusCode.TooManyRequests => "Слишком много запросов. Попробуйте позже.",
        >= HttpStatusCode.InternalServerError => "Сервер временно недоступен. Попробуйте позже.",
        _ => "Не удалось выполнить запрос. Попробуйте ещё раз."
    };
}
