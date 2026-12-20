using System.Text.Json;

namespace ShiftNote.Client;

public enum HostWindowAction
{
    None,
    Minimize,
    Maximize,
    Close
}

/// <summary>
/// Сообщения из WebView (протокол CONCEPT §7, шаг B): кнопки будущей кастомной titlebar
/// {type:'window', action:'minimize'|'maximize'|'close'} и сигнал смены темы из UI
/// {type:'theme', theme:'light'|'dark'|'system'}. Некорректный JSON игнорируется.
/// </summary>
internal readonly record struct HostWebMessage(
    HostWindowAction WindowAction,
    bool HasThemePreference,
    AppThemePreference ThemePreference)
{
    /// <summary>
    /// Разумный предел размера JSON-сообщения из WebView: протокол состоит из коротких объектов
    /// ({type:'theme',...} / {type:'window',action}), всё длиннее молча отбрасывается до парсинга.
    /// </summary>
    public const int MaxJsonLength = 4096;

    public static HostWebMessage None => new(HostWindowAction.None, false, AppThemePreference.Light);

    /// <summary>
    /// Проверяет, что сообщение пришло из доверенного документа WebView2 приложения: источник
    /// сообщения (<see cref="Microsoft.Web.WebView2.Core.CoreWebView2WebMessageReceivedEventArgs.Source"/>)
    /// должен быть абсолютным http/https URI, совпадающим с текущим top-level документом по схеме,
    /// хосту, порту и пути с query (сообщения из iframe/чужих страниц и about:blank отбрасываются).
    /// </summary>
    public static bool IsTrustedSource(string? messageSource, string? documentSource)
    {
        if (string.IsNullOrWhiteSpace(messageSource) || string.IsNullOrWhiteSpace(documentSource))
            return false;

        if (!Uri.TryCreate(messageSource, UriKind.Absolute, out var messageUri)
            || !Uri.TryCreate(documentSource, UriKind.Absolute, out var documentUri))
            return false;

        if (!IsAllowedScheme(messageUri) || !IsAllowedScheme(documentUri))
            return false;

        return Uri.Compare(messageUri, documentUri, UriComponents.SchemeAndServer, UriFormat.Unescaped, StringComparison.OrdinalIgnoreCase) == 0
            && Uri.Compare(messageUri, documentUri, UriComponents.PathAndQuery, UriFormat.Unescaped, StringComparison.Ordinal) == 0;
    }

    public static HostWebMessage Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json) || json.Length > MaxJsonLength)
            return None;

        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return None;
            if (!TryGetProperty(root, "type", out var typeElement) || typeElement.ValueKind != JsonValueKind.String)
                return None;

            var type = typeElement.GetString();
            if (string.Equals(type, "window", StringComparison.OrdinalIgnoreCase))
            {
                var action = HostWindowAction.None;
                if (TryGetProperty(root, "action", out var actionElement) && actionElement.ValueKind == JsonValueKind.String)
                    action = ParseWindowAction(actionElement.GetString());
                return new HostWebMessage(action, false, AppThemePreference.Light);
            }

            if (string.Equals(type, "theme", StringComparison.OrdinalIgnoreCase)
                && TryGetProperty(root, "theme", out var themeElement)
                && themeElement.ValueKind == JsonValueKind.String
                && AppThemePreferenceParser.TryParse(themeElement.GetString(), out var preference))
            {
                return new HostWebMessage(HostWindowAction.None, true, preference);
            }

            return None;
        }
        catch (JsonException)
        {
            return None;
        }
    }

    public static string FormatWindowState(bool maximized)
        => $"{{\"type\":\"windowState\",\"maximized\":{(maximized ? "true" : "false")}}}";

    private static bool IsAllowedScheme(Uri uri)
        => string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
           || string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase);

    private static HostWindowAction ParseWindowAction(string? action) => action?.Trim().ToLowerInvariant() switch
    {
        "minimize" => HostWindowAction.Minimize,
        "maximize" => HostWindowAction.Maximize,
        "close" => HostWindowAction.Close,
        _ => HostWindowAction.None
    };

    private static bool TryGetProperty(JsonElement root, string name, out JsonElement value)
    {
        foreach (var property in root.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                value = property.Value;
                return true;
            }
        }

        value = default;
        return false;
    }
}
