using System.Text.Json;

namespace ShiftNote.Client;

public sealed class ApiOptions
{
    public const string EnvironmentVariable = "SHIFTNOTE_API_URL";
    public const string SettingsFileName = "appsettings.json";
    public const string DefaultBaseUrl = "http://localhost:5285/";

    public ApiOptions(Uri baseUri)
    {
        BaseUri = baseUri;
    }

    public Uri BaseUri { get; }

    public static ApiOptions Resolve()
    {
        var value = Environment.GetEnvironmentVariable(EnvironmentVariable);
        if (string.IsNullOrWhiteSpace(value))
            value = ReadSettingsFile();
        if (string.IsNullOrWhiteSpace(value))
            value = DefaultBaseUrl;

        return new ApiOptions(Normalize(value));
    }

    private static string? ReadSettingsFile()
    {
        var path = Path.Combine(AppContext.BaseDirectory, SettingsFileName);
        if (!File.Exists(path))
            return null;

        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            if (document.RootElement.ValueKind == JsonValueKind.Object &&
                document.RootElement.TryGetProperty("Api", out var api) &&
                api.ValueKind == JsonValueKind.Object &&
                api.TryGetProperty("BaseUrl", out var url) &&
                url.ValueKind == JsonValueKind.String)
            {
                return url.GetString();
            }
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException($"Файл {SettingsFileName} содержит некорректный JSON.", ex);
        }

        return null;
    }

    private static Uri Normalize(string value)
    {
        var text = value.Trim();
        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            throw new InvalidOperationException(
                $"Некорректный адрес API: \"{text}\". Задайте его в переменной {EnvironmentVariable} или в {SettingsFileName} (Api:BaseUrl).");
        }

        return uri.AbsoluteUri.EndsWith('/') ? uri : new Uri(uri.AbsoluteUri + "/");
    }
}
