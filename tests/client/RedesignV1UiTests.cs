using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.JSInterop;
using ShiftNote.Shared;
using ShiftNote.UI;
using Xunit;

namespace ShiftNote.Client.Tests;

/// <summary>
/// Редизайн v1, этап 2 (CONCEPT.md §4, §9 п.7, §10): фокус-ловушка и Esc в модалках,
/// состояния error/alert/search, токены светлой/тёмной темы и расчётный контраст пар цветов.
/// Проверки статические/юнит, без WebView2: живой визуальный прогон — отдельно «не проверено».
/// </summary>
public sealed class RedesignV1UiTests
{
    private const string ModalId = "settings-modal";

    // --- Фокус-ловушка модалок (CONCEPT.md §9 п.7) -------------------------------------------------

    [Fact]
    public async Task ModalFocus_trap_script_focuses_dialog_traps_tab_forwards_escape_and_restores_focus()
    {
        var js = new RecordingJsRuntime();

        await ModalFocus.TrapAsync(js, ModalId);

        var (identifier, script) = Assert.Single(js.Calls);
        Assert.Equal("eval", identifier);
        Assert.Contains("var id = 'settings-modal';", script);
        Assert.Contains("document.getElementById(id)", script);
        Assert.Contains("window.__snModal", script);
        Assert.Contains("document.addEventListener('keydown', onKey, true)", script);
        // Фокус уходит внутрь диалога при открытии.
        Assert.Contains("el.focus({ preventScroll: true })", script);
        // Tab/Shift+Tab замыкаются на первом/последнем фокусируемом элементе.
        Assert.Contains("if (e.key !== 'Tab') return;", script);
        Assert.Contains("if (e.shiftKey)", script);
        Assert.Contains("e.preventDefault(); last.focus();", script);
        Assert.Contains("e.preventDefault(); first.focus();", script);
        Assert.Contains("document.activeElement", script);
        // Esc доходит до Blazor @onkeydown, даже если фокус оказался вне модалки.
        Assert.Contains("if (e.key === 'Escape')", script);
        Assert.Contains("new KeyboardEvent('keydown', { key: 'Escape', bubbles: true, cancelable: true })", script);
        Assert.Contains("el.dispatchEvent(", script);
        // Закрытие снимает слушатель и возвращает фокус на прежний элемент.
        Assert.Contains("document.removeEventListener('keydown', onKey, true)", script);
        Assert.Contains("document.contains(prev)", script);
        Assert.Contains("prev.focus()", script);
    }

    [Fact]
    public async Task ModalFocus_release_script_releases_only_matching_modal_and_escapes_id()
    {
        var js = new RecordingJsRuntime();

        await ModalFocus.ReleaseAsync(js, ModalId);
        await ModalFocus.TrapAsync(js, "a'b");

        Assert.Equal(2, js.Calls.Count);
        var release = js.Calls[0].Script;
        Assert.Contains("var id = 'settings-modal';", release);
        Assert.Contains("var api = window.__snModal;", release);
        Assert.Contains("if (!api || api.id !== id || !api.release) return;", release);
        Assert.Contains("api.release();", release);

        // Одинарная кавычка в id экранируется, скрипт остаётся валидным.
        Assert.Contains("var id = 'a\\'b';", js.Calls[1].Script);
    }

    [Fact]
    public async Task ModalFocus_is_noop_without_js_or_id_and_swallows_js_errors()
    {
        var js = new RecordingJsRuntime();
        await ModalFocus.TrapAsync(null, ModalId);
        await ModalFocus.TrapAsync(js, " ");
        await ModalFocus.TrapAsync(js, "");
        await ModalFocus.ReleaseAsync(null, ModalId);
        await ModalFocus.ReleaseAsync(js, null);
        Assert.Empty(js.Calls);

        var errors = new Exception[]
        {
            new InvalidOperationException("JS runtime disposed"),
            new OperationCanceledException("cancelled"),
            new JSDisconnectedException("disconnected"),
            new JSException("js error"),
        };
        foreach (var error in errors)
        {
            var failing = new RecordingJsRuntime { ThrowOnInvoke = error };
            await ModalFocus.TrapAsync(failing, ModalId);
            await ModalFocus.ReleaseAsync(failing, ModalId);
        }
    }

