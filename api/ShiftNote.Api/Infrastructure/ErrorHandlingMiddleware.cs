using System.Text.Json;

namespace ShiftNote.Api.Infrastructure;

public sealed class ErrorHandlingMiddleware(RequestDelegate next, ILogger<ErrorHandlingMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await next(context);

            // Minimal API при не-JSON Content-Type отвечает 415 с пустым телом, не бросая исключение
            // (например, PUT /api/me/schedule с text/plain). Приводим такой ответ к общему формату problem+json.
            if (context.Response.StatusCode == StatusCodes.Status415UnsupportedMediaType && !context.Response.HasStarted)
            {
                await Problems.WriteAsync(context.Response, StatusCodes.Status415UnsupportedMediaType,
                    "Неподдерживаемый тип содержимого", "Ожидается Content-Type: application/json.");
            }
        }
        catch (ApiException ex) when (!context.Response.HasStarted)
        {
            await Problems.WriteAsync(context.Response, ex.StatusCode, ex.Title, ex.Detail, ex.Errors);
        }
        catch (Exception ex) when (ex is BadHttpRequestException or JsonException && !context.Response.HasStarted)
        {
            await Problems.WriteAsync(context.Response, StatusCodes.Status400BadRequest, "Некорректный запрос", "Тело запроса не соответствует ожидаемому формату.");
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
        }
        catch (Exception ex) when (!context.Response.HasStarted)
        {
            logger.LogError(ex, "Необработанная ошибка при обработке {Path}", context.Request.Path);
            await Problems.WriteAsync(context.Response, StatusCodes.Status500InternalServerError, "Внутренняя ошибка сервера", "Не удалось выполнить запрос.");
        }
    }
}
