using Microsoft.AspNetCore.Components.WebView.WindowsForms;
using Microsoft.Web.WebView2.Core;

namespace ShiftNote.Client;

public sealed class WebViewDataCleaner
{
    private const string ClearStorageScript = "try { localStorage.clear(); sessionStorage.clear(); } catch (e) {}";

    private readonly UiDispatcher _dispatcher;
    private BlazorWebView? _webView;

    public WebViewDataCleaner(UiDispatcher dispatcher)
    {
        _dispatcher = dispatcher;
    }

    public void Attach(BlazorWebView webView)
    {
        _webView = webView;
    }

    public Task<bool> ClearAsync()
    {
        return _dispatcher.RunAsync(ClearOnUiThreadAsync);
    }

    private async Task<bool> ClearOnUiThreadAsync()
    {
        var webView = _webView;
        if (webView is null || webView.IsDisposed)
            return false;

        var core = webView.WebView?.CoreWebView2;
        if (core is null)
            return false;

        try
        {
            await core.ExecuteScriptAsync(ClearStorageScript);
            await core.Profile.ClearBrowsingDataAsync(CoreWebView2BrowsingDataKinds.AllProfile);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