    [Fact]
    public void Modal_components_wire_trap_escape_and_release()
    {
        var settings = ReadUi("SettingsDialog.razor");
        Assert.Contains("id=\"@ModalFocus.SettingsModalId\"", settings);
        Assert.Contains("role=\"dialog\" aria-modal=\"true\" aria-labelledby=\"settings-title\" tabindex=\"-1\" @onkeydown=\"OnKeyDown\"", settings);
        Assert.Contains("await ModalFocus.TrapAsync(JS, ModalFocus.SettingsModalId);", settings);
        Assert.Contains("_ = ModalFocus.ReleaseAsync(JS, ModalFocus.SettingsModalId);", settings);
        Assert.Contains("if (e.Key == \"Escape\" && !_saving && !_disposed) await OnClose.InvokeAsync();", settings);

        var form = ReadUi("NoteForm.razor");
        Assert.Contains("id=\"@ModalFocus.NoteFormModalId\"", form);
        Assert.Contains("role=\"dialog\" aria-modal=\"true\" aria-labelledby=\"note-form-title\" tabindex=\"-1\" @onkeydown=\"OnKeyDown\"", form);
        Assert.Contains("await ModalFocus.TrapAsync(JS, ModalFocus.NoteFormModalId);", form);
        Assert.Contains("_ = ModalFocus.ReleaseAsync(JS, ModalFocus.NoteFormModalId);", form);
        Assert.Contains("if (e.Key == \"Escape\" && !_saving && !_disposed) await OnCancel.InvokeAsync();", form);

        var main = ReadUi("MainScreen.razor");
        Assert.Contains("id=\"@ModalFocus.DeleteModalId\"", main);
        Assert.Contains("role=\"alertdialog\" aria-modal=\"true\" aria-labelledby=\"delete-title\" tabindex=\"-1\" @onkeydown=\"OnDeleteKeyDown\"", main);
        Assert.Contains("await ModalFocus.TrapAsync(JS, ModalFocus.DeleteModalId);", main);
        Assert.Contains("_deleteFocusPending = true;", main);
        Assert.Contains("_ = ModalFocus.ReleaseAsync(JS, ModalFocus.DeleteModalId);", main);
        Assert.Contains("if (e.Key == \"Escape\" && !_deleting && !_disposed) CancelDelete();", main);

        // Ловушка ставится только на первом рендере (SettingsDialog/NoteForm), а не на каждом обновлении.
        Assert.Contains("if (firstRender)\n            await ModalFocus.TrapAsync(JS, ModalFocus.SettingsModalId);", settings.Replace("\r\n", "\n"));
        Assert.Contains("if (firstRender)\n            await ModalFocus.TrapAsync(JS, ModalFocus.NoteFormModalId);", form.Replace("\r\n", "\n"));
    }

    [Fact]
    public async Task SettingsDialog_and_NoteForm_trap_focus_on_first_render_and_release_on_dispose()
    {
        var settingsJs = new RecordingJsRuntime();
        var settings = new SettingsDialog();
        Inject(settings, "JS", settingsJs);
        await OnAfterRender(settings, true);
        await OnAfterRender(settings, false);
        var trap = Assert.Single(settingsJs.Calls);
        Assert.Equal("eval", trap.Identifier);
        Assert.Contains("var id = 'settings-modal';", trap.Script);
        settings.Dispose();
        Assert.Equal(2, settingsJs.Calls.Count);
        Assert.Contains("api.release();", settingsJs.Calls[1].Script);

        var formJs = new RecordingJsRuntime();
        var form = new NoteForm();
        Inject(form, "JS", formJs);
        await OnAfterRender(form, true);
        await OnAfterRender(form, false);
        var formTrap = Assert.Single(formJs.Calls);
        Assert.Contains("var id = 'note-form-modal';", formTrap.Script);
        form.Dispose();
        Assert.Equal(2, formJs.Calls.Count);
        Assert.Contains("api.release();", formJs.Calls[1].Script);
    }

