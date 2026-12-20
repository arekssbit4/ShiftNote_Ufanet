using System.Reflection;
using Microsoft.AspNetCore.Components;
using ShiftNote.Shared;
using ShiftNote.UI;
using Xunit;

namespace ShiftNote.Client.Tests;

/// <summary>
/// Волна фиксов v0.3 (вердикт Strict Reviewer):
/// 1) сбой Store.SaveAsync (AutostartApplyException: settings.json записан, реестр — нет) не отменяет
///    сохранение обеда и громкости, а итоговое сообщение перечисляет все три результата;
/// 3) после сохранения SettingsDialog вызывает OnSaved, MainScreen сразу перечитывает обед и громкость
///    (диалог ещё открыт), кнопка «Отмена» после успеха называется «Закрыть».
/// Компоненты инстанцируются напрямую через рефлексию (как в SoundSettingsTests): без bUnit и сети.
/// </summary>
public sealed class SettingsDialogSaveFlowTests
{
    // --- SettingsDialog: независимое сохранение трёх источников ----------------------------------------

    [Fact]
    public async Task SettingsDialog_autostart_failure_still_saves_lunch_and_sound_and_lists_all_results()
    {
        var api = new FakeApi();
        api.SetSound(40);
        api.SetSchedule("14:00", "15:00");
        var store = new FakeAppSettingsStore();
        store.FailSaveWithAutostart = true;
        using var dialog = CreateDialog(store, api);
        await Call(dialog, "LoadAsync");
        SetField(dialog, "_soundVolume", 75);

        await Call(dialog, "SaveAsync");

        // settings.json записан до ошибки реестра (как в AppSettingsStore), обед и громкость ушли на сервер.
        Assert.Single(store.Saved);
        var savedLunch = Assert.Single(api.ScheduleSaves);
        Assert.Equal("14:00", savedLunch.LunchStart);
        Assert.Equal("15:00", savedLunch.LunchEnd);
        Assert.Equal(new[] { 75 }, api.SoundSaves);

        Assert.False(Field<bool>(dialog, "_saved"));
        Assert.False(Field<bool>(dialog, "_saving"));
        var error = Field<string?>(dialog, "_saveError");
        Assert.NotNull(error);
        Assert.Contains("автозапуск не применён", error!);
        Assert.Contains("Обед сохранён.", error!);
        Assert.Contains("Громкость звука сохранена.", error!);
        Assert.DoesNotContain("Локальные настройки сохранены, но", error!);
    }

    [Fact]
    public async Task SettingsDialog_autostart_failure_with_sound_failure_lists_autostart_sound_and_lunch_saved()
    {
        var api = new FakeApi();
        api.SetSound(40);
        api.FailSaveSound = true;
        var store = new FakeAppSettingsStore();
        store.FailSaveWithAutostart = true;
        using var dialog = CreateDialog(store, api);
        await Call(dialog, "LoadAsync");
        SetField(dialog, "_soundVolume", 70);

        await Call(dialog, "SaveAsync");

        Assert.Single(api.ScheduleSaves);
        Assert.Empty(api.SoundSaves);
        Assert.False(Field<bool>(dialog, "_saved"));
        var error = Field<string?>(dialog, "_saveError");
        Assert.NotNull(error);
        Assert.Contains("автозапуск не применён", error!);
        Assert.Contains("Обед сохранён.", error!);
        Assert.Contains("Громкость звука не сохранена: ", error!);
        Assert.Contains("Не удалось сохранить громкость (фейк).", error!);
    }

    [Fact]
    public async Task SettingsDialog_autostart_failure_with_lunch_failure_lists_autostart_lunch_and_sound_saved()
    {
        var api = new FakeApi();
        api.SetSound(40);
        api.SetSchedule("14:00", "15:00");
        api.FailSaveSchedule = true;
        var store = new FakeAppSettingsStore();
        store.FailSaveWithAutostart = true;
        using var dialog = CreateDialog(store, api);
        await Call(dialog, "LoadAsync");
        SetField(dialog, "_soundVolume", 65);

        await Call(dialog, "SaveAsync");

        Assert.Empty(api.ScheduleSaves);
        Assert.Equal(new[] { 65 }, api.SoundSaves);
        Assert.False(Field<bool>(dialog, "_saved"));
        var error = Field<string?>(dialog, "_saveError");
        Assert.NotNull(error);
        Assert.Contains("автозапуск не применён", error!);
        Assert.Contains("Обед не сохранён: ", error!);
        Assert.Contains("Не удалось сохранить обед (фейк).", error!);
        Assert.Contains("Громкость звука сохранена.", error!);
    }

