using Microsoft.JSInterop;

namespace ShiftNote.UI;

/// <summary>
/// Применяет тему к документу без перезапуска: выставляет data-theme и inline color-scheme на &lt;html&gt;
/// и сообщает Host (postMessage {type:'theme'}) для сохранения поля theme в settings.json и перекраски
/// шапки окна. CSS-токены переключаются сразу; для system тёмные токены включаются медиазапросом
/// prefers-color-scheme, а inline color-scheme='light dark' повторяет ThemeBootScript и не даёт
/// устаревшему стартовому значению остаться после смены темы.
/// Возвращает true, если JS подтвердил выполнение (или JS-рантайма нет вовсе — no-op для тестов/пререндера),
/// и false при сбое JS-вызова, чтобы UI не показывал ложное «Настройки сохранены».
/// </summary>
public static class ThemeApplier
{
    public static async Task<bool> ApplyAsync(IJSRuntime? js, string? preference)
    {
        if (js is null) return true;

        var theme = ThemePreference.ToAttributeValue(preference);
        var script =
            "(function(){document.documentElement.setAttribute('data-theme','" + theme + "');" +
            "try{document.documentElement.style.colorScheme='" +
            (theme == "light" ? "light" : theme == "dark" ? "dark" : "light dark") + "';}catch(e){}" +
            "try{if(window.chrome&&window.chrome.webview){window.chrome.webview.postMessage({type:'theme',theme:'" + theme + "'});}}catch(e){}})()";
        try
        {
            await js.InvokeVoidAsync("eval", script);
            return true;
        }
        catch (InvalidOperationException) { return false; }
        catch (OperationCanceledException) { return false; }
        catch (JSDisconnectedException) { return false; }
        catch (JSException) { return false; }
    }
}
