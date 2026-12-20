using System.Reflection;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;
using ShiftNote.Client;
using ShiftNote.Shared;
using ShiftNote.UI;
using Xunit;

namespace ShiftNote.Client.Tests;

/// <summary>
/// Волна v0.5 «Обед при старте»: чистая политика LunchPromptPolicy (когда показывать окно «Когда у вас обед?»
/// и как проверять его поля), поведение LunchPromptDialog (дефолт 14:00–15:00, сохранение, ошибки, «Позже»/Escape)
/// и MainScreen (автопоказ после успешной загрузки расписания, один раз за сессию входа, не при ошибке API).
/// Компоненты Razor инстанцируются напрямую через рефлексию: без bUnit, сети и рендера.
/// </summary>
public sealed class LunchPromptPolicyTests
{
    // --- Политика ---------------------------------------------------------------------------------

    [Fact]
    public void Policy_defaults_are_14_00_and_15_00()
    {
        Assert.Equal("14:00", LunchPromptPolicy.DefaultStart);
        Assert.Equal("15:00", LunchPromptPolicy.DefaultEnd);
        Assert.Equal("Когда у вас обед?", LunchPromptPolicy.Title);
    }

    [Fact]
    public void Policy_is_lunch_missing_only_when_both_fields_are_empty()
    {
        Assert.True(LunchPromptPolicy.IsLunchMissing(null));
        Assert.True(LunchPromptPolicy.IsLunchMissing(new ScheduleDto(null, null)));
        Assert.True(LunchPromptPolicy.IsLunchMissing(new ScheduleDto("", "")));
        Assert.True(LunchPromptPolicy.IsLunchMissing(new ScheduleDto("   ", null)));
        Assert.False(LunchPromptPolicy.IsLunchMissing(new ScheduleDto("14:00", "15:00")));
        Assert.False(LunchPromptPolicy.IsLunchMissing(new ScheduleDto("14:00", null)));
        Assert.False(LunchPromptPolicy.IsLunchMissing(new ScheduleDto(null, "15:00")));
    }

    [Fact]
    public void Policy_needs_decision_once_per_user_in_login_session()
    {
        Assert.True(LunchPromptPolicy.NeedsDecision(null, 5));
        Assert.True(LunchPromptPolicy.NeedsDecision(4, 5));
        Assert.False(LunchPromptPolicy.NeedsDecision(5, 5));
        // Без пользователя (сессия не авторизована) решение не принимается.
        Assert.False(LunchPromptPolicy.NeedsDecision(null, null));
        Assert.False(LunchPromptPolicy.NeedsDecision(5, null));
    }

    [Fact]
    public void Policy_should_show_only_when_lunch_window_and_schedule_are_missing()
    {
        var lunch = new LunchWindow(new TimeOnly(14, 0), new TimeOnly(15, 0));

        Assert.True(LunchPromptPolicy.ShouldShow(new ScheduleDto(null, null), null));
        Assert.True(LunchPromptPolicy.ShouldShow(new ScheduleDto("", ""), null));
        Assert.True(LunchPromptPolicy.ShouldShow(null, null));

        // Обед уже задан — окно не нужно.
        Assert.False(LunchPromptPolicy.ShouldShow(new ScheduleDto("14:00", "15:00"), lunch));
        // Некорректный обед (LunchWindow == null), но поля заполнены — это не «обед не указан».
        Assert.False(LunchPromptPolicy.ShouldShow(new ScheduleDto("15:00", "14:00"), null));
        Assert.False(LunchPromptPolicy.ShouldShow(new ScheduleDto("14:00", null), null));
        // Окно обеда уже есть — не показываем даже при пустом расписании.
        Assert.False(LunchPromptPolicy.ShouldShow(new ScheduleDto(null, null), lunch));
    }