    [Fact]
    public async Task SettingsDialog_lunch_failure_with_saved_sound_says_volume_saved()
    {
        var api = new FakeApi();
        api.SetSound(40);
        api.SetSchedule("14:00", "15:00");
        api.FailSaveSchedule = true;
        var store = new FakeAppSettingsStore();
        using var dialog = CreateDialog(store, api);
        var probe = new CallbackProbe();
        Inject(dialog, "OnSaved", EventCallback.Factory.Create(probe, () => probe.Calls++));
        await Call(dialog, "LoadAsync");
        SetField(dialog, "_soundVolume", 60);

        await Call(dialog, "SaveAsync");

        Assert.Single(store.Saved);
        Assert.Empty(api.ScheduleSaves);
        Assert.Equal(new[] { 60 }, api.SoundSaves);
        Assert.Equal(1, probe.Calls);
        Assert.False(Field<bool>(dialog, "_saved"));
        var error = Field<string?>(dialog, "_saveError");
        Assert.NotNull(error);
        Assert.Contains("Локальные настройки сохранены, но обед сохранить не удалось: ", error!);
        Assert.Contains("Не удалось сохранить обед (фейк).", error!);
        Assert.Contains("Громкость звука сохранена.", error!);
    }

    [Fact]
    public async Task SettingsDialog_local_store_failure_still_attempts_lunch_and_sound()
    {
        var api = new FakeApi();
        api.SetSound(40);
        api.SetSchedule("14:00", "15:00");
        var store = new FakeAppSettingsStore();
        store.FailSave = true;
        using var dialog = CreateDialog(store, api);
        await Call(dialog, "LoadAsync");
        SetField(dialog, "_soundVolume", 80);

        await Call(dialog, "SaveAsync");

        Assert.Empty(store.Saved);
        Assert.Single(api.ScheduleSaves);
        Assert.Equal(new[] { 80 }, api.SoundSaves);
        Assert.False(Field<bool>(dialog, "_saved"));
        var error = Field<string?>(dialog, "_saveError");
        Assert.NotNull(error);
        Assert.Contains("Не удалось сохранить настройки (фейк).", error!);
        Assert.Contains("Обед сохранён.", error!);
        Assert.Contains("Громкость звука сохранена.", error!);
    }

    [Fact]
    public async Task SettingsDialog_all_three_failures_are_all_reported()
    {
        var api = new FakeApi();
        api.SetSound(40);
        api.SetSchedule("14:00", "15:00");
        api.FailSaveSchedule = true;
        api.FailSaveSound = true;
        var store = new FakeAppSettingsStore();
        store.FailSave = true;
        using var dialog = CreateDialog(store, api);
        await Call(dialog, "LoadAsync");

        await Call(dialog, "SaveAsync");

        Assert.False(Field<bool>(dialog, "_saved"));
        Assert.False(Field<bool>(dialog, "_saving"));
        var error = Field<string?>(dialog, "_saveError");
        Assert.NotNull(error);
        Assert.Contains("Не удалось сохранить настройки (фейк).", error!);
        Assert.Contains("Обед не сохранён: Не удалось сохранить обед (фейк).", error!);
        Assert.Contains("Громкость звука не сохранена: Не удалось сохранить громкость (фейк).", error!);
    }

    // --- SettingsDialog: OnSaved и кнопка «Закрыть» ----------------------------------------------------

    [Fact]
    public async Task SettingsDialog_successful_save_invokes_OnSaved_once_and_switches_button_to_close()
    {
        var api = new FakeApi();
        api.SetSound(40);
        api.SetSchedule("14:00", "15:00");
        var store = new FakeAppSettingsStore();
        using var dialog = CreateDialog(store, api);
        var probe = new CallbackProbe();
        Inject(dialog, "OnSaved", EventCallback.Factory.Create(probe, () => probe.Calls++));
        Assert.Equal("Отмена", Prop<string>(dialog, "CancelLabel"));

        await Call(dialog, "LoadAsync");
        await Call(dialog, "SaveAsync");

        Assert.True(Field<bool>(dialog, "_saved"));
        Assert.Null(Field<string?>(dialog, "_saveError"));
        Assert.Equal(1, probe.Calls);
        Assert.Equal("Закрыть", Prop<string>(dialog, "CancelLabel"));
    }

    [Fact]
    public async Task SettingsDialog_partial_save_invokes_OnSaved_so_MainScreen_reloads_what_was_saved()
    {
        var api = new FakeApi();
        api.SetSound(40);
        api.SetSchedule("14:00", "15:00");
        api.FailSaveSound = true;
        var store = new FakeAppSettingsStore();
        using var dialog = CreateDialog(store, api);
        var probe = new CallbackProbe();
        Inject(dialog, "OnSaved", EventCallback.Factory.Create(probe, () => probe.Calls++));

        await Call(dialog, "LoadAsync");
        SetField(dialog, "_soundVolume", 70);
        await Call(dialog, "SaveAsync");

        Assert.Single(api.ScheduleSaves);
        Assert.Equal(1, probe.Calls);
        Assert.False(Field<bool>(dialog, "_saved"));
        Assert.Equal("Отмена", Prop<string>(dialog, "CancelLabel"));
    }

    [Fact]
    public async Task SettingsDialog_autostart_failure_with_lunch_and_sound_saved_invokes_OnSaved()
    {
        var api = new FakeApi();
        api.SetSound(40);
        api.SetSchedule("14:00", "15:00");
        var store = new FakeAppSettingsStore();
        store.FailSaveWithAutostart = true;
        using var dialog = CreateDialog(store, api);
        var probe = new CallbackProbe();
        Inject(dialog, "OnSaved", EventCallback.Factory.Create(probe, () => probe.Calls++));

        await Call(dialog, "LoadAsync");
        SetField(dialog, "_soundVolume", 75);
        await Call(dialog, "SaveAsync");

        Assert.Single(api.ScheduleSaves);
        Assert.Equal(new[] { 75 }, api.SoundSaves);
        Assert.Equal(1, probe.Calls);
    }

