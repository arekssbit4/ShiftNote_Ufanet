using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using Microsoft.AspNetCore.Components.WebView.WindowsForms;
using Microsoft.Web.WebView2.Core;
using ShiftNote.UI;

namespace ShiftNote.Client;

public sealed class MainForm : Form
{
    private const int IdleCheckIntervalMs = 5000;
    private const int ToastTimeoutMs = 10000;
    private const int ToastTitleMaxLength = 63;
    private const int ToastBodyMaxLength = 255;
    private const int WmSettingChange = 0x001A;
    private const string ActivityScript = "window.__shiftnoteLastActivity || 0";
    private const string AppTitle = "ShiftNote — Уфанет";

    private readonly ClientSession _session;
    private readonly UiDispatcher _dispatcher;
    private readonly BlazorWebView _webView;
    private readonly System.Windows.Forms.Timer _idleTimer;
    private readonly IdleTracker _idle = new(TimeSpan.FromMinutes(AppSettingsStore.DefaultIdleLogoutMinutes));
    private readonly INativeNotifications _notifications;
    private readonly AppSettingsStore _settingsStore;
    private readonly NotifyIcon _trayIcon;
    private readonly ContextMenuStrip _trayMenu;
    private readonly Icon? _trayIconImage;
    private readonly ISystemThemeProbe _systemThemeProbe;
    private readonly DwmThemeStyler _themeStyler;
    private AppThemePreference _themePreference;
    private EffectiveTheme _effectiveTheme = EffectiveTheme.Light;
    private CoreWebView2? _webMessagesCore;
    private string? _themeScriptId;
    private AppThemePreference? _themeScriptPreference;
    private Task _themeScriptUpdate = Task.CompletedTask;
    private EffectiveTheme? _trayMenuTheme;
    private bool _idleLogoutEnabled = true;
    private bool _minimizeToTray = true;
    private bool _exiting;
    private long _lastActivityStamp;
    private int _autoLogoutRunning;