    [Fact]
    public async Task MainScreen_delete_modal_traps_focus_on_open_and_releases_on_escape()
    {
        var js = new RecordingJsRuntime();
        var session = new FakeSession { IsAuthenticated = true };
        var screen = CreateScreen(new FakeApi(), session, js);
        try
        {
            CallVoid(screen, "AskDelete", TestHttp.Note(5));
            Assert.True(Field<bool>(screen, "_deleteFocusPending"));

            await OnAfterRender(screen, false);
            var trap = Assert.Single(js.Calls);
            Assert.Contains("var id = 'delete-modal';", trap.Script);
            Assert.False(Field<bool>(screen, "_deleteFocusPending"));
            Assert.NotNull(Field<NoteDto?>(screen, "_deleteTarget"));

            // Esc в модалке удаления закрывает её и снимает ловушку.
            CallKeyDown(screen, "OnDeleteKeyDown", "Escape");
            Assert.Null(Field<NoteDto?>(screen, "_deleteTarget"));
            Assert.Equal(2, js.Calls.Count);
            Assert.Contains("var id = 'delete-modal';", js.Calls[1].Script);
            Assert.Contains("api.release();", js.Calls[1].Script);

            // Повторный рендер без открытой модалки ловушку не ставит.
            await OnAfterRender(screen, false);
            Assert.Equal(2, js.Calls.Count);
        }
        finally
        {
            await screen.DisposeAsync();
        }
    }

    [Fact]
    public async Task MainScreen_clear_search_button_resets_query_reloads_and_is_guarded_after_dispose()
    {
        var api = new FakeApi();
        api.SetNotes(TestHttp.Note(1), TestHttp.Note(2));
        var session = new FakeSession { IsAuthenticated = true };
        var screen = CreateScreen(api, session, new RecordingJsRuntime());
        try
        {
            SetField(screen, "_search", "42");
            Assert.Null(Field<CancellationTokenSource?>(screen, "_searchDebounce"));

            await Call(screen, "ClearSearchAsync");

            Assert.Equal(string.Empty, Field<string>(screen, "_search"));
            Assert.Equal(2, api.GetCalls); // ReloadAsync: список по фильтру + все заметки
            Assert.Equal(2, Field<IReadOnlyList<NoteDto>>(screen, "_notes").Count);

            // Повторный клик при пустом поиске не дергает API.
            await Call(screen, "ClearSearchAsync");
            Assert.Equal(2, api.GetCalls);
        }
        finally
        {
            await screen.DisposeAsync();
        }

        await Call(screen, "ClearSearchAsync");
        Assert.Equal(2, api.GetCalls);
    }

    [Fact]
    public void MainScreen_clear_search_button_markup_is_wired()
    {
        var source = ReadUi("MainScreen.razor");
        Assert.Contains("class=\"search-clear\" aria-label=\"Очистить поиск\" title=\"Очистить поиск\" @onclick=\"ClearSearchAsync\"", source);
        Assert.Contains("@if (!string.IsNullOrEmpty(_search))", source);

        var css = ReadCss();
        var button = ExtractCssBlock(css, ".search-clear {");
        Assert.Contains("position: absolute;", button);
        Assert.Contains("width: 24px;", button);
        Assert.Contains("height: 24px;", button);
        Assert.Contains(".search-clear:hover {", css);
        Assert.Contains(".search-clear:active {", css);
        Assert.Contains(".search input {", css);
        Assert.Contains("padding: 0 36px 0 35px;", ExtractCssBlock(css, ".search input {"));
        // Нативная кнопка очистки скрыта, чтобы не дублировать свою.
        Assert.Contains(".search input::-webkit-search-cancel-button", css);
    }

    // --- Состояния компонентов по CONCEPT.md §4 ----------------------------------------------------