    [Fact]
    public void Policy_validate_accepts_valid_values_and_delegates_to_lunch_schedule()
    {
        var valid = LunchPromptPolicy.Validate("13:30", "14:15");
        Assert.True(valid.IsValid);
        Assert.True(valid.IsEnabled);
        Assert.Equal("13:30", valid.LunchStart);
        Assert.Equal("14:15", valid.LunchEnd);

        var half = LunchPromptPolicy.Validate("14:00", "");
        Assert.False(half.IsValid);
        Assert.Equal(LunchSchedule.EndMissingError, half.EndError);

        var inverted = LunchPromptPolicy.Validate("15:00", "14:00");
        Assert.False(inverted.IsValid);
        Assert.Equal(LunchSchedule.EndBeforeStartError, inverted.EndError);

        var badFormat = LunchPromptPolicy.Validate("25:99", "14:00");
        Assert.False(badFormat.IsValid);
        Assert.Equal(LunchSchedule.StartFormatError, badFormat.StartError);
    }

    [Fact]
    public void Policy_validate_rejects_both_empty_with_hint_to_press_later()
    {
        foreach (var (start, end) in new[] { ("", ""), (null, null), ("   ", "") })
        {
            var validation = LunchPromptPolicy.Validate(start, end);
            Assert.False(validation.IsValid);
            Assert.False(validation.IsEnabled);
            Assert.Equal(LunchPromptPolicy.EmptyError, validation.StartError);
            Assert.Null(validation.EndError);
        }
    }

    // --- LunchPromptDialog ------------------------------------------------------------------------

    [Fact]
    public void Dialog_prefills_14_00_and_15_00()
    {
        using var dialog = CreateDialog(new FakeApi(), new Probe(), new Probe());

        Assert.Equal("14:00", Field<string>(dialog, "_start"));
        Assert.Equal("15:00", Field<string>(dialog, "_end"));
        Assert.Null(Field<string?>(dialog, "_startError"));
        Assert.Null(Field<string?>(dialog, "_endError"));
        Assert.Null(Field<string?>(dialog, "_error"));
        Assert.False(Field<bool>(dialog, "_saving"));
    }

    [Fact]
    public async Task Dialog_save_sends_prefilled_lunch_and_invokes_OnSaved_with_saved_schedule()
    {
        var api = new FakeApi();
        var saved = new Probe();
        var closed = new Probe();
        using var dialog = CreateDialog(api, saved, closed);

        await Call(dialog, "SaveAsync");

        var write = Assert.Single(api.ScheduleSaves);
        Assert.Equal("14:00", write.LunchStart);
        Assert.Equal("15:00", write.LunchEnd);
        Assert.Equal(1, saved.Calls);
        var schedule = Assert.IsType<ScheduleDto>(saved.LastArgument);
        Assert.Equal("14:00", schedule.LunchStart);
        Assert.Equal("15:00", schedule.LunchEnd);
        Assert.Equal(0, closed.Calls);
        Assert.False(Field<bool>(dialog, "_saving"));
        Assert.Null(Field<string?>(dialog, "_error"));
    }

    [Fact]
    public async Task Dialog_save_sends_user_edited_times()
    {
        var api = new FakeApi();
        var saved = new Probe();
        using var dialog = CreateDialog(api, saved, new Probe());
        SetField(dialog, "_start", "12:30");
        SetField(dialog, "_end", "13:15");

        await Call(dialog, "SaveAsync");

        var write = Assert.Single(api.ScheduleSaves);
        Assert.Equal("12:30", write.LunchStart);
        Assert.Equal("13:15", write.LunchEnd);
        Assert.Equal(1, saved.Calls);
    }

    [Fact]
    public async Task Dialog_save_blocks_empty_or_inverted_lunch_without_api_call()
    {
        var api = new FakeApi();
        var saved = new Probe();
        var closed = new Probe();
        using var dialog = CreateDialog(api, saved, closed);

        SetField(dialog, "_start", "15:00");
        SetField(dialog, "_end", "14:00");
        await Call(dialog, "SaveAsync");
        Assert.Equal(LunchSchedule.EndBeforeStartError, Field<string?>(dialog, "_endError"));
        Assert.Null(Field<string?>(dialog, "_error"));

        SetField(dialog, "_start", "");
        SetField(dialog, "_end", "");
        await Call(dialog, "SaveAsync");
        Assert.Equal(LunchPromptPolicy.EmptyError, Field<string?>(dialog, "_startError"));

        Assert.Empty(api.ScheduleSaves);
        Assert.Equal(0, saved.Calls);
        Assert.Equal(0, closed.Calls);
    }

