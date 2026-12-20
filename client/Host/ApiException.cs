using System.Net;
using ShiftNote.UI;

namespace ShiftNote.Client;

/// <summary>
/// Ошибка HTTP-запроса к API. Реализует <see cref="IApiProblemDetails"/>, чтобы UI мог показать
/// точные ошибки по полям из problem+json (errors.label/errors.color/...) без ссылки на Host.
/// </summary>
public sealed class ApiException : Exception, IApiProblemDetails
{
    public ApiException(
        HttpStatusCode statusCode,
        string message,
        Exception? innerException = null,
        IReadOnlyDictionary<string, string[]>? errors = null)
        : base(message, innerException)
    {
        StatusCode = statusCode;
        Errors = errors;
    }

    public HttpStatusCode StatusCode { get; }

    /// <summary>Ошибки по полям из problem+json (<c>errors</c>), пустые/битые значения отброшены; null — если errors нет.</summary>
    public IReadOnlyDictionary<string, string[]>? Errors { get; }

    public bool IsNetworkError => StatusCode == (HttpStatusCode)0;
}
