using System.Globalization;
using System.Net;
using ShiftNote.Shared;
using ShiftNote.UI;
using Xunit;

namespace ShiftNote.Client.Tests;

public class NoteFormatTests
{
    private static NoteDto Note(
        string status = "open",
        string cbState = "pending",
        DateTimeOffset? remindAt = null,
        bool isOverdue = false)
        => new(1, 1, "Текст", "oplata", status, remindAt, cbState,
            DateTimeOffset.UtcNow.AddHours(-1), DateTimeOffset.UtcNow.AddHours(-1), isOverdue);

    [Fact]
    public void TicketLabel_formats_ticket_number_invariantly()
    {
        Assert.Equal("Заявка № 1", NoteFormat.TicketLabel(1));
        Assert.Equal("Заявка № 42", NoteFormat.TicketLabel(42));

        var original = CultureInfo.CurrentCulture;
        try
        {
            // В ru-RU число 1234 без группировки разрядов; string.Create с InvariantCulture не должен добавлять разделитель.
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("ru-RU");
            Assert.Equal("Заявка № 1234", NoteFormat.TicketLabel(1234));
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    [Fact]
    public void TagHelpers_resolve_label_and_color_from_loaded_tags()
    {
        var tags = new[]
        {
            new TagDto("oplata", "Оплата", "#FF7A00", true),
            new TagDto("Свой тег", "Свой тег", "#123456", false),
            new TagDto("broken", "", "", false),
        };

        Assert.Equal("Оплата", NoteFormat.TagLabel(tags, "oplata"));
        Assert.Equal("#FF7A00", NoteFormat.TagColor(tags, "oplata"));
        Assert.Equal("Свой тег", NoteFormat.TagLabel(tags, "Свой тег"));
        Assert.Equal("#123456", NoteFormat.TagColor(tags, "Свой тег"));
        Assert.Equal("broken", NoteFormat.FindTag(tags, "broken")!.Key);
    }

    [Fact]
    public void TagHelpers_fall_back_to_raw_key_and_gray_color()
    {
        var tags = new[] { new TagDto("oplata", "Оплата", "#FF7A00", true) };

        // Неизвестный ключ (например, пользовательский тег удалён или список тегов ещё не загружен).
        Assert.Equal("custom-key", NoteFormat.TagLabel(tags, "custom-key"));
        Assert.Equal(NoteFormat.FallbackTagColor, NoteFormat.TagColor(tags, "custom-key"));
        Assert.Null(NoteFormat.FindTag(tags, "custom-key"));
        // Пустые Label/Color в самом TagDto — тоже fallback.
        Assert.Equal("oplata", NoteFormat.TagLabel(new[] { new TagDto("oplata", " ", "", true) }, "oplata"));
        Assert.Equal(NoteFormat.FallbackTagColor, NoteFormat.TagColor(new[] { new TagDto("oplata", "Оплата", " ", true) }, "oplata"));
        // Нет списка или пустой ключ.
        Assert.Equal("custom-key", NoteFormat.TagLabel(null, "custom-key"));
        Assert.Equal(NoteFormat.FallbackTagColor, NoteFormat.TagColor(null, "custom-key"));
        Assert.Equal("Без тега", NoteFormat.TagLabel(tags, null));
        Assert.Equal("Без тега", NoteFormat.TagLabel(tags, "   "));
        Assert.Null(NoteFormat.FindTag(null, "oplata"));
        Assert.Null(NoteFormat.FindTag(tags, ""));
    }

    [Fact]
    public void TextSnippet_flattens_whitespace_and_truncates_with_ellipsis()
    {
        Assert.Equal(string.Empty, NoteFormat.TextSnippet(null));
        Assert.Equal(string.Empty, NoteFormat.TextSnippet("   \r\n\t "));
        Assert.Equal("Короткий текст", NoteFormat.TextSnippet("Короткий текст"));
        Assert.Equal("Первая строка вторая строка", NoteFormat.TextSnippet("  Первая строка\n\nвторая   строка "));

        var longText = new string('а', 100);
        var snippet = NoteFormat.TextSnippet(longText, 60);
        Assert.Equal(new string('а', 59) + "…", snippet);
        Assert.Equal(60, snippet.Length);

        // Срез попадает на пробел — TrimEnd убирает его перед многоточием, итог не длиннее maxLength.
        var trimmed = NoteFormat.TextSnippet("abcdefgh ijklmnop", 10);
        Assert.Equal("abcdefgh…", trimmed);
        Assert.True(trimmed.Length <= 10);
    }

    [Fact]
    public void Status_and_callback_labels_cover_known_and_unknown_values()
    {
        Assert.Equal("Открыто", NoteFormat.StatusLabel("open"));
        Assert.Equal("Решено", NoteFormat.StatusLabel("done"));
        Assert.Equal("Открыто", NoteFormat.StatusLabel(null));

        Assert.Equal("Перезвон: позвонил", NoteFormat.CallbackStateLabel("done"));
        Assert.Equal("Перезвон: пропущен", NoteFormat.CallbackStateLabel("missed"));
        Assert.Equal(string.Empty, NoteFormat.CallbackStateLabel("pending"));
        Assert.Equal(string.Empty, NoteFormat.CallbackStateLabel("none"));
        Assert.Equal(string.Empty, NoteFormat.CallbackStateLabel(null));
    }

    [Theory]
    [InlineData("open", "pending", true, true)]
    [InlineData("open", "pending", false, false)] // нет времени перезвона
    [InlineData("open", "none", true, false)]     // нет активного перезвона
    [InlineData("open", "done", true, false)]     // уже позвонил
    [InlineData("open", "missed", true, false)]   // пропущен
    [InlineData("done", "pending", true, false)]  // решённая заметка не в очереди напоминаний
    public void IsPending_requires_open_pending_and_remind_at(string status, string cbState, bool hasRemindAt, bool expected)
    {
        var due = DateTimeOffset.UtcNow.AddMinutes(-1);
        var note = Note(status, cbState, hasRemindAt ? due : null);

        Assert.Equal(expected, NoteFormat.IsPending(note));
    }

    [Fact]
    public void IsOverdue_checks_boundary_and_requires_active_callback()
    {
        var now = new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);

        Assert.False(NoteFormat.IsOverdue(Note(remindAt: now.AddTicks(1)), now));
        Assert.True(NoteFormat.IsOverdue(Note(remindAt: now), now)); // точная граница: клиент считает "просрочен" при due == now
        Assert.True(NoteFormat.IsOverdue(Note(remindAt: now.AddTicks(-1)), now));
        Assert.True(NoteFormat.IsOverdue(Note(remindAt: now.AddMinutes(5), isOverdue: true), now)); // флаг сервера
        Assert.False(NoteFormat.IsOverdue(Note(status: "done", remindAt: now.AddMinutes(-5)), now));
        Assert.False(NoteFormat.IsOverdue(Note(cbState: "none", remindAt: now.AddMinutes(-5)), now));
        Assert.False(NoteFormat.IsOverdue(Note(cbState: "pending", isOverdue: false), now));
    }

    [Fact]
    public void LocalToUtc_and_ToLocal_round_trip_local_wall_clock()
    {
        var local = new DateTime(2026, 12, 18, 15, 30, 45, DateTimeKind.Unspecified);

        var utc = NoteFormat.LocalToUtc(local);

        Assert.Equal(TimeSpan.Zero, utc.Offset);
        Assert.Equal(TimeZoneInfo.Local.GetUtcOffset(local), local - utc.UtcDateTime);
        Assert.Equal(local, NoteFormat.ToLocal(utc));
        Assert.Equal(local, NoteFormat.ToLocal(utc.ToOffset(TimeSpan.FromHours(3)))); // смещение входа не влияет на локальное время
    }

    [Fact]
    public void Countdown_and_overdue_texts_handle_boundaries()
    {
        var now = new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);

        Assert.Equal("просрочен", NoteFormat.FormatCountdown(now, now));
        Assert.Equal("просрочен", NoteFormat.FormatCountdown(now.AddTicks(-1), now));
        Assert.Equal("через 05:00", NoteFormat.FormatCountdown(now.AddMinutes(5), now));
        Assert.Equal("через 1:05:00", NoteFormat.FormatCountdown(now.AddHours(1).AddMinutes(5), now));

        Assert.Equal("просрочен только что", NoteFormat.FormatOverdue(now.AddSeconds(-30), now));
        Assert.Equal("просрочен только что", NoteFormat.FormatOverdue(now, now));
        Assert.Equal("просрочен 1 мин", NoteFormat.FormatOverdue(now.AddSeconds(-61), now));
        Assert.Equal("просрочен 1 ч 1 мин", NoteFormat.FormatOverdue(now.AddMinutes(-61), now));
        Assert.Equal("просрочен 2 дн", NoteFormat.FormatOverdue(now.AddDays(-2), now));

        Assert.Equal("время уже прошло, напоминание сработает сразу", NoteFormat.FormatRelative(now, now));
        Assert.Equal("менее чем через минуту", NoteFormat.FormatRelative(now.AddSeconds(30), now));
        Assert.Equal("через 2 мин", NoteFormat.FormatRelative(now.AddSeconds(61), now));
    }

