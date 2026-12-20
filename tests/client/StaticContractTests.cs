using System.Reflection;
using ShiftNote.Client;
using ShiftNote.Shared;
using ShiftNote.UI;
using Xunit;

namespace ShiftNote.Client.Tests;

/// <summary>
/// Статические контракты приёмки v0.2, которые нельзя проверить без native-окна (WebView2/WinForms):
/// форма DTO и интерфейсов v0.2, реализация IDisposable/IAsyncDisposable у Blazor-компонентов,
/// отсутствие сброса idle-таймера на session Changed, брендинг и обязательные элементы UI.
/// Это не E2E-замена: поведение окна/звука/топмоста/Windows-тоста/трея фиксируется как НЕ ПРОВЕРЕНО отдельно.
/// </summary>
public class StaticContractTests
{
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

    private static string ReadHost(string fileName) => File.ReadAllText(Path.Combine(RepoRoot(), "client", "Host", fileName));

    private static string ExtractMethodBody(string source, string signature)
    {
        var start = source.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(start >= 0, $"В исходнике не найден метод '{signature}' — обновите статический контракт.");
        var open = source.IndexOf('{', start);
        Assert.True(open >= 0, $"Не найдено тело метода '{signature}'.");
        var depth = 0;
        for (var i = open; i < source.Length; i++)
        {
            if (source[i] == '{') depth++;
            else if (source[i] == '}' && --depth == 0)
                return source.Substring(open, i - open + 1);
        }

        throw new InvalidOperationException($"Не найден конец тела метода '{signature}'.");
    }

    private static string[] PublicPropertyNames(Type type)
        => type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Select(p => p.Name)
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToArray();

    private static void AssertMethod(Type type, string name, Type returnType, params Type[] parameterTypes)
    {
        var method = type.GetMethod(name, parameterTypes);
        Assert.True(method is not null,
            $"{type.Name}.{name}({string.Join(", ", parameterTypes.Select(p => p.Name))}) не найден — контракт v0.2 нарушен.");
        Assert.Equal(returnType, method!.ReturnType);
    }

    // --- Контракт DTO/интерфейсов v0.2 -------------------------------------------------------------

    [Fact]
    public void NoteDto_v02_has_int_ticket_no_and_no_subscriber_fields()
    {
        var names = PublicPropertyNames(typeof(NoteDto));
        Assert.Equal(
            new[] { "CbState", "CreatedAt", "Id", "IsOverdue", "RemindAt", "Status", "Tag", "Text", "TicketNo", "UpdatedAt" },
            names);
        Assert.Equal(typeof(int), typeof(NoteDto).GetProperty("TicketNo")!.PropertyType);
        Assert.Null(typeof(NoteDto).GetProperty("SubscriberName"));
        Assert.Null(typeof(NoteDto).GetProperty("Phone"));
        Assert.Null(typeof(NoteDto).GetProperty("TicketNoString"));
    }

    [Fact]
    public void NoteWriteRequest_has_only_text_tag_remind_at()
    {
        var names = PublicPropertyNames(typeof(NoteWriteRequest));
        Assert.Equal(new[] { "RemindAt", "Tag", "Text" }, names);
        Assert.Null(typeof(NoteWriteRequest).GetProperty("SubscriberName"));
        Assert.Null(typeof(NoteWriteRequest).GetProperty("Phone"));
        Assert.Null(typeof(NoteWriteRequest).GetProperty("Status"));
        Assert.Null(typeof(NoteWriteRequest).GetProperty("TicketNo"));
    }

    [Fact]
    public void Tag_and_status_contracts_have_v02_shape()
    {
        Assert.Equal(new[] { "Color", "IsSystem", "Key", "Label" }, PublicPropertyNames(typeof(TagDto)));
        Assert.Equal(new[] { "Color", "Label" }, PublicPropertyNames(typeof(TagCreateRequest)));
        Assert.Equal(new[] { "Status" }, PublicPropertyNames(typeof(NoteStatusRequest)));
        Assert.Equal(new[] { "Body", "Title" }, PublicPropertyNames(typeof(ReminderNotification)));
        Assert.Equal(
            new[] { "AutostartEnabled", "IdleLogoutMinutes", "MinimizeToTray", "SoundEnabled", "WindowsToastEnabled" },
            PublicPropertyNames(typeof(AppSettings)));
    }

    [Fact]
    public void Api_and_settings_interfaces_declare_v02_methods()
    {
        AssertMethod(typeof(IShiftNoteApi), "UpdateStatusAsync", typeof(Task<NoteDto>), typeof(int), typeof(NoteStatusRequest), typeof(CancellationToken));
        AssertMethod(typeof(IShiftNoteApi), "GetTagsAsync", typeof(Task<IReadOnlyList<TagDto>>), typeof(CancellationToken));
        AssertMethod(typeof(IShiftNoteApi), "CreateTagAsync", typeof(Task<TagDto>), typeof(TagCreateRequest), typeof(CancellationToken));
        AssertMethod(typeof(IShiftNoteApi), "SaveNoteAsync", typeof(Task<NoteDto>), typeof(int?), typeof(NoteWriteRequest), typeof(CancellationToken));
        AssertMethod(typeof(INativeNotifications), "ShowReminderAsync", typeof(Task), typeof(ReminderNotification));
        AssertMethod(typeof(INativeNotifications), "SetSoundVolume", typeof(void), typeof(int));
        AssertMethod(typeof(IAppSettingsStore), "GetAsync", typeof(Task<AppSettings>), typeof(CancellationToken));
        AssertMethod(typeof(IAppSettingsStore), "SaveAsync", typeof(Task), typeof(AppSettings), typeof(CancellationToken));
        AssertMethod(typeof(IAppSettingsStore), "PlayTestSoundAsync", typeof(Task), typeof(int), typeof(CancellationToken));

        Assert.True(typeof(IShiftNoteApi).IsAssignableFrom(typeof(ShiftNoteApiClient)));
        Assert.True(typeof(IClientSession).IsAssignableFrom(typeof(ClientSession)));
        Assert.True(typeof(IAppSettingsStore).IsAssignableFrom(typeof(AppSettingsStore)));

        var native = typeof(ClientSession).Assembly.GetType("ShiftNote.Client.NativeNotifications");
        Assert.NotNull(native);
        Assert.True(typeof(INativeNotifications).IsAssignableFrom(native));
    }

    // --- Lifecycle / гонки --------------------------------------------------------------------------

    [Fact]
    public void MainScreen_implements_IAsyncDisposable_and_unsubscribes_planner()
    {
        Assert.True(typeof(IAsyncDisposable).IsAssignableFrom(typeof(MainScreen)));

        var source = ReadUi("MainScreen.razor");
        var dispose = ExtractMethodBody(source, "public async ValueTask DisposeAsync()");
        Assert.Contains("DetachPlanner()", dispose);
        Assert.Contains("planner.DisposeAsync", dispose);

        // Отписка от planner.Changed должна происходить синхронно до ожидания DisposeAsync.
        var detach = ExtractMethodBody(source, "private ReminderPlanner? DetachPlanner()");
        Assert.Contains("planner.Changed -= OnPlannerChanged", detach);
    }

    [Fact]
    public void Home_must_implement_IDisposable_because_it_subscribes_to_session_changed()
    {
        var type = typeof(Home);
        var hasDisposeMethod = type.GetMethod("Dispose", BindingFlags.Public | BindingFlags.Instance) is not null;
        Assert.True(hasDisposeMethod, "Home должен объявлять Dispose().");
        Assert.True(typeof(IDisposable).IsAssignableFrom(type),
            "Home.razor не реализует IDisposable (@implements IDisposable отсутствует): Blazor не вызовет Dispose, подписка на Session.Changed утечёт.");
    }

    [Fact]
    public void SettingsDialog_cancels_pending_operations_on_dispose()
    {
        Assert.True(typeof(IDisposable).IsAssignableFrom(typeof(SettingsDialog)));
        var source = ReadUi("SettingsDialog.razor");
        var body = ExtractMethodBody(source, "public void Dispose()");
        Assert.Contains("_cts.Cancel()", body);
    }

    [Fact]
    public void MainForm_must_not_reset_idle_timer_on_session_changed()
    {
        var source = ReadHost("MainForm.cs");
        var handler = ExtractMethodBody(source, "void OnSessionChanged()");

        // Требование приёмки: idle-таймер продлевается только активностью пользователя/новым входом.
        // OnSessionChanged передаёт поколение в IdleTracker, а не сбрасывает _lastActivityUtc/Touch напрямую.
        Assert.DoesNotContain("_lastActivityUtc", handler);
        Assert.DoesNotContain("_idle.Touch()", handler);
        Assert.Contains("_idle.OnSessionChanged", handler);
    }

    // --- v0.2 UI и оболочка ------------------------------------------------------------------------