    [Fact]
    public async Task Dialog_server_failure_shows_error_and_keeps_dialog_open()
    {
        var api = new FakeApi { FailSaveSchedule = true };
        var saved = new Probe();
        var closed = new Probe();
        using var dialog = CreateDialog(api, saved, closed);

        await Call(dialog, "SaveAsync");

        Assert.Empty(api.ScheduleSaves);
        Assert.Equal(0, saved.Calls);
        Assert.Equal(0, closed.Calls);
        var error = Field<string?>(dialog, "_error");
        Assert.NotNull(error);
        Assert.Contains("Не удалось сохранить обед (фейк).", error!);
        Assert.False(Field<bool>(dialog, "_saving"));
        Assert.Equal("14:00", Field<string>(dialog, "_start"));
        Assert.Equal("15:00", Field<string>(dialog, "_end"));
    }

    [Fact]
    public async Task Dialog_problem_json_field_errors_are_shown_under_fields()
    {
        var api = new FakeApi
        {
            SaveScheduleFailure = new ApiException(
                System.Net.HttpStatusCode.BadRequest,
                "Проверьте значения полей.",
                errors: new Dictionary<string, string[]> { ["lunchEnd"] = new[] { "Конец обеда должен быть позже начала." } }),
        };
        var saved = new Probe();
        using var dialog = CreateDialog(api, saved, new Probe());
        SetField(dialog, "_start", "16:00");
        SetField(dialog, "_end", "17:00");

        await Call(dialog, "SaveAsync");

        Assert.Equal(0, saved.Calls);
        Assert.Equal("Конец обеда должен быть позже начала.", Field<string?>(dialog, "_endError"));
        Assert.Null(Field<string?>(dialog, "_startError"));
        Assert.NotNull(Field<string?>(dialog, "_error"));
        Assert.False(Field<bool>(dialog, "_saving"));
    }

    [Fact]
    public async Task Dialog_later_and_escape_close_without_saving_and_are_ignored_while_saving()
    {
        var api = new FakeApi();
        var saved = new Probe();
        var closed = new Probe();
        using var dialog = CreateDialog(api, saved, closed);

        await Call(dialog, "LaterAsync");
        Assert.Equal(1, closed.Calls);

        await Call(dialog, "OnKeyDown", new KeyboardEventArgs { Key = "Escape" });
        Assert.Equal(2, closed.Calls);

        // Пока идёт сохранение, «Позже» и Escape игнорируются.
        SetField(dialog, "_saving", true);
        await Call(dialog, "LaterAsync");
        await Call(dialog, "OnKeyDown", new KeyboardEventArgs { Key = "Escape" });
        Assert.Equal(2, closed.Calls);

        SetField(dialog, "_saving", false);
        await Call(dialog, "OnKeyDown", new KeyboardEventArgs { Key = "Enter" });
        Assert.Equal(2, closed.Calls);

        Assert.Empty(api.ScheduleSaves);
        Assert.Equal(0, saved.Calls);
    }

    [Fact]
    public void Dialog_dispose_cancels_and_releases_focus_trap()
    {
        Assert.True(typeof(IDisposable).IsAssignableFrom(typeof(LunchPromptDialog)));
        var js = new NullJsRuntime();
        var dialog = new LunchPromptDialog();
        Inject(dialog, "Api", new FakeApi());
        Inject(dialog, "JS", js);

        dialog.Dispose();
        dialog.Dispose();

        Assert.True(Field<bool>(dialog, "_disposed"));
        var call = Assert.Single(js.Calls);
        Assert.Contains("lunch-prompt-modal", call);
    }

    // --- MainScreen: автопоказ окна обеда ---------------------------------------------------------

    [Fact]
    public async Task MainScreen_successful_schedule_without_lunch_opens_prompt_once_per_session()
    {
        var api = new FakeApi();
        api.SetSchedule(null, null);
        var session = new FakeSession { IsAuthenticated = true, User = new UserDto(7, "operator7", "Оператор 7") };
        await using var screen = CreateScreen(api, session);

        await Call(screen, "LoadScheduleAsync", 0, Lifetime(screen).Token);

        Assert.True(Field<bool>(screen, "_lunchPromptOpen"));
        Assert.Equal(7, Field<int?>(screen, "_lunchPromptUserId"));
        Assert.Null(Field<LunchWindow?>(screen, "_lunch"));

        // «Позже»/Escape: окно закрывается и в этой сессии входа больше не открывается.
        Invoke(screen, "CloseLunchPrompt");
        Assert.False(Field<bool>(screen, "_lunchPromptOpen"));

        await Call(screen, "LoadScheduleAsync", 0, Lifetime(screen).Token);
        Assert.False(Field<bool>(screen, "_lunchPromptOpen"));
    }

