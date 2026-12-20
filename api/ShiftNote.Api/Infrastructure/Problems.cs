using Microsoft.AspNetCore.Mvc;

namespace ShiftNote.Api.Infrastructure;

public static class Problems
{
    public static Task WriteAsync(HttpResponse response, int statusCode, string title, string? detail = null, IDictionary<string, string[]>? errors = null)
    {
        response.StatusCode = statusCode;
        response.ContentType = "application/problem+json";
        object payload = errors is { Count: > 0 }
            ? new HttpValidationProblemDetails(errors) { Status = statusCode, Title = title, Detail = detail }
            : new ProblemDetails { Status = statusCode, Title = title, Detail = detail };
        return response.WriteAsJsonAsync(payload, options: null, contentType: "application/problem+json");
    }
}