    [Fact]
    public void Redesign_v1_component_css_states_match_concept()
    {
        var css = ReadCss();

        // Скроллбары: 8px, радиус 4, thumb — border3.
        var scrollbar = ExtractCssBlock(css, "::-webkit-scrollbar {");
        Assert.Contains("width: 8px;", scrollbar);
        Assert.Contains("height: 8px;", scrollbar);
        var thumb = ExtractCssBlock(css, "::-webkit-scrollbar-thumb {");
        Assert.Contains("background: var(--border3);", thumb);
        Assert.Contains("border-radius: 4px;", thumb);
        Assert.Contains("background-clip: padding-box;", thumb);
        Assert.Contains("::-webkit-scrollbar-thumb:hover", css);

        // Активный фильтр тега: accentSoft + левая полоса 3px.
        var activeTag = ExtractCssBlock(css, ".tagrow.active {");
        Assert.Contains("background: var(--accent-soft);", activeTag);
        Assert.Contains("border-color: var(--accent-border);", activeTag);
        Assert.Contains("font-weight: 600;", activeTag);
        var stripe = ExtractCssBlock(css, ".tagrow.active::before {");
        Assert.Contains("width: 3px;", stripe);
        Assert.Contains("background: var(--accent);", stripe);
        Assert.Contains(".tagrow:active:not(.active) {", css);
        Assert.Contains(".frow:active:not(.active) {", css);

        // Чип тега: цвет текста — тег, смешанный с основным текстом (55%), рамка 22%, фон 11%.
        var chip = ExtractCssBlock(css, ".chip {");
        Assert.Contains("color: color-mix(in srgb, var(--tag-color, var(--text3)) 55%, var(--text));", chip);
        Assert.Contains("border: 1px solid color-mix(in srgb, var(--tag-color, var(--text3)) 22%, var(--surface));", chip);
        Assert.Contains("background: color-mix(in srgb, var(--tag-color, var(--text3)) 11%, var(--surface));", chip);

        // Поля с ошибкой: красная рамка + кольцо, ошибка поля с иконкой.
        var errorField = ExtractCssBlock(css, ".field.has-error input,");
        Assert.Contains("border-color: var(--red);", errorField);
        Assert.Contains("box-shadow: 0 0 0 2px color-mix(in srgb, var(--red) 16%, transparent);", errorField);
        Assert.Contains(".field.has-error input:focus,", css);
        // Те же правила распространяются на ввод тега и поле перезвона.
        Assert.Contains(".tag-create.has-error input,", css);
        Assert.Contains(".reminder-box.has-error .remind-pick input {", css);
        var fieldError = ExtractCssBlock(css, ".field-error::before {");
        Assert.Contains("background-color: var(--red);", fieldError);
        Assert.Contains("mask: url(\"data:image/svg+xml,", fieldError);
        Assert.Contains("-webkit-mask: url(\"data:image/svg+xml,", fieldError);

        // Alert: иконка 16px через mask-image для error/warn/success/info.
        var alert = ExtractCssBlock(css, ".alert::before {");
        Assert.Contains("width: 16px;", alert);
        Assert.Contains("height: 16px;", alert);
        Assert.Contains("background-color: currentColor;", alert);
        Assert.Contains("mask:", alert);
        Assert.Contains(".alert.error::before,", css);
        Assert.Contains(".alert.warn::before {", css);
        Assert.Contains(".alert.success::before {", css);
        Assert.Contains(".alert.info::before {", css);

        // Размеры из CONCEPT.md: textarea 108, note-card 16/20, state-block radius 16.
        var textarea = ExtractCssBlock(css, ".field textarea {");
        Assert.Contains("height: 108px;", textarea);
        Assert.Contains("min-height: 108px;", textarea);
        Assert.Contains("padding: 16px 20px;", ExtractCssBlock(css, ".note-card {"));
        Assert.Contains("border-radius: 16px;", ExtractCssBlock(css, ".state-block {"));

        // Фокус-кольцо заметное: вторая обводка цветом --focus-ring, а не 30% accent на фоне.
        var focusVisible = ExtractCssBlock(css, "a:focus-visible {");
        Assert.Contains("outline: none;", focusVisible);
        Assert.Contains("box-shadow: 0 0 0 2px var(--surface), 0 0 0 4px var(--focus-ring);", focusVisible);
        Assert.DoesNotContain("color-mix(in srgb, var(--accent) 30%, transparent)", css);

        // Токен --tag-text удалён: чип считается через color-mix от --tag-color.
        Assert.DoesNotContain("--tag-text", css);

        // Разметка ошибок и новых состояний в компонентах.
        var form = ReadUi("NoteForm.razor");
        Assert.Contains("class=\"field field-wide @(_tagError is not null || _tagsError is not null ? \"has-error\" : string.Empty)\"", form);
        Assert.Contains("class=\"tag-create @(_tagCreateError is not null ? \"has-error\" : string.Empty)\"", form);
        Assert.Contains("class=\"field field-wide @(_textError is not null ? \"has-error\" : string.Empty)\"", form);
        Assert.Contains("class=\"field field-wide reminder-box @(_remindError is not null ? \"has-error\" : string.Empty)\"", form);

        var settings = ReadUi("SettingsDialog.razor");
        Assert.Contains("class=\"field @(_lunchStartError is not null ? \"has-error\" : string.Empty)\"", settings);
        Assert.Contains("class=\"field @(_lunchEndError is not null ? \"has-error\" : string.Empty)\"", settings);
    }