    [Fact]
    public void NoteForm_v02_has_no_subscriber_phone_or_status_and_creates_custom_tags()
    {
        var source = ReadUi("NoteForm.razor");

        Assert.DoesNotContain("Имя абонента", source);
        Assert.DoesNotContain("Телефон", source);
        Assert.DoesNotContain("SubscriberName", source);
        Assert.DoesNotContain("Phone", source);
        Assert.DoesNotContain("nf-status", source);

        Assert.Contains("№ заявки присваивается автоматически", source);
        Assert.Contains("NoteFormat.TicketLabel(Existing.TicketNo)", source);
        // При правке номер заявки показывается только для чтения (docs/full-plan.md §5.6.4), без поля ввода.
        Assert.Contains("value=\"@NoteFormat.TicketLabel(Existing.TicketNo)\" readonly", source);
        Assert.DoesNotContain("@bind=\"_ticket", source);
        Assert.Contains("+ Свой тег", source);
        Assert.Contains("GetTagsAsync", source);
        Assert.Contains("CreateTagAsync", source);
        Assert.Contains("new TagCreateRequest(", source);
        // P2-2: перезвон предзаполняется/отправляется через NoteFormPolicy (pending + missed), legacy-missed предупреждает.
        Assert.Contains("NoteFormPolicy.InitialRemindLocal(note)", source);
        Assert.Contains("NoteFormPolicy.IsMissedWithoutTime(note)", source);
        Assert.Contains("NoteFormPolicy.LegacyMissedWarning", source);
        Assert.Contains("NoteFormPolicy.BuildWriteRequest(_text, _tag, _remindEnabled, _remindLocal)", source);
        // P2-3: ошибка создания тега разбирается из problem+json (errors.label / errors.color) на стороне UI.
        Assert.Contains("ApiProblem.DescribeTagCreateError(ex)", source);
    }

    [Fact]
    public void MainScreen_v02_has_branding_settings_status_toggle_tags_and_reminder_without_subscriber()
    {
        var source = ReadUi("MainScreen.razor");

        Assert.DoesNotContain("Имя абонента", source);
        Assert.DoesNotContain("Телефон", source);
        Assert.DoesNotContain("SubscriberName", source);
        Assert.DoesNotContain("Phone", source);

        Assert.Contains("Уфанет", source);
        Assert.Contains("Настройки", source);
        Assert.Contains("<SettingsDialog", source);
        Assert.Contains("Заметка по заявке № @_deleteTarget.TicketNo будет удалена безвозвратно.", source);
        Assert.Contains("Поиск по номеру заявки или тексту", source);
        Assert.Contains("NoteFormat.TicketLabel(note.TicketNo)", source);
        Assert.Contains("UpdateStatusAsync(note.Id, new NoteStatusRequest(nextStatus)", source);
        Assert.Contains("GetTagsAsync", source);
        Assert.Contains("NoteFormat.TicketLabel(reminder.TicketNo)", source);
        // Сайдбар: фильтр тегов строится из _tags (GET /api/tags), клик фильтрует через query Tag.
        Assert.Contains("Фильтр по тегу", source);
        Assert.Contains("ToggleTagAsync(tag.Key)", source);
        Assert.Contains("Tag: _tag", source);
        Assert.Contains("CountTag(tag.Key)", source);
    }

    [Fact]
    public void SettingsDialog_v02_exposes_all_required_controls()
    {
        var source = ReadUi("SettingsDialog.razor");

        Assert.Contains("Звук уведомлений", source);
        Assert.Contains("Проверить звук", source);
        Assert.Contains("Уведомления Windows", source);
        Assert.Contains("Автозапуск при входе в Windows", source);
        Assert.Contains("Сворачивать в трей при закрытии окна", source);
        Assert.Contains("Авто-выход по бездействию", source);
        Assert.Contains("IdlePresets = { 5, 10, 15, 30 }", source);
        Assert.Contains("PlayTestSoundAsync", source);
        Assert.Contains("Store.GetAsync", source);
        Assert.Contains("Store.SaveAsync", source);
        // P3-2: версия берётся из метаданных сборки (AppInfo → AssemblyInformationalVersion), а не из строки.
        Assert.DoesNotContain("Версия 0.2.0", source);
        Assert.Contains("@AppInfo.VersionLabel", source);
        Assert.Contains("ShiftNote · Уфанет", source);
    }

