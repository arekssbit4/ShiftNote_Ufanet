namespace ShiftNote.Client;

/// <summary>
/// Скрипт темы, который WebView2 выполняет на document-start (AddScriptToExecuteOnDocumentCreatedAsync):
/// выставляет data-theme на &lt;html&gt; и color-scheme до запуска Blazor. В скрипт попадает только
/// токен из whitelist light/dark/system (ThemeBootScript.ResolveToken), пользовательские строки
/// не интерполируются; неизвестное значение enum → system. Для system data-theme="system" +
/// color-scheme:light dark — дальше тему выбирает prefers-color-scheme (CSS app.css и движок WebView2/Windows).
/// Регистрация best-effort: её завершение в Host не ожидается, поэтому отсутствие светлого кадра
/// при старте не гарантируется (тема дополнительно применяется через ExecuteScriptAsync и из Home.razor).
/// </summary>
internal static class ThemeBootScript
{
    // Явный whitelist для boot-скрипта: неизвестное значение enum → system (следовать теме ОС),
    // не фиксируем случайный светлый/тёмный токен.
    public static string ResolveToken(AppThemePreference preference) => preference switch
    {
        AppThemePreference.Light => AppThemePreferenceParser.LightToken,
        AppThemePreference.Dark => AppThemePreferenceParser.DarkToken,
        AppThemePreference.System => AppThemePreferenceParser.SystemToken,
        _ => AppThemePreferenceParser.SystemToken
    };

    public static string Build(AppThemePreference preference)
    {
        var token = ResolveToken(preference);
        // Защита от неизвестного значения enum: в скрипт допускаются только три токена
        if (token is not (AppThemePreferenceParser.LightToken
            or AppThemePreferenceParser.DarkToken
            or AppThemePreferenceParser.SystemToken))
        {
            token = AppThemePreferenceParser.SystemToken;
        }

        // documentElement на document-start может быть ещё не создан — ждём его появления
        // через MutationObserver (до парсинга остального документа) и DOMContentLoaded как fallback.
        return
            "(function(){" +
            "try{" +
            "var p='" + token + "';" +
            "if(p!=='light'&&p!=='dark'&&p!=='system'){p='system';}" +
            "function apply(){" +
            "var root=document.documentElement;" +
            "if(!root){return false;}" +
            "root.setAttribute('data-theme',p);" +
            "try{root.style.colorScheme=p==='light'?'light':(p==='dark'?'dark':'light dark');}catch(e){}" +
            "return true;" +
            "}" +
            "if(apply()){return;}" +
            "if(typeof MutationObserver==='function'){" +
            "var observer=new MutationObserver(function(){if(apply()){observer.disconnect();}});" +
            "observer.observe(document,{childList:true,subtree:true});" +
            "}" +
            "document.addEventListener('DOMContentLoaded',function(){apply();}, {once:true});" +
            "}catch(e){}" +
            "})();";
    }
}