    // --- Токены и расчётный контраст (CONCEPT.md §7, §10) ------------------------------------------

    [Fact]
    public void Redesign_v1_dark_theme_covers_all_color_tokens_and_matches_system_media()
    {
        var css = ReadCss();
        var light = ParseHexTokens(ExtractCssBlock(css, ":root {"));
        var dark = ParseHexTokens(ExtractCssBlock(css, ":root[data-theme=\"dark\"] {"));
        var media = ParseHexTokens(ExtractCssBlock(css, "@media (prefers-color-scheme: dark) {"));

        Assert.NotEmpty(light);
        // В тёмной теме задан каждый цветовой токен светлой — без пропусков и «просвечивающих» светлых значений.
        Assert.Equal(light.Keys.OrderBy(k => k, StringComparer.Ordinal), dark.Keys.OrderBy(k => k, StringComparer.Ordinal));
        Assert.Equal(Snapshot(dark), Snapshot(media));
        Assert.NotEqual(light["surface"], dark["surface"]);
        Assert.NotEqual(light["window"], dark["window"]);
        Assert.Contains("color-scheme: dark;", ExtractCssBlock(css, ":root[data-theme=\"dark\"] {"));

        // Все var(--...) в CSS объявлены в :root; динамические переменные приходят из разметки/JS.
        var root = ExtractCssBlock(css, ":root {");
        var defined = Regex.Matches(root, @"--[\w-]+\s*:")
            .Select(m => m.Value.Split(':')[0].Trim())
            .ToHashSet(StringComparer.Ordinal);
        var dynamicVars = new HashSet<string>(StringComparer.Ordinal) { "--tag-color", "--range-progress" };
        foreach (Match match in Regex.Matches(css, @"var\((--[\w-]+)"))
        {
            var name = match.Groups[1].Value;
            Assert.True(defined.Contains(name) || dynamicVars.Contains(name),
                $"CSS использует необъявленный токен {name}.");
        }
    }

    [Fact]
    public void Redesign_v1_token_contrast_is_calculated_and_meets_thresholds()
    {
        var css = ReadCss();
        var themes = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal)
        {
            ["light"] = ParseHexTokens(ExtractCssBlock(css, ":root {")),
            ["dark"] = ParseHexTokens(ExtractCssBlock(css, ":root[data-theme=\"dark\"] {")),
        };

