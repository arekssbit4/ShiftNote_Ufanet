using System.Reflection;
using ShiftNote.Shared;
using ShiftNote.UI;
using Xunit;

namespace ShiftNote.Client.Tests;

/// <summary>
/// Живые баги UI из docs/screenshots/v03/MANIFEST.md + фикс просроченного переноса через обед:
/// 1) select тега показывает сохранённый тег (а не первый в списке) после догрузки тегов;
/// 2) подсказка «Добавьте текст заметки.» гаснет при вводе текста;
/// 3) «Перенести на 15:00» не ставит прошедшее время для просроченного перезвона.
/// NoteForm инстанцируется напрямую через рефлексию (без bUnit и рендера): проверяются реальные
/// методы/свойства компонента с фейковым API; DOM-поведение атрибута selected проверяется статическим
/// контрактом разметки в StaticContractTests.
/// </summary>
public sealed class NoteFormTests
{
    private static readonly LunchWindow Lunch = new(new TimeOnly(14, 0), new TimeOnly(15, 0));

    private static readonly TagDto[] SystemTags =
    {
        new("avaria", "Авария", "#E0483E", true),
        new("oplata", "Оплата", "#FF7A00", true),
        new("nastroika", "Настройка", "#2F7CF6", true),
        new("zhaloba", "Жалоба", "#8B5CF6", true),
        new("drugoe", "Другое", "#6E727C", true),
    };

    // --- Живой баг 1: select тега показывает сохранённый тег ----------------------------------------

    [Fact]
    public async Task NoteForm_keeps_saved_tag_and_marks_it_selected_after_tags_load()
    {
        var api = new FakeApi();
        api.SetTags(SystemTags);
        var note = Note("nastroika");
        using var form = CreateForm(api, note);

        await Call(form, "OnInitializedAsync");

        // _tag не перезаписан первым тегом: данные заметки не портятся.
        Assert.Equal("nastroika", Field<string>(form, "_tag"));
        Assert.False(Field<bool>(form, "_tagsLoading"));
        var options = Prop<IReadOnlyList<TagDto>>(form, "TagOptions");
        Assert.Equal(new[] { "avaria", "oplata", "nastroika", "zhaloba", "drugoe" }, options.Select(t => t.Key));

        // Ровно одна опция помечена selected — сохранённый тег «Настройка» (а не первая «Авария»).
        var selected = options.Where(t => NoteFormPolicy.IsTagSelected(t.Key, Field<string>(form, "_tag"))).ToList();
        var only = Assert.Single(selected);
        Assert.Equal("nastroika", only.Key);
        Assert.Equal("Настройка", only.Label);
        // Точка цвета тега совпадает с той же опцией.
        Assert.Equal("#2F7CF6", NoteFormat.TagColor(Prop<IReadOnlyList<TagDto>>(form, "TagOptions"), Field<string>(form, "_tag")));
    }

    [Fact]
    public async Task NoteForm_keeps_custom_tag_missing_from_server_list_and_selects_it()
    {
        var api = new FakeApi();
        api.SetTags(SystemTags);
        var note = Note("svoi-legacy");
        using var form = CreateForm(api, note);

        await Call(form, "OnInitializedAsync");

        Assert.Equal("svoi-legacy", Field<string>(form, "_tag"));
        var options = Prop<IReadOnlyList<TagDto>>(form, "TagOptions");
        Assert.Contains(options, t => t.Key == "svoi-legacy");
        var selected = options.Where(t => NoteFormPolicy.IsTagSelected(t.Key, Field<string>(form, "_tag"))).ToList();
        Assert.Equal("svoi-legacy", Assert.Single(selected).Key);
    }

    [Fact]
    public async Task NoteForm_new_note_selects_fallback_tag_after_tags_load()
    {
        var api = new FakeApi();
        api.SetTags(SystemTags);
        using var form = CreateForm(api, existing: null);

        await Call(form, "OnInitializedAsync");

        Assert.Equal("drugoe", Field<string>(form, "_tag"));
        var selected = Prop<IReadOnlyList<TagDto>>(form, "TagOptions")
            .Where(t => NoteFormPolicy.IsTagSelected(t.Key, Field<string>(form, "_tag")))
            .ToList();
        Assert.Equal("drugoe", Assert.Single(selected).Key);
    }

    [Fact]
    public void IsTagSelected_uses_ordinal_key_equality_and_ignores_empty_options()
    {
        Assert.True(NoteFormPolicy.IsTagSelected("nastroika", "nastroika"));
        Assert.False(NoteFormPolicy.IsTagSelected("avaria", "nastroika"));
        Assert.False(NoteFormPolicy.IsTagSelected("Nastroika", "nastroika"));
        Assert.False(NoteFormPolicy.IsTagSelected("", ""));
        Assert.False(NoteFormPolicy.IsTagSelected(null, "nastroika"));
        Assert.False(NoteFormPolicy.IsTagSelected("nastroika", null));
    }

    // --- Живой баг 2: подсказка о пустом тексте гаснет при вводе -----------------------------------

    [Fact]
    public async Task NoteForm_text_error_clears_on_input_but_not_on_whitespace_only()
    {
        var api = new FakeApi();
        api.SetTags(SystemTags);
        using var form = CreateForm(api, existing: null);
        await Call(form, "OnInitializedAsync");
        SetField(form, "_text", string.Empty);

        var valid = (bool)Invoke(form, "Validate")!;
        Assert.False(valid);
        Assert.Equal("Добавьте текст заметки.", Field<string?>(form, "_textError"));

        // Одни пробелы — ошибка остаётся: валидация всё равно не пропустит пустой текст.
        SetField(form, "_text", "   ");
        Invoke(form, "OnTextInput");
        Assert.Equal("Добавьте текст заметки.", Field<string?>(form, "_textError"));

        SetField(form, "_text", "Перезвонить абоненту");
        Invoke(form, "OnTextInput");
        Assert.Null(Field<string?>(form, "_textError"));
    }

