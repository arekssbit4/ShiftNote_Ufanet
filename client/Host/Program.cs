using Microsoft.AspNetCore.Components.WebView.WindowsForms;
using Microsoft.Extensions.DependencyInjection;
using ShiftNote.UI;

namespace ShiftNote.Client;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();

        var services = new ServiceCollection();
        services.AddWindowsFormsBlazorWebView();
        services.AddSingleton(ApiOptions.Resolve());
        services.AddSingleton(sp => CreateHttpClient(sp.GetRequiredService<ApiOptions>()));
        services.AddSingleton<UiDispatcher>();
        services.AddSingleton<WebViewDataCleaner>();
        services.AddSingleton<ClientSession>();
        services.AddSingleton<IClientSession>(sp => sp.GetRequiredService<ClientSession>());
        services.AddSingleton<IShiftNoteApi, ShiftNoteApiClient>();
        services.AddSingleton<AppSettingsStore>();
        services.AddSingleton<IAppSettingsStore>(sp => sp.GetRequiredService<AppSettingsStore>());
        services.AddSingleton<INativeNotifications>(sp => new NativeNotifications(
            sp.GetRequiredService<UiDispatcher>(),
            sp.GetRequiredService<AppSettingsStore>()));
        services.AddSingleton<MainForm>();

        using var provider = services.BuildServiceProvider();

        // При старте сверяем HKCU\...\Run с settings.json: удаляем устаревшую запись при
        // выключенном автозапуске (в т.ч. если settings.json удалён/битый) и обновляем путь к exe.
        // Ошибки реестра внутри не роняют запуск приложения.
        provider.GetRequiredService<AppSettingsStore>().SyncAutostartOnStartup();

        Application.Run(provider.GetRequiredService<MainForm>());
    }

    private static HttpClient CreateHttpClient(ApiOptions options)
    {
        return new HttpClient
        {
            BaseAddress = options.BaseUri,
            Timeout = TimeSpan.FromSeconds(20)
        };
    }
}