    [Fact]
    public async Task SettingsDialog_invalid_lunch_does_not_save_or_invoke_OnSaved()
    {
        var api = new FakeApi();
        api.SetSound(40);
        api.SetSchedule("14:00", "15:00");
        var store = new FakeAppSettingsStore();
        using var dialog = CreateDialog(store, api);
        var probe = new CallbackProbe();
        Inject(dialog, "OnSaved", EventCallback.Factory.Create(probe, () => probe.Calls++));

        await Call(dialog, "LoadAsync");
        SetField(dialog, "_lunchStart", "14:00");
        SetField(dialog, "_lunchEnd", "");
        await Call(dialog, "SaveAsync");

        Assert.Empty(store.Saved);
        Assert.Empty(api.ScheduleSaves);
        Assert.Empty(api.SoundSaves);
        Assert.Equal(0, probe.Calls);
        Assert.NotNull(Field<string?>(dialog, "_lunchEndError"));
        Assert.Equal("Отмена", Prop<string>(dialog, "CancelLabel"));
    }

    // --- MainScreen: OnSaved перечитывает обед и громкость при открытом диалоге -----------------------

    [Fact]
    public async Task MainScreen_reload_settings_sources_applies_new_lunch_and_sound_while_dialog_stays_open()
    {
        var api = new FakeApi();
        api.SetSound(40);
        api.SetSchedule("14:00", "15:00");
        var native = new FakeNative();
        var session = new FakeSession { IsAuthenticated = true };
        await using var screen = CreateScreen(api, native, session);
        await Call(screen, "LoadSoundAsync", 0, Lifetime(screen).Token);
        await Call(screen, "LoadScheduleAsync", 0, Lifetime(screen).Token);
        Assert.Equal(40, Field<int>(screen, "_soundVolume"));
        Assert.Equal(new TimeOnly(14, 0), Field<LunchWindow?>(screen, "_lunch")!.Start);

        api.SetSound(75);
        api.SetSchedule("15:00", "16:00");
        SetField(screen, "_settingsOpen", true);

        await Call(screen, "ReloadSettingsSourcesAsync");

        Assert.True(Field<bool>(screen, "_settingsOpen")); // диалог ещё открыт, но данные уже новые
        Assert.Equal(75, Field<int>(screen, "_soundVolume"));
        Assert.Equal(new[] { 40, 75 }, native.SoundVolumes);
        var lunch = Field<LunchWindow?>(screen, "_lunch");
        Assert.NotNull(lunch);
        Assert.Equal(new TimeOnly(15, 0), lunch!.Start);
        Assert.Equal(new TimeOnly(16, 0), lunch.End);
    }

    [Fact]
    public async Task MainScreen_reload_settings_sources_skips_when_session_is_not_authenticated()
    {
        var api = new FakeApi();
        api.SetSound(70);
        api.SetSchedule("14:00", "15:00");
        var native = new FakeNative();
        var session = new FakeSession { IsAuthenticated = false };
        await using var screen = CreateScreen(api, native, session);
        SetField(screen, "_settingsOpen", true);

        await Call(screen, "ReloadSettingsSourcesAsync");

        Assert.True(Field<bool>(screen, "_settingsOpen"));
        Assert.Equal(40, Field<int>(screen, "_soundVolume"));
        Assert.Null(Field<LunchWindow?>(screen, "_lunch"));
        Assert.Empty(native.SoundVolumes);
    }

    // --- Рефлексия по компонентам ----------------------------------------------------------------------

    private static SettingsDialog CreateDialog(FakeAppSettingsStore store, FakeApi api)
    {
        var dialog = new SettingsDialog();
        Inject(dialog, "Store", store);
        Inject(dialog, "Api", api);
        return dialog;
    }

    private static MainScreen CreateScreen(FakeApi api, FakeNative native, FakeSession session)
    {
        var screen = new MainScreen();
        Inject(screen, "Api", api);
        Inject(screen, "Native", native);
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

    private static T Prop<T>(object component, string name)
    {
        var property = component.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException($"Не найдено свойство {name} у {component.GetType().Name}");
        return (T)property.GetValue(component)!;
    }

    private static Task Call(object component, string methodName, params object?[] args)
    {
        var method = component.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException($"Не найден метод {methodName} у {component.GetType().Name}");
        return (Task)method.Invoke(component, args)!;
    }

    /// <summary>Приёмник EventCallback: считает вызовы OnSaved/OnClose без рендера компонента.</summary>
    private sealed class CallbackProbe : IHandleEvent
    {
        public int Calls { get; set; }

        public Task HandleEventAsync(EventCallbackWorkItem item, object? arg) => item.InvokeAsync(arg);

        public Task StateHasChanged() => Task.CompletedTask;
    }
}