    public MainForm(
        IServiceProvider services,
        ClientSession session,
        UiDispatcher dispatcher,
        WebViewDataCleaner cleaner,
        INativeNotifications notifications,
        AppSettingsStore settingsStore)
    {
        _session = session;
        _dispatcher = dispatcher;
        _notifications = notifications;
        _settingsStore = settingsStore;
        _themePreference = settingsStore.Theme;
        _systemThemeProbe = new RegistrySystemThemeProbe();
        _themeStyler = new DwmThemeStyler(new NativeDwmApi());

        Text = AppTitle;
        Icon = AppIcon.Load(32);
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleDimensions = new SizeF(7F, 15F);
        AutoScaleMode = AutoScaleMode.Font;
        ClientSize = new Size(1280, 800);
        MinimumSize = new Size(1024, 640);

        _webView = new BlazorWebView
        {
            Dock = DockStyle.Fill,
            HostPage = Path.Combine(AppContext.BaseDirectory, "wwwroot", "index.html"),
            Services = services
        };
        _webView.RootComponents.Add<Home>("#app");
        _webView.BlazorWebViewInitialized += (_, _) => OnBlazorWebViewInitialized();

        Controls.Add(_webView);

        _trayMenu = new ContextMenuStrip();
        var openItem = new ToolStripMenuItem("Открыть ShiftNote");
        openItem.Click += (_, _) => ShowMainWindow();
        var exitItem = new ToolStripMenuItem("Выйти");
        exitItem.Click += (_, _) => ExitApplication();
        _trayMenu.Items.Add(openItem);
        _trayMenu.Items.Add(exitItem);

        _trayIconImage = AppIcon.Load(SystemInformation.SmallIconSize.Width);
        _trayIcon = new NotifyIcon
        {
            Icon = _trayIconImage ?? SystemIcons.Application,
            Text = AppTitle,
            ContextMenuStrip = _trayMenu,
            Visible = true
        };
        _trayIcon.DoubleClick += (_, _) => ShowMainWindow();
        _trayIcon.BalloonTipClicked += (_, _) => ShowMainWindow();

        dispatcher.Attach(this);
        cleaner.Attach(_webView);
        _session.Changed += OnSessionChanged;

        _idleTimer = new System.Windows.Forms.Timer { Interval = IdleCheckIntervalMs };
        _idleTimer.Tick += OnIdleTick;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        // Хэндл мог быть пересоздан: кэш DWM сбрасываем и применяем атрибуты заново
        _themeStyler.Reset();
        ApplyWindowTheme(force: true);
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        _idle.Touch();
        ApplySettings(_settingsStore.Current);
        _settingsStore.Changed += OnSettingsChanged;
        _idleTimer.Start();
    }

    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);

        // WM_SETTINGCHANGE приходит при смене системной темы Windows; при «Как в системе» переприменяем шапку
        if (m.Msg == WmSettingChange && _themePreference == AppThemePreference.System && !IsDisposed)
            ApplyWindowTheme();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        PostWindowState();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        // Закрытие крестиком при MinimizeToTray=true только прячет окно: напоминания и таймеры продолжают работать
        if (!_exiting && _minimizeToTray && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            HideToTray();
            return;
        }

        base.OnFormClosing(e);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _idleTimer.Stop();
        _idleTimer.Dispose();
        _session.Changed -= OnSessionChanged;
        _settingsStore.Changed -= OnSettingsChanged;
        if (_webMessagesCore is not null)
        {
            try
            {
                _webMessagesCore.WebMessageReceived -= OnWebMessageReceived;
            }
            catch
            {
                // WebView2 мог быть уже освобождён при закрытии окна
            }

            _webMessagesCore = null;
        }
        (_notifications as IDisposable)?.Dispose();
        _trayIcon.Visible = false;
        _trayIcon.Dispose();
        _trayMenu.Dispose();
        _trayIconImage?.Dispose();
        base.OnFormClosed(e);
    }

    internal void ShowToast(string title, string body)
    {
        if (IsDisposed)
            return;

        if (!_trayIcon.Visible)
            _trayIcon.Visible = true;

        var safeTitle = Truncate(string.IsNullOrWhiteSpace(title) ? AppTitle : title.Trim(), ToastTitleMaxLength);
        var safeBody = Truncate(body?.Trim() ?? string.Empty, ToastBodyMaxLength);

        try
        {
            // На Windows 10/11 ShowBalloonTip показывается как системный тост в Центре уведомлений
            _trayIcon.ShowBalloonTip(ToastTimeoutMs, safeTitle, safeBody, ToolTipIcon.Info);
        }
        catch
        {
            // сбой показа тоста не должен прерывать остальную обработку напоминания
        }
    }

    private void OnSettingsChanged(AppSettings settings)
    {
        _dispatcher.Post(() => ApplySettings(settings));
    }

    private void ApplySettings(AppSettings settings)
    {
        if (IsDisposed)
            return;

        _minimizeToTray = settings.MinimizeToTray;
        _idleLogoutEnabled = settings.IdleLogoutMinutes > 0;
        if (_idleLogoutEnabled)
            _idle.SetTimeout(TimeSpan.FromMinutes(settings.IdleLogoutMinutes));
        _idle.Touch();

        _trayIcon.Visible = true;
        _trayIcon.Text = AppTitle;

        // Тема окна следует за локальной настройкой theme (читается из AppSettingsStore)
        _themePreference = _settingsStore.Theme;
        ApplyWindowTheme();

        // Перерисовка состояния окна после смены настроек
        if (IsHandleCreated)
            Refresh();
    }

    private void ApplyWindowTheme(bool force = false)
    {
        if (IsDisposed)
            return;

        var systemUsesDark = _themePreference == AppThemePreference.System && _systemThemeProbe.IsDark();
        _effectiveTheme = WindowThemeResolver.Resolve(_themePreference, systemUsesDark);
        var palette = WindowThemePalette.For(_effectiveTheme);
        var backgroundColor = WindowThemePalette.ToColor(palette.BackgroundRgb);

        // Фон окна и контрола WebView под палитру темы: при ресайзе/до отрисовки страницы нет светлого просвета
        BackColor = backgroundColor;
        if (!_webView.IsDisposed)
            _webView.BackColor = backgroundColor;

        ApplyWebViewBackground(palette);
        ApplyTrayMenuTheme(palette);
        SyncThemeBootScript();

        if (IsHandleCreated)
            _themeStyler.Apply(Handle, _effectiveTheme, force);
    }

    private void ApplyTrayMenuTheme(WindowThemePalette palette)
    {
        // Цвета ContextMenuStrip применяются при следующем открытии меню; трей/автозапуск не затрагиваются
        if (_trayMenuTheme == palette.Theme)
            return;

        try
        {
            var background = WindowThemePalette.ToColor(palette.CaptionRgb);
            var foreground = WindowThemePalette.ToColor(palette.TextRgb);
            _trayMenu.Renderer = new ToolStripProfessionalRenderer(new TrayMenuColorTable(palette));
            _trayMenu.BackColor = background;
            _trayMenu.ForeColor = foreground;
            foreach (ToolStripItem item in _trayMenu.Items)
            {
                item.BackColor = background;
                item.ForeColor = foreground;
            }
            _trayMenu.Invalidate();
            _trayMenuTheme = palette.Theme;
        }
        catch
        {
            // оформление меню трея не должно ломать его работу
        }
    }

    private void ApplyWebViewBackground(WindowThemePalette palette)
    {
        try
        {
            var webView = _webView.IsDisposed ? null : _webView.WebView;
            if (webView is not null)
                webView.DefaultBackgroundColor = WindowThemePalette.ToColor(palette.BackgroundRgb);
        }
        catch
        {
            // до инициализации WebView2 свойство может быть недоступно; повторим в BlazorWebViewInitialized
        }
    }

    private void OnBlazorWebViewInitialized()
    {
        ApplyWebViewBackground(WindowThemePalette.For(_effectiveTheme));

        try
        {
            var core = _webView.IsDisposed ? null : _webView.WebView?.CoreWebView2;
            if (core is not null && !ReferenceEquals(core, _webMessagesCore))
            {
                _webMessagesCore = core;
                core.WebMessageReceived += OnWebMessageReceived;
                _themeScriptPreference = null;
                // Регистрация boot-скрипта инициируется здесь до старта навигации BlazorWebView,
                // но её завершение не ожидается (best-effort, см. SyncThemeBootScript)
                SyncThemeBootScript();
            }
        }
        catch
        {
            // без WebMessage-канала окно и трей продолжают работать как раньше
        }

        PostWindowState();
    }

    private void SyncThemeBootScript()
    {
        var core = _webMessagesCore;
        if (core is null || IsDisposed)
            return;

        var preference = _themePreference;
        if (_themeScriptPreference == preference)
            return;

        // Регистрация document-start скрипта — best-effort: AddScriptToExecuteOnDocumentCreatedAsync
        // вызывается синхронно до возврата из BlazorWebViewInitialized (навигацию BlazorWebView
        // запускает позже), но его завершение не ожидается — без блокировки UI-потока.
        // Гарантировать отсутствие светлого кадра при старте нельзя: если регистрация не успела
        // или упала, тема применится через ExecuteScriptAsync для текущего документа или из Home.razor.
        _themeScriptPreference = preference;
        _themeScriptUpdate = UpdateThemeBootScriptAsync(_themeScriptUpdate, core, preference);
    }

    private async Task UpdateThemeBootScriptAsync(Task previous, CoreWebView2 core, AppThemePreference preference)
    {
        // Обновления скрипта выполняем строго по очереди: предыдущую регистрацию/удаление не обгоняем
        try
        {
            await previous;
        }
        catch
        {
            // предыдущее обновление уже обработало свою ошибку
        }

        try
        {
            var oldId = _themeScriptId;
            var scriptId = await core.AddScriptToExecuteOnDocumentCreatedAsync(ThemeBootScript.Build(preference));
            _themeScriptId = scriptId;
            if (!string.IsNullOrEmpty(oldId) && !string.Equals(oldId, scriptId, StringComparison.Ordinal))
            {
                try
                {
                    core.RemoveScriptToExecuteOnDocumentCreated(oldId);
                }
                catch
                {
                    // старый скрипт безвреден и будет удалён вместе с WebView2
                }
            }

            // Если документ уже успел создаться до регистрации (или тема сменилась в рантайме) —
            // применяем data-theme к текущему документу сразу, не дожидаясь перезагрузки страницы
            try
            {
                if (!IsDisposed
                    && !string.IsNullOrEmpty(core.Source)
                    && !string.Equals(core.Source, "about:blank", StringComparison.OrdinalIgnoreCase))
                {
                    await core.ExecuteScriptAsync(ThemeBootScript.Build(preference));
                }
            }
            catch
            {
                // документ в процессе навигации/закрытия — сработает скрипт, зарегистрированный на document-start
            }
        }
        catch
        {
            // без boot-скрипта тема применится из Home.razor после старта Blazor; разрешаем повтор попытки
            if (_themeScriptPreference == preference)
                _themeScriptPreference = null;
        }
    }

    private void OnWebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (IsDisposed)
            return;

        string? json;
        string? source;
        try
        {
            json = e.WebMessageAsJson;
            source = e.Source;
        }
        catch
        {
            return;
        }

        // Лимит размера JSON до парсинга: протокол короткий, всё длиннее молча отбрасываем
        if (string.IsNullOrEmpty(json) || json.Length > HostWebMessage.MaxJsonLength)
            return;

        // Доверенный источник — только текущий документ приложения в этом WebView2 (не iframe/чужая страница)
        string? documentSource = null;
        try
        {
            documentSource = _webMessagesCore?.Source;
        }
        catch
        {
            // источник документа недоступен — считаем сообщение недоверенным
        }

        if (!HostWebMessage.IsTrustedSource(source, documentSource))
            return;

        HostWebMessage message;
        try
        {
            message = HostWebMessage.Parse(json);
        }
        catch
        {
            return;
        }

        switch (message.WindowAction)
        {
            case HostWindowAction.Minimize:
                WindowState = FormWindowState.Minimized;
                break;
            case HostWindowAction.Maximize:
                WindowState = WindowState == FormWindowState.Maximized
                    ? FormWindowState.Normal
                    : FormWindowState.Maximized;
                break;
            case HostWindowAction.Close:
                Close();
                break;
        }

        if (!message.HasThemePreference)
            return;

        _themePreference = message.ThemePreference;
        ApplyWindowTheme();
        PersistThemePreference(message.ThemePreference);
    }

    private async void PersistThemePreference(AppThemePreference preference)
    {
        try
        {
            await _settingsStore.SetThemeAsync(preference);
        }
        catch (Exception ex)
        {
            // Тема уже применена в текущей сессии, ошибка записи settings.json не должна ронять окно.
            // Известное ограничение: UI к этому моменту уже показал «Сохранено», после рестарта тема откатится.
            Trace.WriteLine($"ShiftNote: не удалось сохранить тему '{preference}' в settings.json: {ex.Message}");
        }
    }

    private void PostWindowState()
    {
        var core = _webMessagesCore;
        if (core is null || IsDisposed)
            return;

        try
        {
            core.PostWebMessageAsJson(HostWebMessage.FormatWindowState(WindowState == FormWindowState.Maximized));
        }
        catch
        {
            // окно/WebView2 закрываются — сообщение о состоянии не критично
        }
    }

    private void HideToTray()
    {
        Hide();
    }

    private void ShowMainWindow()
    {
        if (IsDisposed)
            return;

        if (WindowState == FormWindowState.Minimized)
            WindowState = FormWindowState.Normal;
        if (!Visible)
            Show();
        Activate();
        BringToFront();
    }

    private void ExitApplication()
    {
        _exiting = true;
        _trayIcon.Visible = false;
        Close();
        Application.Exit();
    }

    private void OnSessionChanged()
    {
        var state = _session.GetState();
        _idle.OnSessionChanged(state.Epoch, state.IsAuthenticated, state.UserId, state.Login);
    }

    private async void OnIdleTick(object? sender, EventArgs e)
    {
        try
        {
            await ReadWebViewActivityAsync();

            if (!_session.IsAuthenticated || !_idleLogoutEnabled || !_idle.IsExpired)
                return;

            if (Interlocked.Exchange(ref _autoLogoutRunning, 1) != 0)
                return;

            try
            {
                await _session.LogoutAsync();
            }
            finally
            {
                _idle.Touch();
                Interlocked.Exchange(ref _autoLogoutRunning, 0);
            }
        }
        catch
        {
            // сбой опроса активности не должен ронять окно: следующая проверка повторится через интервал
        }
    }

    // Активность внутри WebView считаем по отметке времени из host-page JS, не перехватывая ввод чужих окон.
    // Фоновые запросы, refresh токенов и напоминания таймер простоя не продлевают.
    private async Task ReadWebViewActivityAsync()
    {
        var core = _webView.IsDisposed ? null : _webView.WebView?.CoreWebView2;
        if (core is null)
            return;

        var result = await core.ExecuteScriptAsync(ActivityScript);
        var text = result?.Trim().Trim('"');
        if (long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var stamp) && stamp > _lastActivityStamp)
        {
            _lastActivityStamp = stamp;
            _idle.Touch();
        }
    }

    private static string Truncate(string text, int maxLength)
    {
        return text.Length <= maxLength ? text : text[..maxLength];
    }

    private sealed class TrayMenuColorTable : ProfessionalColorTable
    {
        private readonly WindowThemePalette _palette;

        public TrayMenuColorTable(WindowThemePalette palette)
        {
            _palette = palette;
        }

        private Color Background => WindowThemePalette.ToColor(_palette.CaptionRgb);
        private Color Border => WindowThemePalette.ToColor(_palette.BorderRgb);

        public override Color ToolStripDropDownBackground => Background;
        public override Color MenuBorder => Border;
        public override Color MenuItemBorder => Border;
        public override Color MenuItemSelected => Border;
        public override Color MenuItemSelectedGradientBegin => Border;
        public override Color MenuItemSelectedGradientEnd => Border;
        public override Color MenuItemPressedGradientBegin => Background;
        public override Color MenuItemPressedGradientEnd => Background;
        public override Color ImageMarginGradientBegin => Background;
        public override Color ImageMarginGradientMiddle => Background;
        public override Color ImageMarginGradientEnd => Background;
        public override Color SeparatorDark => Border;
        public override Color SeparatorLight => Border;
    }
}