    [Fact]
    public async Task MainScreen_prompt_is_not_reopened_after_lunch_saved()
    {
        var api = new FakeApi();
        api.SetSchedule("", "");
        var session = new FakeSession { IsAuthenticated = true, User = new UserDto(1, "operator1", "Оператор 1") };
        await using var screen = CreateScreen(api, session);
        await Call(screen, "LoadScheduleAsync", 0, Lifetime(screen).Token);
        Assert.True(Field<bool>(screen, "_lunchPromptOpen"));

        Invoke(screen, "OnLunchPromptSaved", new ScheduleDto("13:00", "14:00"));

        Assert.False(Field<bool>(screen, "_lunchPromptOpen"));
        var lunch = Field<LunchWindow?>(screen, "_lunch");
        Assert.NotNull(lunch);
        Assert.Equal(new TimeOnly(13, 0), lunch!.Start);
        Assert.Equal(new TimeOnly(14, 0), lunch.End);
        Assert.True(Field<bool>(screen, "_clockNeeded"));

        await Call(screen, "LoadScheduleAsync", 0, Lifetime(screen).Token);
        Assert.False(Field<bool>(screen, "_lunchPromptOpen"));
    }

    [Fact]
    public async Task MainScreen_schedule_with_lunch_does_not_open_prompt_and_clearing_later_does_not_reask()
    {
        var api = new FakeApi();
        api.SetSchedule("14:00", "15:00");
        var session = new FakeSession { IsAuthenticated = true, User = new UserDto(1, "operator1", "Оператор 1") };
        await using var screen = CreateScreen(api, session);

        await Call(screen, "LoadScheduleAsync", 0, Lifetime(screen).Token);
        Assert.False(Field<bool>(screen, "_lunchPromptOpen"));
        Assert.NotNull(Field<LunchWindow?>(screen, "_lunch"));
        Assert.Equal(1, Field<int?>(screen, "_lunchPromptUserId"));

        // Решение для этого входа уже принято: если обед убрали в настройках, окно при перечитывании не всплывает.
        api.SetSchedule(null, null);
        await Call(screen, "LoadScheduleAsync", 0, Lifetime(screen).Token);
        Assert.Null(Field<LunchWindow?>(screen, "_lunch"));
        Assert.False(Field<bool>(screen, "_lunchPromptOpen"));
    }

    [Fact]
    public async Task MainScreen_schedule_api_error_does_not_open_prompt_and_retry_opens_it()
    {
        var api = new FakeApi { FailGetSchedule = true };
        var session = new FakeSession { IsAuthenticated = true, User = new UserDto(1, "operator1", "Оператор 1") };
        await using var screen = CreateScreen(api, session);

        await Call(screen, "LoadScheduleAsync", 0, Lifetime(screen).Token);

        Assert.False(Field<bool>(screen, "_lunchPromptOpen"));
        Assert.Null(Field<int?>(screen, "_lunchPromptUserId"));

        api.FailGetSchedule = false;
        api.SetSchedule(null, null);
        await Call(screen, "LoadScheduleAsync", 0, Lifetime(screen).Token);

        Assert.True(Field<bool>(screen, "_lunchPromptOpen"));
    }

    [Fact]
    public async Task MainScreen_clear_ui_state_resets_prompt_decision_for_next_login()
    {
        var api = new FakeApi();
        api.SetSchedule(null, null);
        var session = new FakeSession { IsAuthenticated = true, User = new UserDto(3, "operator3", "Оператор 3") };
        await using var screen = CreateScreen(api, session);
        await Call(screen, "LoadScheduleAsync", 0, Lifetime(screen).Token);
        Assert.True(Field<bool>(screen, "_lunchPromptOpen"));

        Invoke(screen, "ClearUiState");

        Assert.False(Field<bool>(screen, "_lunchPromptOpen"));
        Assert.Null(Field<int?>(screen, "_lunchPromptUserId"));

        // Новый вход (тот же или другой пользователь) — окно снова спрашивается.
        await Call(screen, "LoadScheduleAsync", 0, Lifetime(screen).Token);
        Assert.True(Field<bool>(screen, "_lunchPromptOpen"));
    }