        // Пороговые пары: основной текст 7:1, вторичный/третичный/приглушённый 4.5:1 (AA для мелкого текста).
        // Это расчёт по токенам (WCAG-формула), а не сертификат соответствия.
        var pairs = new (string Fg, string Bg, double Min)[]
        {
            ("text", "window", 7.0),
            ("text", "surface", 7.0),
            ("text", "surface2", 7.0),
            ("text2", "window", 7.0),
            ("text2", "surface", 7.0),
            ("text2", "surface2", 7.0),
            ("text3", "window", 4.5),
            ("text3", "surface", 4.5),
            ("text3", "surface2", 4.5),
            ("text3", "surface3", 4.5),
            ("text4", "window", 4.5),
            ("text4", "surface", 4.5),
            ("text4", "surface2", 4.5),
            ("text4", "surface3", 4.5),
            ("text4", "field", 4.5),
            ("text4", "auth-a", 4.5),
            ("text4", "auth-b", 4.5),
            // Фокус-кольцо — графика/индикатор, порог не ниже 3:1 к фону (WCAG non-text contrast).
            ("focus-ring", "window", 3.0),
            ("focus-ring", "surface", 3.0),
            ("focus-ring", "surface2", 3.0),
            ("focus-ring", "surface3", 3.0),
            ("accent-ink", "accent", 4.5),
            ("accent-ink", "accent-hover", 4.5),
            ("accent-ink", "accent-pressed", 4.5),
            ("accent-text", "accent-soft", 4.5), // CONCEPT.md §10
            ("accent-text", "surface", 4.5),
            ("green-text", "green-soft", 4.5),
            ("green-text", "surface", 4.5),
            ("red-text", "red-soft", 4.5),
            ("red-text", "surface", 4.5),
            ("amber-text", "amber-soft", 4.5),
            ("amber-text", "surface", 4.5),
            ("blue-text", "blue-soft", 4.5),
            ("blue-text", "surface", 4.5),
            ("danger-ink", "danger", 4.5),
            ("danger-ink", "danger-hover", 4.5),
            ("danger-ink", "danger-pressed", 4.5),
            // Акцентные/статусные заливки и иконки — это не текст, для них порог 3:1 (графика и контролы).
            ("accent", "surface", 3.0),
            ("green", "surface", 3.0),
            ("red", "surface", 3.0),
            ("amber", "surface", 3.0),
            ("blue", "surface", 3.0),
            ("pink", "surface", 3.0),
        };