    [Fact]
    public void ClearTextErrorOnInput_clears_only_when_text_appears()
    {
        const string error = "Добавьте текст заметки.";
        Assert.Equal(error, NoteFormPolicy.ClearTextErrorOnInput(error, ""));
        Assert.Equal(error, NoteFormPolicy.ClearTextErrorOnInput(error, " \r\n\t"));
        Assert.Null(NoteFormPolicy.ClearTextErrorOnInput(error, "Текст"));
        Assert.Null(NoteFormPolicy.ClearTextErrorOnInput(null, ""));
    }

    // --- Просроченный перезвон и обед --------------------------------------------------------------

    [Fact]
    public async Task NoteForm_overdue_remind_in_lunch_is_not_moved_into_past()
    {
        var api = new FakeApi();
        api.SetTags(SystemTags);
        var yesterday = DateTime.Now.Date.AddDays(-1).AddHours(14).AddMinutes(30);
        var note = Note("oplata", remindUtc: NoteFormat.LocalToUtc(yesterday), cbState: "missed");
        using var form = CreateForm(api, note, Lunch);

        await Call(form, "OnInitializedAsync");

        // Время перезвона попадает на вчерашний обед: конфликт виден, но перенос в прошлое запрещён.
        Assert.NotNull(Prop<LunchWindow?>(form, "LunchConflict"));
        Assert.Equal(yesterday, Field<DateTime?>(form, "_remindLocal"));
        Assert.False(LunchSchedule.CanMoveRemindPastLunch(Lunch, yesterday, DateTime.Now));

        Invoke(form, "MoveRemindPastLunch", Lunch);

        Assert.Equal(yesterday, Field<DateTime?>(form, "_remindLocal")); // не переехало на вчерашние 15:00
        Assert.Null(Field<string?>(form, "_remindError"));
    }

    [Fact]
    public async Task NoteForm_future_remind_in_lunch_is_moved_to_lunch_end()
    {
        var api = new FakeApi();
        api.SetTags(SystemTags);
        var tomorrow = DateTime.Now.Date.AddDays(1).AddHours(14).AddMinutes(30);
        var note = Note("oplata", remindUtc: NoteFormat.LocalToUtc(tomorrow), cbState: "pending");
        using var form = CreateForm(api, note, Lunch);

        await Call(form, "OnInitializedAsync");
        Assert.True(LunchSchedule.CanMoveRemindPastLunch(Lunch, tomorrow, DateTime.Now));

        Invoke(form, "MoveRemindPastLunch", Lunch);

        Assert.Equal(tomorrow.Date.AddHours(15), Field<DateTime?>(form, "_remindLocal"));
        Assert.Null(Field<string?>(form, "_remindError"));
    }

    [Fact]
    public async Task NoteForm_saves_overdue_note_with_original_time_and_saved_tag()
    {
        var api = new FakeApi();
        api.SetTags(SystemTags);
        var yesterday = DateTime.Now.Date.AddDays(-1).AddHours(14).AddMinutes(30);
        var remindUtc = NoteFormat.LocalToUtc(yesterday);
        var note = new NoteDto(7, 26, "Текст заметки", "nastroika", "open", remindUtc, "pending",
            new DateTimeOffset(2026, 12, 18, 9, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 12, 18, 9, 0, 0, TimeSpan.Zero),
            true);
        api.SetNotes(note);
        using var form = CreateForm(api, note, Lunch);
        await Call(form, "OnInitializedAsync");

        Invoke(form, "MoveRemindPastLunch", Lunch); // кнопка для просроченного не работает — время прежнее
        await Call(form, "SaveAsync");

        Assert.Equal("nastroika", Field<string>(form, "_tag"));
        var save = Assert.Single(api.NoteSaves);
        Assert.Equal(7, save.Id);
        Assert.Equal("Текст заметки", save.Request.Text);
        Assert.Equal("nastroika", save.Request.Tag);
        Assert.Equal(remindUtc, save.Request.RemindAt); // время не уехало в прошлое и не сброшено в null
        Assert.Null(Field<string?>(form, "_error"));
    }

    // --- Рефлексия по компоненту -------------------------------------------------------------------

    private static NoteDto Note(string tag, DateTimeOffset? remindUtc = null, string cbState = "none") => new(
        1, 26, "Текст заметки", tag, "open", remindUtc, cbState,
        new DateTimeOffset(2026, 12, 18, 9, 0, 0, TimeSpan.Zero),
        new DateTimeOffset(2026, 12, 18, 9, 0, 0, TimeSpan.Zero),
        false);

    private static NoteForm CreateForm(FakeApi api, NoteDto? existing = null, LunchWindow? lunch = null)
    {
        var form = new NoteForm();
        Inject(form, "Api", api);
        // Параметры компонента вне рендера — через рефлексию, как и [Inject]-свойства (без предупреждений BL0005).
        Inject(form, "Existing", existing);
        Inject(form, "Lunch", lunch);
        return form;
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

    private static object? Invoke(object component, string methodName, params object?[] args)
    {
        var method = component.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException($"Не найден метод {methodName} у {component.GetType().Name}");
        return method.Invoke(component, args);
    }
}