    [Fact]
    public async Task MainScreen_prompt_is_skipped_when_settings_open_or_session_not_authenticated()
    {
        var api = new FakeApi();
        api.SetSchedule(null, null);

        var anonymous = new FakeSession { IsAuthenticated = false, User = null };
        await using (var screen = CreateScreen(api, anonymous))
        {
            await Call(screen, "LoadScheduleAsync", 0, Lifetime(screen).Token);
            Assert.False(Field<bool>(screen, "_lunchPromptOpen"));
            Assert.Null(Field<int?>(screen, "_lunchPromptUserId"));
        }

        var session = new FakeSession { IsAuthenticated = true, User = new UserDto(1, "operator1", "Оператор 1") };
        await using var withSettings = CreateScreen(api, session);
        SetField(withSettings, "_settingsOpen", true);
        await Call(withSettings, "LoadScheduleAsync", 0, Lifetime(withSettings).Token);
        Assert.False(Field<bool>(withSettings, "_lunchPromptOpen"));
    }

    [Fact]
    public async Task MainScreen_dispose_closes_prompt()
    {
        var api = new FakeApi();
        api.SetSchedule(null, null);
        var session = new FakeSession { IsAuthenticated = true, User = new UserDto(1, "operator1", "Оператор 1") };
        var screen = CreateScreen(api, session);
        await Call(screen, "LoadScheduleAsync", 0, Lifetime(screen).Token);
        Assert.True(Field<bool>(screen, "_lunchPromptOpen"));

        await screen.DisposeAsync();

        Assert.False(Field<bool>(screen, "_lunchPromptOpen"));
    }

    // --- Рефлексия --------------------------------------------------------------------------------

    private static LunchPromptDialog CreateDialog(FakeApi api, Probe saved, Probe closed)
    {
        var dialog = new LunchPromptDialog();
        Inject(dialog, "Api", api);
        Inject(dialog, "JS", new NullJsRuntime());
        Inject(dialog, "OnSaved", EventCallback.Factory.Create<ScheduleDto>(saved, value => saved.Record(value)));
        Inject(dialog, "OnClose", EventCallback.Factory.Create(closed, () => closed.Record(null)));
        return dialog;
    }

    private static MainScreen CreateScreen(FakeApi api, FakeSession session)
    {
        var screen = new MainScreen();
        Inject(screen, "Api", api);
        Inject(screen, "Native", new FakeNative());
        Inject(screen, "Session", session);
        return screen;
    }

    private static CancellationTokenSource Lifetime(MainScreen screen) => Field<CancellationTokenSource>(screen, "_lifetime");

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

    private static object? Invoke(object component, string methodName, params object?[] args)
    {
        var method = component.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException($"Не найден метод {methodName} у {component.GetType().Name}");
        return method.Invoke(component, args);
    }

    /// <summary>Приёмник EventCallback: считает вызовы и запоминает последний аргумент без рендера компонента.</summary>
    private sealed class Probe : IHandleEvent
    {
        public int Calls { get; private set; }

        public object? LastArgument { get; private set; }

        public void Record(object? argument)
        {
            Calls++;
            LastArgument = argument;
        }

        public Task HandleEventAsync(EventCallbackWorkItem item, object? arg) => item.InvokeAsync(arg);

        public Task StateHasChanged() => Task.CompletedTask;
    }

    /// <summary>IJSRuntime-заглушка: запоминает скрипты eval от ModalFocus, ничего не выполняет.</summary>
    private sealed class NullJsRuntime : IJSRuntime
    {
        public List<string> Calls { get; } = new();

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args)
        {
            Calls.Add(identifier + ":" + string.Join("|", args?.Select(a => a?.ToString()) ?? Array.Empty<string>()));
            return ValueTask.FromResult(default(TValue)!);
        }

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args)
            => InvokeAsync<TValue>(identifier, args);
    }
}