        foreach (var (themeName, tokens) in themes)
        {
            foreach (var (fg, bg, min) in pairs)
            {
                Assert.True(tokens.ContainsKey(fg), $"{themeName}: нет токена --{fg}.");
                Assert.True(tokens.ContainsKey(bg), $"{themeName}: нет токена --{bg}.");
                var ratio = Contrast(tokens[fg], tokens[bg]);
                Assert.True(ratio >= min,
                    $"{themeName}: --{fg} на --{bg} = {ratio.ToString("0.00", CultureInfo.InvariantCulture)}:1, нужно не ниже {min.ToString("0.0", CultureInfo.InvariantCulture)}:1.");
            }
        }
    }

    // --- helpers -----------------------------------------------------------------------------------

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "client", "Host", "MainForm.cs")))
                return dir.FullName;
            dir = dir.Parent;
        }

        throw new InvalidOperationException("Не найден корень репозитория (client/Host/MainForm.cs) от " + AppContext.BaseDirectory);
    }

    private static string ReadUi(string fileName) => File.ReadAllText(Path.Combine(RepoRoot(), "client", "UI", fileName));

    private static string ReadCss() => ReadUi(Path.Combine("wwwroot", "css", "app.css"));

    private static string ExtractCssBlock(string css, string header)
    {
        var start = css.IndexOf(header, StringComparison.Ordinal);
        Assert.True(start >= 0, $"В app.css не найден блок '{header.TrimEnd(' ', '{')}'.");
        var open = css.IndexOf('{', start + header.Length - 1);
        Assert.True(open >= 0, $"У блока '{header.TrimEnd(' ', '{')}' нет открывающей скобки.");
        var depth = 0;
        for (var i = open; i < css.Length; i++)
        {
            if (css[i] == '{') depth++;
            else if (css[i] == '}' && --depth == 0)
                return css.Substring(open + 1, i - open - 1);
        }

        throw new InvalidOperationException($"Не найден конец блока '{header.TrimEnd(' ', '{')}'.");
    }

    private static Dictionary<string, string> ParseHexTokens(string block)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (Match m in Regex.Matches(block, @"--([\w-]+)\s*:\s*(#[0-9A-Fa-f]{6})\s*;"))
            map[m.Groups[1].Value] = m.Groups[2].Value;
        return map;
    }

    private static string Snapshot(Dictionary<string, string> tokens)
        => string.Join("\n", tokens.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => p.Key + "=" + p.Value));

    private static double Contrast(string fg, string bg)
    {
        var a = Luminance(fg);
        var b = Luminance(bg);
        var light = Math.Max(a, b);
        var dark = Math.Min(a, b);
        return (light + 0.05) / (dark + 0.05);
    }

    private static double Luminance(string hex)
    {
        var channels = new double[3];
        for (var i = 0; i < 3; i++)
        {
            var value = int.Parse(hex.AsSpan(1 + i * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture) / 255.0;
            channels[i] = value <= 0.03928 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
        }

        return 0.2126 * channels[0] + 0.7152 * channels[1] + 0.0722 * channels[2];
    }

    private static MainScreen CreateScreen(FakeApi api, FakeSession session, IJSRuntime js)
    {
        var screen = new MainScreen();
        Inject(screen, "Api", api);
        Inject(screen, "Native", new FakeNative());
        Inject(screen, "Session", session);
        Inject(screen, "JS", js);
        return screen;
    }

    private static Task OnAfterRender(object component, bool firstRender)
    {
        var method = component.GetType().GetMethod("OnAfterRenderAsync", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException($"Не найден OnAfterRenderAsync у {component.GetType().Name}");
        return (Task)method.Invoke(component, new object[] { firstRender })!;
    }

    private static void Inject(object component, string propertyName, object? value)
    {
        var property = component.GetType().GetProperty(propertyName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException($"Не найдено свойство {propertyName} у {component.GetType().Name}");
        property.SetValue(component, value);
    }

    private static T Field<T>(object component, string name)
    {
        var field = component.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException($"Не найдено поле {name} у {component.GetType().Name}");
        return (T)field.GetValue(component)!;
    }

    private static void SetField(object component, string name, object? value)
    {
        var field = component.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException($"Не найдено поле {name} у {component.GetType().Name}");
        field.SetValue(component, value);
    }

    private static Task Call(object component, string methodName, params object?[] args)
    {
        var method = component.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException($"Не найден метод {methodName} у {component.GetType().Name}");
        return (Task)method.Invoke(component, args)!;
    }

    private static void CallVoid(object component, string methodName, params object?[] args)
    {
        var method = component.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException($"Не найден метод {methodName} у {component.GetType().Name}");
        method.Invoke(component, args);
    }

    /// <summary>Вызывает @onkeydown-обработчик без прямой ссылки теста на Microsoft.AspNetCore.Components.Web.</summary>
    private static void CallKeyDown(object component, string methodName, string key)
    {
        var method = component.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException($"Не найден метод {methodName} у {component.GetType().Name}");
        var parameterType = method.GetParameters()[0].ParameterType;
        var args = Activator.CreateInstance(parameterType)!;
        parameterType.GetProperty("Key")!.SetValue(args, key);
        method.Invoke(component, new[] { args });
    }

    private sealed class RecordingJsRuntime : IJSRuntime
    {
        public List<(string Identifier, string Script)> Calls { get; } = new();

        public Exception? ThrowOnInvoke { get; set; }

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args)
            => InvokeAsync<TValue>(identifier, CancellationToken.None, args);

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (ThrowOnInvoke is not null)
                throw ThrowOnInvoke;
            Calls.Add((identifier, args is { Length: > 0 } ? args[0]?.ToString() ?? string.Empty : string.Empty));
            return ValueTask.FromResult(default(TValue)!);
        }
    }
}