    [Fact]
    public void FormatLocal_is_culture_invariant()
    {
        var original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
            var utc = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
            var expectedLocal = NoteFormat.ToLocal(utc).ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture);
            Assert.Equal(expectedLocal, NoteFormat.FormatLocal(utc));
            Assert.Equal(NoteFormat.ToLocal(utc).ToString("HH:mm", CultureInfo.InvariantCulture), NoteFormat.FormatClock(utc));
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    [Fact]
    public void DescribeError_maps_transport_and_status_errors()
    {
        Assert.Equal("Сессия истекла. Войдите снова.", NoteFormat.DescribeError(new HttpRequestException("x", null, HttpStatusCode.Unauthorized)));
        Assert.Equal("Сервер отклонил данные. Проверьте поля.", NoteFormat.DescribeError(new HttpRequestException("x", null, HttpStatusCode.BadRequest)));
        Assert.Equal("Запись не найдена — возможно, её уже удалили.", NoteFormat.DescribeError(new HttpRequestException("x", null, HttpStatusCode.NotFound)));
        Assert.Equal("Конфликт данных. Обновите список.", NoteFormat.DescribeError(new HttpRequestException("x", null, HttpStatusCode.Conflict)));
        Assert.Equal("Сервер не ответил. Проверьте подключение.", NoteFormat.DescribeError(new TaskCanceledException()));
        Assert.Equal("Нет связи с сервером. Проверьте подключение.", NoteFormat.DescribeError(new HttpRequestException("x")));
        Assert.Equal("Моя ошибка", NoteFormat.DescribeError(new InvalidOperationException("Моя ошибка")));
        Assert.Equal("fallback", NoteFormat.DescribeError(new InvalidOperationException(""), "fallback"));
    }
}