    [Fact]
    public void AppVersion_comes_from_UI_project_version_not_hardcoded_markup()
    {
        var csproj = File.ReadAllText(Path.Combine(RepoRoot(), "client", "UI", "ShiftNote.UI.csproj"));
        Assert.Contains("<Version>0.3.0</Version>", csproj);
        Assert.Equal("0.3.0", AppInfo.Version);
        Assert.Equal("Версия 0.3.0", AppInfo.VersionLabel);

        var info = typeof(AppInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        Assert.NotNull(info);
        Assert.StartsWith("0.3.0", info);
    }

    // --- v0.3 «Обед» -------------------------------------------------------------------------------

    [Fact]
    public void Schedule_contracts_and_client_api_have_v03_shape()
    {
        Assert.Equal(new[] { "LunchEnd", "LunchStart" }, PublicPropertyNames(typeof(ScheduleDto)));
        Assert.Equal(new[] { "LunchEnd", "LunchStart" }, PublicPropertyNames(typeof(ScheduleWriteRequest)));
        Assert.Equal(typeof(string), typeof(ScheduleDto).GetProperty("LunchStart")!.PropertyType);

        AssertMethod(typeof(IShiftNoteApi), "GetScheduleAsync", typeof(Task<ScheduleDto>), typeof(CancellationToken));
        AssertMethod(typeof(IShiftNoteApi), "SaveScheduleAsync", typeof(Task<ScheduleDto>), typeof(ScheduleWriteRequest), typeof(CancellationToken));

        var client = ReadHost("ShiftNoteApiClient.cs");
        Assert.Contains("api/me/schedule", client);

        var get = ExtractMethodBody(client, "public Task<ScheduleDto> GetScheduleAsync(CancellationToken cancellationToken = default)");
        Assert.Contains("ReadAuthorizedAsync<ScheduleDto>(HttpMethod.Get, ScheduleUrl, null, cancellationToken)", get);

        var save = ExtractMethodBody(client, "public Task<ScheduleDto> SaveScheduleAsync(ScheduleWriteRequest request, CancellationToken cancellationToken = default)");
        Assert.Contains("HttpMethod.Put", save);
        Assert.Contains("new ScheduleWriteRequest(", save);
        Assert.Contains("ReadAuthorizedAsync<ScheduleDto>", save);
    }

    [Fact]
    public void SettingsDialog_v03_has_lunch_block_and_partial_save_message()
    {
        var source = ReadUi("SettingsDialog.razor");

        Assert.Contains("Начало обеда", source);
        Assert.Contains("Конец обеда", source);
        Assert.Contains("id=\"st-lunch-start\" type=\"time\"", source);
        Assert.Contains("id=\"st-lunch-end\" type=\"time\"", source);
        Assert.Contains("LunchSchedule.EmptyHint", source);
        Assert.Contains("Api.GetScheduleAsync", source);
        Assert.Contains("LunchSchedule.Validate(_lunchStart, _lunchEnd)", source);
        Assert.Contains("LunchSchedule.FromSchedule", source);
        Assert.Contains("ApiProblem.ReadErrors", source);

        // «Настройки сохранены» — только после успешного PUT обеда; иначе явное сообщение о частичном сохранении.
        var save = ExtractMethodBody(source, "private async Task SaveAsync()");
        var storeCall = save.IndexOf("await Store.SaveAsync(settings, _cts.Token)", StringComparison.Ordinal);
        var lunchCall = save.IndexOf("await Api.SaveScheduleAsync(new ScheduleWriteRequest(", StringComparison.Ordinal);
        var success = save.IndexOf("_saved = true;", StringComparison.Ordinal);
        Assert.True(storeCall >= 0 && lunchCall > storeCall, "Сначала локальные настройки, затем PUT обеда.");
        Assert.True(success > lunchCall, "«Сохранено» выставляется только после PUT обеда.");
        Assert.Contains("Локальные настройки сохранены, но обед сохранить не удалось", save);
        Assert.Contains("ApplyLunchServerErrors(ex)", save);
    }

    [Fact]
    public void MainScreen_v03_loads_lunch_shows_indicator_and_ticks_clock()
    {
        var source = ReadUi("MainScreen.razor");

        Assert.Contains("Api.GetScheduleAsync", source);
        Assert.Contains("LunchSchedule.FromSchedule(schedule)", source);
        Assert.Contains("LunchSchedule.DescribeIndicator(lunch, NoteFormat.ToLocal(_now))", source);
        Assert.Contains("id=\"lunch-indicator\"", source);
        Assert.Contains("title=\"Обед оператора — изменить в настройках\"", source);
        Assert.Contains("@onclick=\"OpenSettings\"", source);
        Assert.Contains("Lunch=\"@_lunch\"", source);
        Assert.Contains("_lunch = null;", source);

        // Тик секундного таймера нужен и для индикатора обеда: _clockNeeded = перезвоны || обед задан.
        Assert.Contains("_notesNeedClock || _lunch is not null", source);
        var clock = ExtractMethodBody(source, "private void OnClock(object? state)");
        Assert.Contains("_clockNeeded", clock);

        var load = ExtractMethodBody(source, "private async Task LoadScheduleAsync(int epoch, CancellationToken cancellationToken)");
        Assert.Contains("epoch != _epoch", load);
        Assert.Contains("cancellationToken.IsCancellationRequested", load);
        Assert.Contains("_lunch = null;", load);

        // После закрытия/сохранения настроек обед перечитывается и индикатор обновляется.
        var close = ExtractMethodBody(source, "private async Task CloseSettings()");
        Assert.Contains("LoadScheduleAsync(_epoch, _lifetime.Token)", close);

        var dispose = ExtractMethodBody(source, "public async ValueTask DisposeAsync()");
        Assert.Contains("_lunch = null;", dispose);
    }

    [Fact]
    public void NoteForm_v03_warns_when_remind_falls_on_lunch()
    {
        var source = ReadUi("NoteForm.razor");

        Assert.Contains("[Parameter] public LunchWindow? Lunch", source);
        Assert.Contains("class=\"alert warn\"", source);
        Assert.Contains("LunchSchedule.DescribeRemindConflict(conflictLunch)", source);
        Assert.Contains("LunchSchedule.MoveButtonLabel(conflictLunch)", source);
        Assert.Contains("LunchConflict", source);

        var move = ExtractMethodBody(source, "private void MoveRemindPastLunch(LunchWindow lunch)");
        Assert.Contains("lunch.MoveToEnd(local)", move);
        Assert.Contains("_remindError = null;", move);

        // Предупреждение не блокирует сохранение: SaveAsync о обеде ничего не знает.
        var save = ExtractMethodBody(source, "private async Task SaveAsync()");
        Assert.DoesNotContain("Lunch", save);

        var css = ReadUi(Path.Combine("wwwroot", "css", "app.css"));
        Assert.Contains(".alert.warn", css);
        Assert.Contains(".lunch-chip", css);
        Assert.Contains(".lunch-chip.now", css);
        Assert.Contains(".settings-block", css);
        Assert.Contains(".settings-lunch", css);
    }

    [Fact]
    public void ApiProblem_exposes_contract_for_Host_errors_and_UI_can_depend_on_it()
    {
        // IApiProblemDetails — контракт, который Host (ApiException) может реализовать без ссылки на него из UI.
        var status = typeof(IApiProblemDetails).GetProperty(nameof(IApiProblemDetails.StatusCode));
        var errors = typeof(IApiProblemDetails).GetProperty(nameof(IApiProblemDetails.Errors));
        Assert.NotNull(status);
        Assert.Equal(typeof(System.Net.HttpStatusCode), status!.PropertyType);
        Assert.NotNull(errors);
        Assert.Equal(typeof(IReadOnlyDictionary<string, string[]>), errors!.PropertyType);
    }

    [Fact]
    public void AuthScreen_mentions_ufanet()
    {
        var source = ReadUi("AuthScreen.razor");

        Assert.Contains("Журнал оператора · Уфанет", source);
        Assert.Contains("Уфанет", source);
    }

    [Fact]
    public void Redesign_v1_tokens_themes_and_copy_constants_are_wired()
    {
        var css = ReadUi(Path.Combine("wwwroot", "css", "app.css"));
        // Палитра light/dark из CONCEPT.md (значения из tools/kit.py).
        Assert.Contains("--window: #F3F4F8;", css);
        Assert.Contains("--surface: #FFFFFF;", css);
        Assert.Contains("--text: #131822;", css);
        Assert.Contains("--accent: #F26A00;", css);
        Assert.Contains(":root[data-theme=\"dark\"]", css);
        Assert.Contains("--window: #0B0D12;", css);
        Assert.Contains("--surface: #141821;", css);
        Assert.Contains("--text: #F2F4F8;", css);
        Assert.Contains("--accent: #FF8A2B;", css);
        // «Как в системе» — MediaQuery + переключаемый атрибут без перезапуска.
        Assert.Contains("@media (prefers-color-scheme: dark)", css);
        Assert.Contains(":root[data-theme=\"system\"]", css);
        // Типографика, радиусы, тени, движение.
        Assert.Contains("--font-display: 'Segoe UI Variable Display'", css);
        Assert.Contains("--font-text: 'Segoe UI Variable Text'", css);
        Assert.Contains("--text-display: 28px/34px;", css);
        Assert.Contains("--radius-md: 14px;", css);
        Assert.Contains("--radius-lg: 20px;", css);
        Assert.Contains("--shadow-lg:", css);
        Assert.Contains("--motion-base: 180ms;", css);
        Assert.Contains("prefers-reduced-motion", css);
        // Слой компонентов для новых классов разметки.
        Assert.Contains(".shell", css);
        Assert.Contains(".notes-area", css);
        Assert.Contains(".note-card.overdue", css);
        Assert.Contains(".skeleton-card", css);
        Assert.Contains(".state-block", css);
        Assert.Contains(".auth-screen", css);
        Assert.Contains(".auth-left", css);
        Assert.Contains(".segmented", css);
        Assert.Contains(".switch", css);
        Assert.Contains(".sound-volume-row", css);
        Assert.Contains(".chip", css);
        Assert.Contains(".reminder-popup", css);

        // Новые строки из §9 — только константами.
        var copy = ReadUi("UiCopy.cs");
        Assert.Contains("AuthSlogan", copy);
        Assert.Contains("Заметки, теги, перезвоны и обед — в одном окне.", copy);
        Assert.Contains("NoteTextPlaceholder", copy);
        Assert.Contains("О чём звонок или заявка: что случилось и что сделать…", copy);
        Assert.Contains("UiCopy.AuthSlogan", ReadUi("AuthScreen.razor"));
        Assert.Contains("UiCopy.NoteTextPlaceholder", ReadUi("NoteForm.razor"));

        // Переключатель темы в настройках + применение темы в Home/SettingsDialog.
        var settings = ReadUi("SettingsDialog.razor");
        Assert.Contains("id=\"st-theme-light\"", settings);
        Assert.Contains("id=\"st-theme-dark\"", settings);
        Assert.Contains("id=\"st-theme-system\"", settings);
        Assert.Contains("Светлая", settings);
        Assert.Contains("Тёмная", settings);
        Assert.Contains("Как в системе", settings);
        Assert.Contains("ThemePreference.Light", settings);
        Assert.Contains("ThemePreference.Dark", settings);
        Assert.Contains("ThemePreference.System", settings);
        Assert.Contains("_theme = ThemeStore.ReadSaved(Store)", settings);
        Assert.Contains("await ThemeApplier.ApplyAsync(JS, _theme)", settings);

        var home = ReadUi("Home.razor");
        Assert.Contains("ThemeStore.ReadSaved(Store)", home);
        Assert.Contains("ThemeApplier.ApplyAsync(JS, _theme)", home);
        Assert.Contains("OnAfterRenderAsync(bool firstRender)", home);

        // Слой темы читает сохранённое поле из Host-хранилища и шлёт сигнал Host без изменений API.
        var store = ReadUi("ThemeStore.cs");
        Assert.Contains("GetProperty(\"Theme\"", store);
        var applier = ReadUi("ThemeApplier.cs");
        Assert.Contains("data-theme", applier);
        Assert.Contains("postMessage({type:'theme'", applier);
        Assert.Contains("ThemePreference.Normalize", store);
        Assert.Contains("Normalize(", ReadUi("ThemePreference.cs"));
    }

    [Fact]
    public void SettingsDialog_lunch_failure_with_saved_sound_message_mentions_volume_saved()
    {
        var source = ReadUi("SettingsDialog.razor");
        var save = ExtractMethodBody(source, "private async Task SaveAsync()");
        Assert.Contains("\"Локальные настройки сохранены, но обед сохранить не удалось: \" + lunchFailure", save);
        Assert.Contains("+ \" Громкость звука сохранена.\";", save);
    }

    [Fact]
    public void MainScreen_has_epoch_loadVersion_disposed_guards_and_search_debounce()
    {
        var source = ReadUi("MainScreen.razor");

        Assert.Contains("private int _loadVersion;", source);
        Assert.Contains("private int _epoch;", source);
        Assert.Contains("private bool _disposed;", source);
        Assert.Contains("_loadVersion++;", source);
        Assert.Contains("_epoch++;", source);
        Assert.Contains("epoch != _epoch", source);
        Assert.Contains("version != _loadVersion", source);

        // Дебаунс поиска: 350 мс, отмена предыдущего ожидания и привязка к _lifetime/эпохе.
        var debounce = ExtractMethodBody(source, "private async Task OnSearchInput(ChangeEventArgs e)");
        Assert.Contains("CancelAndDispose(_searchDebounce)", debounce);
        Assert.Contains("CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token)", debounce);
        Assert.Contains("Task.Delay(350, cts.Token)", debounce);
        Assert.Contains("epoch != _epoch", debounce);
        Assert.Contains("await InvokeAsync(ReloadAsync)", debounce);

        // После выхода/смены сессии старые подписки и CTS не остаются: DisposeAsync отписывается и всё отменяет.
        var dispose = ExtractMethodBody(source, "public async ValueTask DisposeAsync()");
        Assert.Contains("Session.Changed -= OnSessionChanged", dispose);
        Assert.Contains("_epoch++;", dispose);
        Assert.Contains("CancelAndDispose(_loadCts)", dispose);
        Assert.Contains("CancelAndDispose(_searchDebounce)", dispose);
        Assert.Contains("CancelAndDispose(_lifetime)", dispose);

        var sessionChanged = ExtractMethodBody(source, "private async Task HandleSessionChangedAsync()");
        Assert.Contains("DetachPlanner()", sessionChanged);
        Assert.Contains("ClearUiState()", sessionChanged);
        Assert.Contains("_epoch++", sessionChanged);
    }

    [Fact]
    public void SettingsDialog_cancel_changes_nothing_and_save_error_is_shown_instead_of_success()
    {
        var source = ReadUi("SettingsDialog.razor");

        // «Отмена» только закрывает диалог, не вызывая сохранение.
        var cancelLine = source.Split('\n').Single(line => line.Contains("id=\"st-cancel\"", StringComparison.Ordinal));
        Assert.Contains("CloseAsync", cancelLine);
        Assert.DoesNotContain("SaveAsync", cancelLine);

        var close = ExtractMethodBody(source, "private async Task CloseAsync()");
        Assert.DoesNotContain("SaveAsync", close);
        Assert.DoesNotContain("Store.", close);

        // Ошибка сохранения (в т.ч. автозапуска из AppSettingsStore) попадает в _saveError;
        // «Настройки сохранены» выставляется только после успешного SaveAsync.
        var save = ExtractMethodBody(source, "private async Task SaveAsync()");
        var saveCall = save.IndexOf("await Store.SaveAsync(settings, _cts.Token)", StringComparison.Ordinal);
        Assert.True(saveCall >= 0, "SettingsDialog.SaveAsync должен сохранять через Store.SaveAsync.");
        var success = save.IndexOf("_saved = true;", StringComparison.Ordinal);
        Assert.True(success > saveCall, "«Сохранено» должно выставляться только после успешного SaveAsync.");
        var catchError = save.IndexOf("_saveError = NoteFormat.DescribeError(ex", StringComparison.Ordinal);
        Assert.True(catchError > saveCall, "Ошибка SaveAsync должна показываться пользователю в _saveError.");

        // «Проверить звук» не зависит от выключенного звука: блокируется только на время операции/сохранения.
        var testSoundLine = source.Split('\n').Single(line => line.Contains("id=\"st-test-sound\"", StringComparison.Ordinal));
        Assert.Contains("disabled=\"@(_testingSound || _saving)\"", testSoundLine);
        Assert.DoesNotContain("_soundEnabled", testSoundLine);
    }

    [Fact]
    public void Branding_title_index_accent_icon_and_no_external_images()
    {
        var form = ReadHost("MainForm.cs");
        Assert.Contains("AppTitle = \"ShiftNote — Уфанет\"", form);
        Assert.Contains("Text = AppTitle;", form);
        Assert.Contains("Icon = AppIcon.Load(32);", form);
        Assert.Contains("_trayIconImage = AppIcon.Load(SystemInformation.SmallIconSize.Width);", form);
        Assert.Contains("Icon = _trayIconImage ?? SystemIcons.Application", form);

        var index = ReadHost(Path.Combine("wwwroot", "index.html"));
        Assert.Contains("<title>ShiftNote — Уфанет</title>", index);

        var css = ReadUi(Path.Combine("wwwroot", "css", "app.css"));
        Assert.Contains("--accent: #F26A00;", css);

        var csproj = File.ReadAllText(Path.Combine(RepoRoot(), "client", "Host", "ShiftNote.Client.csproj"));
        Assert.Contains("<ApplicationIcon>Assets\\shiftnote.ico</ApplicationIcon>", csproj);
        Assert.Contains("LogicalName=\"ShiftNote.Client.Assets.shiftnote.ico\"", csproj);

        // Сторонних изображений нет: только встроенный SVG и CSS.
        foreach (var file in SourceFiles(Path.Combine("client", "UI"), ".razor", ".css", ".html"))
        {
            var text = File.ReadAllText(file);
            Assert.DoesNotContain("<img", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("url(http", text, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void Ui_sources_do_not_reintroduce_subscriber_name_phone_or_status_fields()
    {
        var forbidden = new[] { "SubscriberName", "subscriber_name", "Phone", "Телефон", "Имя абонента", "nf-status" };
        var files = SourceFiles(Path.Combine("client", "UI"), ".razor", ".cs", ".css", ".html")
            .Append(Path.Combine(RepoRoot(), "client", "Host", "wwwroot", "index.html"));

        foreach (var file in files)
        {
            var text = File.ReadAllText(file);
            foreach (var token in forbidden)
            {
                Assert.False(text.Contains(token, StringComparison.Ordinal),
                    $"В {Path.GetRelativePath(RepoRoot(), file)} найдено запрещённое в v0.2 поле «{token}».");
            }
        }

        var readme = File.ReadAllText(Path.Combine(RepoRoot(), "readme", "client.md"));
        Assert.DoesNotContain("SubscriberName", readme);
        Assert.DoesNotContain("Телефон", readme);
    }

    [Fact]
    public void Client_tests_use_temp_paths_and_fakes_not_real_appdata_or_registry()
    {
        var testDir = Path.Combine(RepoRoot(), "tests", "client");
        var sources = Directory.GetFiles(testDir, "*.cs")
            .Where(f => !string.Equals(Path.GetFileName(f), nameof(StaticContractTests) + ".cs", StringComparison.OrdinalIgnoreCase))
            .ToArray();
        Assert.NotEmpty(sources);

        // Тесты не имеют права обращаться к реальному %APPDATA%\ShiftNote и HKCU\...\Run.
        var forbidden = new[]
        {
            "SpecialFolder.ApplicationData",
            "Registry.CurrentUser",
            "Registry.LocalMachine",
            "Registry.ClassesRoot",
            "new AppSettingsStore()",
        };

        foreach (var file in sources)
        {
            var text = File.ReadAllText(file);
            foreach (var token in forbidden)
            {
                Assert.False(text.Contains(token, StringComparison.Ordinal),
                    $"{Path.GetFileName(file)} обращается к реальным настройкам/реестру: «{token}».");
            }
        }

        var storeTests = File.ReadAllText(Path.Combine(testDir, "AppSettingsStoreTests.cs"));
        Assert.Contains("Path.GetTempPath()", storeTests);
        Assert.Contains("autostart: null!", storeTests);
    }

    private static IEnumerable<string> SourceFiles(string relativeDir, params string[] extensions)
    {
        var root = Path.Combine(RepoRoot(), relativeDir);
        return Directory.GetFiles(root, "*.*", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
                     && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
                     && extensions.Any(e => f.EndsWith(e, StringComparison.OrdinalIgnoreCase)));
    }

    [Fact]
    public void Host_shell_has_tray_toast_ufanet_title_and_notification_settings()
    {
        var form = ReadHost("MainForm.cs");
        Assert.Contains("Уфанет", form);
        Assert.Contains("NotifyIcon", form);
        Assert.Contains("ShowToast", form);
        Assert.Contains("ShowBalloonTip", form);
        Assert.Contains("HideToTray", form);
        Assert.Contains("MinimizeToTray", form);
        Assert.Contains("_idle.SetTimeout", form);

        var native = ReadHost("NativeNotifications.cs");
        Assert.Contains("ShowReminderAsync(ReminderNotification notification)", native);
        Assert.Contains("NotificationSound.Play(_soundVolume)", native);
        Assert.Contains("settings.SoundEnabled", native);
        Assert.Contains("settings.WindowsToastEnabled", native);
        Assert.Contains("ShowToast(notification.Title, notification.Body)", native);

        var sound = ReadHost("NotificationSound.cs");
        Assert.Contains("SoundPlayer", sound);
        Assert.Contains("EmbeddedAssets.SoundResourceName", sound);
    }

    // --- v0.3 «Громкость звука» ---------------------------------------------------------------------

    [Fact]
    public void Sound_contracts_and_client_api_have_v03_shape()
    {
        Assert.Equal(new[] { "SoundVolume" }, PublicPropertyNames(typeof(SoundSettingsDto)));
        Assert.Equal(new[] { "SoundVolume" }, PublicPropertyNames(typeof(SoundSettingsWriteRequest)));
        Assert.Equal(typeof(int), typeof(SoundSettingsDto).GetProperty("SoundVolume")!.PropertyType);
        Assert.Equal(typeof(int?), typeof(SoundSettingsWriteRequest).GetProperty("SoundVolume")!.PropertyType);

        AssertMethod(typeof(IShiftNoteApi), "GetSoundAsync", typeof(Task<SoundSettingsDto>), typeof(CancellationToken));
        AssertMethod(typeof(IShiftNoteApi), "SaveSoundAsync", typeof(Task<SoundSettingsDto>), typeof(int), typeof(CancellationToken));

        var client = ReadHost("ShiftNoteApiClient.cs");
        Assert.Contains("api/me/sound", client);

        var get = ExtractMethodBody(client, "public Task<SoundSettingsDto> GetSoundAsync(CancellationToken cancellationToken = default)");
        Assert.Contains("ReadAuthorizedAsync<SoundSettingsDto>(HttpMethod.Get, SoundUrl, null, cancellationToken)", get);

        var save = ExtractMethodBody(client, "public Task<SoundSettingsDto> SaveSoundAsync(int volume, CancellationToken cancellationToken = default)");
        Assert.Contains("HttpMethod.Put", save);
        Assert.Contains("new SoundSettingsWriteRequest(volume)", save);
        Assert.Contains("ReadAuthorizedAsync<SoundSettingsDto>", save);

        // Дефолт 40 общий с сервером (users.sound_volume DEFAULT 40), диапазон 0..100.
        Assert.Equal(40, SoundVolumePolicy.Default);
        Assert.Equal(0, SoundVolumePolicy.Min);
        Assert.Equal(100, SoundVolumePolicy.Max);
        Assert.Equal(5, SoundVolumePolicy.Step);
    }

    [Fact]
    public void SettingsDialog_v03_has_sound_volume_slider_and_partial_save_message()
    {
        var source = ReadUi("SettingsDialog.razor");

        Assert.Contains("Громкость звука", source);
        Assert.Contains("id=\"st-sound-volume\" type=\"range\" min=\"0\" max=\"100\" step=\"5\"", source);
        Assert.Contains("@bind=\"_soundVolume\"", source);
        Assert.Contains("@bind:event=\"oninput\"", source);
        Assert.Contains("@(_soundVolume)%", source);
        Assert.Contains("0 — без звука, 100 — полный уровень", source);
        Assert.Contains("private int _soundVolume = SoundVolumePolicy.Default;", source);
        Assert.Contains("Api.GetSoundAsync", source);
        Assert.Contains("SoundVolumePolicy.FromDto(sound)", source);

        var load = ExtractMethodBody(source, "private async Task LoadAsync()");
        Assert.Contains("Api.GetSoundAsync(_cts.Token)", load);
        Assert.Contains("ApplySound(await soundTask)", load);

        // «Настройки сохранены» — только после успешных PUT обеда и громкости; частичный сбой показывается явно.
        var save = ExtractMethodBody(source, "private async Task SaveAsync()");
        var storeCall = save.IndexOf("await Store.SaveAsync(settings, _cts.Token)", StringComparison.Ordinal);
        var lunchCall = save.IndexOf("await Api.SaveScheduleAsync(new ScheduleWriteRequest(", StringComparison.Ordinal);
        var soundCall = save.IndexOf("await Api.SaveSoundAsync(_soundVolume, _cts.Token)", StringComparison.Ordinal);
        var success = save.IndexOf("_saved = true;", StringComparison.Ordinal);
        Assert.True(storeCall >= 0 && lunchCall > storeCall && soundCall > lunchCall, "Порядок: локальные → обед → громкость.");
        Assert.True(success > soundCall, "«Сохранено» выставляется только после сохранения громкости.");
        Assert.Contains("Локальные настройки сохранены, но громкость звука сохранить не удалось", save);
        Assert.Contains("Локальные настройки сохранены, но обед сохранить не удалось", save);

        // «Проверить звук» играет с выбранной в слайдере громкостью, а не с дефолтом.
        var test = ExtractMethodBody(source, "private async Task TestSoundAsync()");
        Assert.Contains("Store.PlayTestSoundAsync(_soundVolume, _cts.Token)", test);
    }

    [Fact]
    public void MainScreen_v03_loads_sound_volume_and_applies_to_native()
    {
        var source = ReadUi("MainScreen.razor");

        Assert.Contains("private int _soundVolume = SoundVolumePolicy.Default;", source);
        Assert.Contains("Api.GetSoundAsync", source);
        Assert.Contains("Native.SetSoundVolume(_soundVolume)", source);

        var init = ExtractMethodBody(source, "protected override async Task OnInitializedAsync()");
        Assert.Contains("LoadSoundAsync(_epoch, _lifetime.Token)", init);

        var load = ExtractMethodBody(source, "private async Task LoadSoundAsync(int epoch, CancellationToken cancellationToken)");
        Assert.Contains("SoundVolumePolicy.FromDto(sound)", load);
        Assert.Contains("Native.SetSoundVolume(_soundVolume)", load);
        Assert.Contains("_soundVolume = SoundVolumePolicy.Default;", load);
        Assert.Contains("epoch != _epoch", load);
        Assert.Contains("cancellationToken.IsCancellationRequested", load);

        var clear = ExtractMethodBody(source, "private void ClearUiState()");
        Assert.Contains("_soundVolume = SoundVolumePolicy.Default;", clear);
        Assert.Contains("Native.SetSoundVolume(_soundVolume)", clear);

        var close = ExtractMethodBody(source, "private async Task CloseSettings()");
        Assert.Contains("LoadSoundAsync(_epoch, _lifetime.Token)", close);

        var dispose = ExtractMethodBody(source, "public async ValueTask DisposeAsync()");
        Assert.Contains("_soundVolume = SoundVolumePolicy.Default;", dispose);
        Assert.Contains("Native.SetSoundVolume(_soundVolume)", dispose);
    }

    [Fact]
    public void NotificationSound_scales_pcm_by_volume_and_caches_player()
    {
        var sound = ReadHost("NotificationSound.cs");
        Assert.Contains("public static void Play(int volumePercent)", sound);
        Assert.Contains("internal static byte[] ScaleWav(byte[] wav, int volumePercent)", sound);
        Assert.Contains("SoundPlayer", sound);
        Assert.Contains("EmbeddedAssets.SoundResourceName", sound);
        Assert.Contains("SoundVolumePolicy.Clamp", sound);
        Assert.Contains("lock (Gate)", sound);
        Assert.Contains("MemoryStream", sound);
        Assert.Contains("_playerVolume", sound);
        Assert.DoesNotContain("public static void Play()", sound);

        var native = ReadHost("NativeNotifications.cs");
        Assert.Contains("SetSoundVolume(int volumePercent)", native);
        Assert.Contains("SoundVolumePolicy.Default", native);
        Assert.Contains("NotificationSound.Play(_soundVolume)", native);

        var store = ReadHost("AppSettingsStore.cs");
        Assert.Contains("Action<int> _playSound", store);
        Assert.Contains("PlayTestSoundAsync(int volumePercent, CancellationToken cancellationToken = default)", store);
        Assert.Contains("_playSound(volumePercent)", store);
    }

    // --- Волна фиксов v0.3 (вердикт Strict Reviewer + живые баги UI) ---------------------------------

    [Fact]
    public void SettingsDialog_saves_lunch_and_sound_even_when_store_save_throws()
    {
        var source = ReadUi("SettingsDialog.razor");

        Assert.Contains("[Parameter] public EventCallback OnSaved", source);
        Assert.Contains("private string CancelLabel => _saved ? \"Закрыть\" : \"Отмена\";", source);

        var save = ExtractMethodBody(source, "private async Task SaveAsync()");
        // Store.SaveAsync в собственном try/catch: ошибка автозапуска (AutostartApplyException) не выходит
        // из SaveAsync до PUT обеда и громкости — сохранение продолжается.
        var storeCall = save.IndexOf("await Store.SaveAsync(settings, _cts.Token)", StringComparison.Ordinal);
        var localCatch = save.IndexOf("localFailure = NoteFormat.DescribeError(ex", StringComparison.Ordinal);
        var lunchCall = save.IndexOf("await Api.SaveScheduleAsync(new ScheduleWriteRequest(", StringComparison.Ordinal);
        var soundCall = save.IndexOf("await Api.SaveSoundAsync(_soundVolume, _cts.Token)", StringComparison.Ordinal);
        Assert.True(storeCall >= 0 && localCatch > storeCall && lunchCall > localCatch && soundCall > lunchCall,
            "Сбой локальных настроек/автозапуска перехватывается до PUT обеда и громкости.");
        Assert.Contains("localFailure is not null", save);
        Assert.Contains("Обед сохранён.", save);
        Assert.Contains("Обед не сохранён: ", save);
        Assert.Contains("Громкость звука сохранена.", save);
        Assert.Contains("Громкость звука не сохранена: ", save);
        Assert.Contains("await OnSaved.InvokeAsync()", save);
    }

    [Fact]
    public void MainScreen_reloads_settings_sources_on_save_and_close()
    {
        var source = ReadUi("MainScreen.razor");

        Assert.Contains("<SettingsDialog OnClose=\"CloseSettings\" OnSaved=\"ReloadSettingsSourcesAsync\" />", source);
        var reload = ExtractMethodBody(source, "private async Task ReloadSettingsSourcesAsync()");
        Assert.Contains("LoadScheduleAsync(_epoch, _lifetime.Token)", reload);
        Assert.Contains("LoadSoundAsync(_epoch, _lifetime.Token)", reload);
    }

    [Fact]
    public void NoteForm_v03_fixes_overdue_lunch_move_saved_tag_and_text_error()
    {
        var source = ReadUi("NoteForm.razor");

        // Тег: выбранная опция помечается selected по ключу — select не показывает первый тег после догрузки списка.
        Assert.Contains("<option value=\"@tag.Key\" selected=\"@NoteFormPolicy.IsTagSelected(tag.Key, _tag)\">", source);

        // Текст: ошибка «Добавьте текст заметки.» гаснет при вводе (oninput + @bind:after).
        var textarea = source.Split('\n').Single(line => line.Contains("id=\"nf-text\"", StringComparison.Ordinal));
        Assert.Contains("@bind:event=\"oninput\"", textarea);
        Assert.Contains("@bind:after=\"OnTextInput\"", textarea);
        Assert.Contains("NoteFormPolicy.ClearTextErrorOnInput(_textError, _text)", source);

        // Просроченный перезвон: кнопка переноса предлагается, только если конец обеда ещё впереди.
        Assert.Contains("LunchSchedule.CanMoveRemindPastLunch(conflictLunch, conflictLocal, DateTime.Now)", source);
        Assert.Contains("LunchSchedule.RemindPastLunchMessage", source);
        var move = ExtractMethodBody(source, "private void MoveRemindPastLunch(LunchWindow lunch)");
        Assert.Contains("LunchSchedule.CanMoveRemindPastLunch(lunch, local, DateTime.Now)", move);
        Assert.Contains("lunch.MoveToEnd(local)", move);
    }

    // --- Волна v0.5: вопрос об обеде на старте и панель администратора ---------------------------------

    [Fact]
    public void Admin_contracts_and_client_api_have_v05_shape()
    {
        Assert.Equal(new[] { "Id", "Login", "Name", "Role" }, PublicPropertyNames(typeof(UserDto)));
        Assert.Equal(
            new[] { "CreatedAt", "Id", "Login", "LunchEnd", "LunchStart", "Name", "NotesCount", "Role", "SoundVolume" },
            PublicPropertyNames(typeof(AdminUserDto)));
        Assert.Equal(
            new[] { "Login", "LunchEnd", "LunchStart", "Name", "Password", "Role" },
            PublicPropertyNames(typeof(AdminUserCreateRequest)));
        Assert.Equal(
            new[] { "Login", "LunchEnd", "LunchStart", "Name", "NewPassword", "Role" },
            PublicPropertyNames(typeof(AdminUserUpdateRequest)));

        AssertMethod(typeof(IShiftNoteApi), "GetUsersAsync", typeof(Task<IReadOnlyList<AdminUserDto>>), typeof(CancellationToken));
        AssertMethod(typeof(IShiftNoteApi), "CreateUserAsync", typeof(Task<AdminUserDto>), typeof(AdminUserCreateRequest), typeof(CancellationToken));
        AssertMethod(typeof(IShiftNoteApi), "UpdateUserAsync", typeof(Task<AdminUserDto>), typeof(int), typeof(AdminUserUpdateRequest), typeof(CancellationToken));
        AssertMethod(typeof(IShiftNoteApi), "DeleteUserAsync", typeof(Task), typeof(int), typeof(CancellationToken));

        // Фокус-ловушки новых модалок.
        Assert.Equal("lunch-prompt-modal", ModalFocus.LunchPromptModalId);
        Assert.Equal("admin-users-modal", ModalFocus.AdminUsersModalId);

        var client = ReadHost("ShiftNoteApiClient.cs");
        Assert.Contains("api/admin/users", client);

        var get = ExtractMethodBody(client, "public Task<IReadOnlyList<AdminUserDto>> GetUsersAsync(CancellationToken cancellationToken = default)");
        Assert.Contains("ReadAuthorizedAsync<IReadOnlyList<AdminUserDto>>(HttpMethod.Get, AdminUsersUrl, null, cancellationToken)", get);

        var create = ExtractMethodBody(client, "public Task<AdminUserDto> CreateUserAsync(AdminUserCreateRequest request, CancellationToken cancellationToken = default)");
        Assert.Contains("ArgumentNullException.ThrowIfNull(request)", create);
        Assert.Contains("ReadAuthorizedAsync<AdminUserDto>(HttpMethod.Post, AdminUsersUrl, request, cancellationToken)", create);

        var update = ExtractMethodBody(client, "public Task<AdminUserDto> UpdateUserAsync(int id, AdminUserUpdateRequest request, CancellationToken cancellationToken = default)");
        Assert.Contains("EnsureUserId(id)", update);
        Assert.Contains("ArgumentNullException.ThrowIfNull(request)", update);
        Assert.Contains("ReadAuthorizedAsync<AdminUserDto>(HttpMethod.Put, $\"{AdminUsersUrl}/{id}\", request, cancellationToken)", update);

        var delete = ExtractMethodBody(client, "public async Task DeleteUserAsync(int id, CancellationToken cancellationToken = default)");
        Assert.Contains("EnsureUserId(id)", delete);
        Assert.Contains("HttpMethod.Delete", delete);
        Assert.Contains("$\"{AdminUsersUrl}/{id}\"", delete);
        Assert.Contains("HttpJson.EnsureSuccessAsync", delete);
    }

    [Fact]
    public void MainScreen_v05_asks_for_lunch_after_schedule_load_and_gates_admin_button_by_role()
    {
        var source = ReadUi("MainScreen.razor");

        // Кнопка «Пользователи» — только под условием роли admin.
        Assert.Contains("private bool IsAdmin => AdminUsersPolicy.IsAdmin(Session.User);", source);
        Assert.Contains("@if (IsAdmin)", source);
        Assert.Contains("id=\"admin-open\"", source);
        Assert.Contains("@onclick=\"OpenAdmin\"", source);
        Assert.Contains("Пользователи", source);
        Assert.Contains("<AdminUsersPanel OnClose=\"CloseAdmin\" />", source);
        Assert.Contains("<LunchPromptDialog OnClose=\"CloseLunchPrompt\" OnSaved=\"OnLunchPromptSaved\" />", source);

        var guard = source.IndexOf("@if (IsAdmin)", StringComparison.Ordinal);
        var button = source.IndexOf("id=\"admin-open\"", StringComparison.Ordinal);
        Assert.True(guard >= 0 && button > guard && button - guard < 400,
            "Кнопка admin-open должна рендериться под @if (IsAdmin).");

        var openAdmin = ExtractMethodBody(source, "private void OpenAdmin()");
        Assert.Contains("if (_disposed || !Session.IsAuthenticated || !IsAdmin) return;", openAdmin);
        Assert.Contains("_adminOpen = true;", openAdmin);

        // Авто-вопрос об обеде: только после успешного ответа GetScheduleAsync, не в catch.
        var load = ExtractMethodBody(source, "private async Task LoadScheduleAsync(int epoch, CancellationToken cancellationToken)");
        var applied = load.IndexOf("_lunch = LunchSchedule.FromSchedule(schedule);", StringComparison.Ordinal);
        var prompt = load.IndexOf("MaybeOpenLunchPrompt(schedule);", StringComparison.Ordinal);
        var catchBlock = load.IndexOf("catch (Exception)", StringComparison.Ordinal);
        Assert.True(applied >= 0 && prompt > applied && catchBlock > prompt,
            "MaybeOpenLunchPrompt(schedule) вызывается в успешной ветке после применения расписания.");
        Assert.DoesNotContain("MaybeOpenLunchPrompt", load.Substring(catchBlock));

        var maybe = ExtractMethodBody(source, "private void MaybeOpenLunchPrompt(ScheduleDto schedule)");
        Assert.Contains("if (_disposed || !Session.IsAuthenticated) return;", maybe);
        Assert.Contains("LunchPromptPolicy.NeedsDecision(_lunchPromptUserId, userId)", maybe);
        Assert.Contains("_lunchPromptUserId = userId;", maybe);
        Assert.Contains("LunchPromptPolicy.ShouldShow(schedule, _lunch)", maybe);
        Assert.Contains("_lunchPromptOpen = true;", maybe);

        var saved = ExtractMethodBody(source, "private void OnLunchPromptSaved(ScheduleDto saved)");
        Assert.Contains("_lunch = LunchSchedule.FromSchedule(saved);", saved);
        Assert.Contains("UpdateClockNeeded();", saved);
        Assert.Contains("_lunchPromptOpen = false;", saved);

        var close = ExtractMethodBody(source, "private void CloseLunchPrompt()");
        Assert.Contains("_lunchPromptOpen = false;", close);

        // Выход/смена пользователя сбрасывают решение об вопросе; dispose закрывает оба новых модальных слоя.
        var clear = ExtractMethodBody(source, "private void ClearUiState()");
        Assert.Contains("_adminOpen = false;", clear);
        Assert.Contains("_lunchPromptOpen = false;", clear);
        Assert.Contains("_lunchPromptUserId = null;", clear);

        var dispose = ExtractMethodBody(source, "public async ValueTask DisposeAsync()");
        Assert.Contains("_adminOpen = false;", dispose);
        Assert.Contains("_lunchPromptOpen = false;", dispose);
        Assert.Contains("_ = ModalFocus.ReleaseAsync(JS, ModalFocus.AdminUsersModalId);", dispose);
        Assert.Contains("_ = ModalFocus.ReleaseAsync(JS, ModalFocus.LunchPromptModalId);", dispose);
    }

    [Fact]
    public void LunchPromptDialog_v05_has_required_fields_buttons_validation_and_focus_trap()
    {
        var source = ReadUi("LunchPromptDialog.razor");

        Assert.Contains("@implements IDisposable", source);
        Assert.Contains("[Parameter] public EventCallback<ScheduleDto> OnSaved", source);
        Assert.Contains("[Parameter] public EventCallback OnClose", source);
        Assert.Contains("id=\"lunch-prompt-start\" type=\"time\"", source);
        Assert.Contains("id=\"lunch-prompt-end\" type=\"time\"", source);
        Assert.Contains("for=\"lunch-prompt-start\">Начало обеда</label>", source);
        Assert.Contains("for=\"lunch-prompt-end\">Конец обеда</label>", source);
        Assert.Contains("id=\"lunch-prompt-save\"", source);
        Assert.Contains("id=\"lunch-prompt-later\"", source);
        Assert.Contains(">Позже</button>", source);
        Assert.Contains("Сохранить", source);
        Assert.Contains("@LunchPromptPolicy.Title", source);
        Assert.Contains("role=\"dialog\" aria-modal=\"true\" aria-labelledby=\"lunch-prompt-title\" aria-describedby=\"lunch-prompt-text\"", source);
        Assert.Contains("class=\"alert error\" role=\"alert\"", source);
        Assert.Contains("class=\"field-error\" role=\"alert\"", source);
        Assert.Contains("private string _start = LunchPromptPolicy.DefaultStart;", source);
        Assert.Contains("private string _end = LunchPromptPolicy.DefaultEnd;", source);
        Assert.Contains("ModalFocus.TrapAsync(JS, ModalFocus.LunchPromptModalId)", source);
        Assert.Contains("ModalFocus.ReleaseAsync(JS, ModalFocus.LunchPromptModalId)", source);

        var save = ExtractMethodBody(source, "private async Task SaveAsync()");
        var validate = save.IndexOf("LunchPromptPolicy.Validate(_start, _end)", StringComparison.Ordinal);
        var apiCall = save.IndexOf("await Api.SaveScheduleAsync(new ScheduleWriteRequest(validation.LunchStart, validation.LunchEnd), _cts.Token)", StringComparison.Ordinal);
        Assert.True(validate >= 0 && apiCall > validate, "Валидация обеда до PUT расписания.");
        Assert.Contains("if (!validation.IsValid) return;", save);
        Assert.Contains("await OnSaved.InvokeAsync(saved!)", save);
        Assert.Contains("ApiProblem.FieldError(errors, \"lunchStart\")", save);
        Assert.Contains("ApiProblem.FieldError(errors, \"lunchEnd\")", save);
        Assert.Contains("NoteFormat.DescribeError(ex", save);

        // Ошибка сервера / валидации: return до OnSaved — окно остаётся открытым.
        var catchIndex = save.IndexOf("catch (Exception ex)", StringComparison.Ordinal);
        var onSavedIndex = save.IndexOf("await OnSaved.InvokeAsync(saved!)", StringComparison.Ordinal);
        Assert.True(catchIndex >= 0 && onSavedIndex > catchIndex);
        var catchBody = save.Substring(catchIndex, onSavedIndex - catchIndex);
        Assert.Contains("return;", catchBody);
        Assert.DoesNotContain("OnSaved", catchBody);

        var later = ExtractMethodBody(source, "private async Task LaterAsync()");
        Assert.Contains("if (_saving || _disposed) return;", later);
        Assert.Contains("await OnClose.InvokeAsync();", later);

        var keyDown = ExtractMethodBody(source, "private async Task OnKeyDown(KeyboardEventArgs e)");
        Assert.Contains("e.Key == \"Escape\"", keyDown);
        Assert.Contains("await OnClose.InvokeAsync();", keyDown);
    }

    [Fact]
    public void AdminUsersPanel_v05_uses_all_admin_api_calls_forms_and_self_protection()
    {
        var source = ReadUi("AdminUsersPanel.razor");

        Assert.Contains("@inject IClientSession Session", source);
        Assert.Contains("@implements IDisposable", source);
        Assert.Contains("[Parameter] public EventCallback OnClose", source);
        Assert.Contains("id=\"admin-title\">Пользователи</h2>", source);
        Assert.Contains("id=\"admin-close\"", source);
        Assert.Contains("id=\"admin-retry\"", source);
        Assert.Contains("id=\"admin-add\"", source);
        Assert.Contains("Добавить пользователя", source);

        // Вызовы API — все четыре административных метода.
        Assert.Contains("await Api.GetUsersAsync(_cts.Token)", source);
        Assert.Contains("await Api.CreateUserAsync(request, _cts.Token)", source);
        Assert.Contains("await Api.UpdateUserAsync(target.Id, request, _cts.Token)", source);
        Assert.Contains("await Api.DeleteUserAsync(target.Id, _cts.Token)", source);
        Assert.Contains("new AdminUserCreateRequest(", source);
        Assert.Contains("new AdminUserUpdateRequest(", source);

        // Форма создания: id и лейблы.
        Assert.Contains("id=\"admin-create-form\"", source);
        Assert.Contains("id=\"admin-create-login\"", source);
        Assert.Contains("for=\"admin-create-login\">Логин</label>", source);
        Assert.Contains("id=\"admin-create-name\"", source);
        Assert.Contains("for=\"admin-create-name\">Имя</label>", source);
        Assert.Contains("id=\"admin-create-password\"", source);
        Assert.Contains("for=\"admin-create-password\">Пароль</label>", source);
        Assert.Contains("id=\"admin-create-role\"", source);
        Assert.Contains("for=\"admin-create-role\">Роль</label>", source);
        Assert.Contains("id=\"admin-create-lunch-start\" type=\"time\"", source);
        Assert.Contains("for=\"admin-create-lunch-start\">Начало обеда</label>", source);
        Assert.Contains("id=\"admin-create-lunch-end\" type=\"time\"", source);
        Assert.Contains("for=\"admin-create-lunch-end\">Конец обеда</label>", source);
        Assert.Contains("id=\"admin-create-cancel\"", source);
        Assert.Contains("id=\"admin-create-submit\"", source);

        // Форма редактирования: id и лейблы; новый пароль необязателен; своя роль — disabled.
        Assert.Contains("id=\"admin-edit-form\"", source);
        Assert.Contains("id=\"admin-edit-login\"", source);
        Assert.Contains("id=\"admin-edit-name\"", source);
        Assert.Contains("id=\"admin-edit-role\" class=\"select\" @bind=\"_editRole\" disabled=\"@(_busy || IsEditingSelf)\"", source);
        Assert.Contains("Свою роль изменить нельзя.", source);
        Assert.Contains("id=\"admin-edit-lunch-start\" type=\"time\"", source);
        Assert.Contains("id=\"admin-edit-lunch-end\" type=\"time\"", source);
        Assert.Contains("id=\"admin-edit-password\" type=\"password\"", source);
        Assert.Contains("for=\"admin-edit-password\">Новый пароль</label>", source);
        Assert.Contains("placeholder=\"Пусто — не менять\"", source);
        Assert.Contains("id=\"admin-edit-cancel\"", source);
        Assert.Contains("id=\"admin-edit-submit\"", source);
        Assert.Contains("AdminUsersPolicy.OperatorRoleLabel", source);
        Assert.Contains("AdminUsersPolicy.AdminRoleLabel", source);

        // Подтверждение удаления — внутри панели, role=alertdialog; у своей строки кнопки «Удалить» нет.
        Assert.Contains("id=\"admin-delete-confirm\" class=\"admin-confirm\" role=\"alertdialog\"", source);
        Assert.Contains("id=\"admin-delete-cancel\"", source);
        Assert.Contains("id=\"admin-delete-submit\"", source);
        Assert.Contains("AdminUsersPolicy.IsSelf(user, Session.User)", source);
        Assert.Contains("admin-row-self", source);
        Assert.Contains("admin-self-note", source);
        Assert.Contains(">Это вы</span>", source);
        Assert.Contains("id=\"admin-delete-@user.Id\"", source);
        Assert.Contains("id=\"admin-edit-@user.Id\"", source);

        // Таблица: колонки и форматирование через политику.
        Assert.Contains("<table class=\"admin-table\">", source);
        Assert.Contains("<th scope=\"col\">Логин</th>", source);
        Assert.Contains("<th scope=\"col\">Имя</th>", source);
        Assert.Contains("<th scope=\"col\">Роль</th>", source);
        Assert.Contains("<th scope=\"col\">Обед</th>", source);
        Assert.Contains("<th scope=\"col\">Создан</th>", source);
        Assert.Contains("<th scope=\"col\">Заметок</th>", source);
        Assert.Contains("<th scope=\"col\">Действия</th>", source);
        Assert.Contains("class=\"role-badge @(isAdmin ? \"admin\" : \"operator\")\">@AdminUsersPolicy.RoleLabel(user.Role)</span>", source);
        Assert.Contains("AdminUsersPolicy.LunchLabel(user.LunchStart, user.LunchEnd)", source);
        Assert.Contains("AdminUsersPolicy.CreatedLabel(user.CreatedAt)", source);
        Assert.Contains("@user.NotesCount", source);
        Assert.Contains("Оставьте оба поля обеда пустыми — обед не указан.", source);

        // Валидация и разбор ошибок сервера.
        Assert.Contains("AdminUsersPolicy.ValidateCreate(", source);
        Assert.Contains("AdminUsersPolicy.ValidateUpdate(", source);
        Assert.Contains("AdminUsersPolicy.ReadApiErrors(ApiProblem.ReadErrors(exception), updating: false)", source);
        Assert.Contains("AdminUsersPolicy.ReadApiErrors(ApiProblem.ReadErrors(exception), updating: true)", source);
        Assert.Contains("class=\"alert error\" role=\"alert\"", source);

        // В запросе PUT роль своей учётной записи всегда исходная.
        var saveEdit = ExtractMethodBody(source, "private async Task SaveEditAsync()");
        Assert.Contains("var role = IsEditingSelf ? AdminUsersPolicy.NormalizeRole(target.Role) : AdminUsersPolicy.NormalizeRole(_editRole);", saveEdit);
        Assert.Contains("string.IsNullOrEmpty(_editPassword) ? null : _editPassword", saveEdit);

        // Защита от удаления себя — и в UI-обработчиках.
        var askDelete = ExtractMethodBody(source, "private void AskDelete(AdminUserDto user)");
        Assert.Contains("if (AdminUsersPolicy.IsSelf(user, Session.User)) return;", askDelete);
        var confirmDelete = ExtractMethodBody(source, "private async Task ConfirmDeleteAsync()");
        Assert.Contains("if (AdminUsersPolicy.IsSelf(target, Session.User)) return;", confirmDelete);

        // Фокус-ловушка и закрытие по Escape (сначала — подтверждение удаления).
        Assert.Contains("ModalFocus.TrapAsync(JS, ModalFocus.AdminUsersModalId)", source);
        Assert.Contains("ModalFocus.ReleaseAsync(JS, ModalFocus.AdminUsersModalId)", source);
        var keyDown = ExtractMethodBody(source, "private async Task OnKeyDown(KeyboardEventArgs e)");
        Assert.Contains("if (_deleteTarget is not null)", keyDown);
        Assert.Contains("CancelDelete();", keyDown);
        Assert.Contains("await OnClose.InvokeAsync();", keyDown);
    }

    [Fact]
    public void V05_css_uses_redesign_tokens_and_modal_styles()
    {
        var css = ReadUi(Path.Combine("wwwroot", "css", "app.css"));

        const string marker = "v0.5: lunch prompt & admin panel";
        var start = css.IndexOf(marker, StringComparison.Ordinal);
        Assert.True(start >= 0, "В app.css нет секции v0.5.");
        var nextSection = css.IndexOf("/* =====", start + marker.Length, StringComparison.Ordinal);
        var section = nextSection > start ? css.Substring(start, nextSection - start) : css.Substring(start);

        // Все нужные классы объявлены, цвета — только через токены (без hex/rgb/hsl в секции v0.5).
        foreach (var selector in new[]
                 {
                     ".modal.lunch-prompt", ".lunch-prompt-text", ".modal.admin-panel", ".admin-toolbar",
                     ".admin-form", ".admin-form-title", ".admin-form-user", ".admin-lunch-row",
                     ".admin-table-wrap", ".admin-table", ".admin-login", ".admin-notes",
                     ".admin-row-actions", ".admin-self-note", ".role-badge", ".role-badge.admin",
                     ".admin-confirm", ".admin-confirm-actions", ".admin-row-self",
                 })
        {
            Assert.Contains(selector, section);
        }

        Assert.DoesNotContain("rgba(", section);
        Assert.DoesNotContain("rgb(", section);
        Assert.DoesNotContain("hsl(", section);
        var withoutComments = System.Text.RegularExpressions.Regex.Replace(section, @"/\*.*?\*/", string.Empty,
            System.Text.RegularExpressions.RegexOptions.Singleline);
        Assert.False(System.Text.RegularExpressions.Regex.IsMatch(withoutComments, @"#[0-9a-fA-F]{3,8}\b"),
            "В секции v0.5 app.css не должно быть захардкоженных hex-цветов — только var(--token).");
        Assert.Contains("var(--", section);
    }

    [Fact]
    public void Time_input_handlers_normalize_webview_value_and_debug_file_writes_are_removed()
    {
        // Blazor WebView2 отдаёт <input type="time" step="60"> в @onchange как "HH:mm:00", поэтому все
        // 8 обработчиков времени обязаны прогнать значение через LunchSchedule.NormalizeInput.
        var prompt = ReadUi("LunchPromptDialog.razor");
        var settings = ReadUi("SettingsDialog.razor");
        var admin = ReadUi("AdminUsersPanel.razor");

        foreach (var (source, signature) in new[]
                 {
                     (prompt, "private void OnStartChanged(ChangeEventArgs e)"),
                     (prompt, "private void OnEndChanged(ChangeEventArgs e)"),
                     (settings, "private void OnLunchStartChanged(ChangeEventArgs e)"),
                     (settings, "private void OnLunchEndChanged(ChangeEventArgs e)"),
                     (admin, "private void OnCreateLunchStartChanged(ChangeEventArgs e)"),
                     (admin, "private void OnCreateLunchEndChanged(ChangeEventArgs e)"),
                     (admin, "private void OnEditLunchStartChanged(ChangeEventArgs e)"),
                     (admin, "private void OnEditLunchEndChanged(ChangeEventArgs e)"),
                 })
        {
            var body = ExtractMethodBody(source, signature);
            Assert.Contains("LunchSchedule.NormalizeInput(e.Value?.ToString())", body);
            Assert.DoesNotContain("e.Value?.ToString() ?? string.Empty", body);
        }

        // Разметка: все поля времени привязаны к этим обработчикам.
        Assert.Contains("id=\"lunch-prompt-start\" type=\"time\" step=\"60\" value=\"@_start\" @onchange=\"OnStartChanged\"", prompt);
        Assert.Contains("id=\"lunch-prompt-end\" type=\"time\" step=\"60\" value=\"@_end\" @onchange=\"OnEndChanged\"", prompt);
        Assert.Contains("id=\"st-lunch-start\" type=\"time\" step=\"60\" value=\"@_lunchStart\" @onchange=\"OnLunchStartChanged\"", settings);
        Assert.Contains("id=\"st-lunch-end\" type=\"time\" step=\"60\" value=\"@_lunchEnd\" @onchange=\"OnLunchEndChanged\"", settings);
        Assert.Contains("id=\"admin-create-lunch-start\" type=\"time\" step=\"60\" value=\"@_createLunchStart\" @onchange=\"OnCreateLunchStartChanged\"", admin);
        Assert.Contains("id=\"admin-create-lunch-end\" type=\"time\" step=\"60\" value=\"@_createLunchEnd\" @onchange=\"OnCreateLunchEndChanged\"", admin);
        Assert.Contains("id=\"admin-edit-lunch-start\" type=\"time\" step=\"60\" value=\"@_editLunchStart\" @onchange=\"OnEditLunchStartChanged\"", admin);
        Assert.Contains("id=\"admin-edit-lunch-end\" type=\"time\" step=\"60\" value=\"@_editLunchEnd\" @onchange=\"OnEditLunchEndChanged\"", admin);

        // Временные отладочные записи в файл из UI-исходников удалены полностью.
        foreach (var file in SourceFiles(Path.Combine("client", "UI"), ".razor", ".cs"))
        {
            var text = File.ReadAllText(file);
            Assert.False(text.Contains("sn-dbg-change", StringComparison.Ordinal),
                $"В {Path.GetRelativePath(RepoRoot(), file)} остался временный отладочный вывод sn-dbg-change.");
            Assert.False(text.Contains("File.AppendAllText", StringComparison.Ordinal),
                $"В {Path.GetRelativePath(RepoRoot(), file)} осталась отладочная запись File.AppendAllText.");
        }
    }
}
