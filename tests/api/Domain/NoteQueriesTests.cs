using ShiftNote.Api.Data;
using ShiftNote.Api.Domain;
using ShiftNote.Shared;
using Xunit;

namespace ShiftNote.Api.Tests.Domain;

public class NoteQueriesTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);

    private static Note Note(
        int id,
        int ownerId,
        string status,
        string tag,
        int ticketNo,
        string text,
        string cbState = CallbackStates.None,
        DateTime? remindAt = null,
        int createdOffsetMinutes = 0) => new()
    {
        Id = id,
        OwnerId = ownerId,
        Status = status,
        Tag = tag,
        TicketNo = ticketNo,
        Text = text,
        CbState = cbState,
        RemindAt = remindAt,
        CreatedAt = Now.AddMinutes(createdOffsetMinutes).UtcDateTime,
        UpdatedAt = Now.AddMinutes(createdOffsetMinutes).UtcDateTime
    };

    private static List<Note> Sample() =>
    [
        Note(1, 1, "open", NoteTags.Oplata, 101, "Роутер перезагрузить",
            CallbackStates.Pending, Now.AddMinutes(30).UtcDateTime, createdOffsetMinutes: -30),
        Note(2, 1, "open", NoteTags.Avaria, 102, "Оплата не прошла",
            CallbackStates.None, null, createdOffsetMinutes: -20),
        Note(3, 1, "done", NoteTags.Oplata, 103, "Вопрос закрыт",
            CallbackStates.Done, Now.AddMinutes(-60).UtcDateTime, createdOffsetMinutes: -10),
        Note(4, 1, "open", "VIP", 104, "Просроченный перезвон",
            CallbackStates.Pending, Now.AddMinutes(-15).UtcDateTime, createdOffsetMinutes: 0),
        Note(5, 2, "open", NoteTags.Oplata, 101, "Роутер перезагрузить",
            CallbackStates.Pending, Now.AddMinutes(-5).UtcDateTime, createdOffsetMinutes: 5)
    ];

    private static int[] Ids(IQueryable<Note> query) => query.Select(n => n.Id).ToArray();

    [Fact]
    public void Apply_returns_only_notes_of_owner()
    {
        var result = NoteQueries.Apply(Sample().AsQueryable(), 1, null, Now);

        Assert.Equal([4, 3], Ids(result).Take(2).ToArray());
        Assert.DoesNotContain(5, Ids(result));
        Assert.Equal(4, result.Count());
    }

    [Theory]
    [InlineData("open", new[] { 4, 2, 1 })]
    [InlineData("done", new[] { 3 })]
    [InlineData("overdue", new[] { 4 })]
    [InlineData("", new[] { 4, 3, 2, 1 })]
    public void Apply_filters_by_status(string status, int[] expectedIds)
    {
        var result = NoteQueries.Apply(Sample().AsQueryable(), 1, new NotesQuery(Status: status), Now);

        Assert.Equal(expectedIds, Ids(result).ToArray());
    }

    [Fact]
    public void Apply_overdue_excludes_other_owners_overdue_notes()
    {
        var result = NoteQueries.Apply(Sample().AsQueryable(), 1, new NotesQuery(Status: "overdue"), Now);

        Assert.Equal([4], Ids(result).ToArray());
    }

    [Theory]
    [InlineData(NoteTags.Oplata, new[] { 3, 1 })]
    [InlineData("VIP", new[] { 4 })]
    [InlineData("vip", new int[0])]
    [InlineData("missing", new int[0])]
    [InlineData("plat", new int[0])]
    public void Apply_filters_by_exact_tag(string tag, int[] expectedIds)
    {
        var result = NoteQueries.Apply(Sample().AsQueryable(), 1, new NotesQuery(Tag: tag), Now);

        Assert.Equal(expectedIds, Ids(result).ToArray());
    }

    [Theory]
    [InlineData("101", new[] { 1 })]
    [InlineData("102", new[] { 2 })]
    [InlineData("04", new[] { 4 })]
    [InlineData("роутер", new[] { 1 })]
    [InlineData("РОУТЕР", new[] { 1 })]
    [InlineData("  перезагруз ", new[] { 1 })]
    [InlineData("оплата", new[] { 2 })]
    [InlineData("вопрос", new[] { 3 })]
    [InlineData("нет такого", new int[0])]
    public void Apply_searches_case_insensitively_by_ticket_number_and_text(string search, int[] expectedIds)
    {
        var result = NoteQueries.Apply(Sample().AsQueryable(), 1, new NotesQuery(Q: search), Now);

        Assert.Equal(expectedIds, Ids(result).ToArray());
    }

    [Theory]
    [InlineData(null, new[] { 4, 3, 2, 1 })]
    [InlineData("", new[] { 4, 3, 2, 1 })]
    [InlineData("new", new[] { 4, 3, 2, 1 })]
    [InlineData("old", new[] { 1, 2, 3, 4 })]
    [InlineData("remind", new[] { 3, 4, 1, 2 })]
    public void Apply_sorts_notes(string? sort, int[] expectedIds)
    {
        var result = NoteQueries.Apply(Sample().AsQueryable(), 1, new NotesQuery(Sort: sort), Now);

        Assert.Equal(expectedIds, Ids(result).ToArray());
    }

    [Fact]
    public void Apply_combines_status_tag_and_search()
    {
        var query = new NotesQuery(Status: "open", Tag: NoteTags.Oplata, Q: "роутер", Sort: "remind");

        var result = NoteQueries.Apply(Sample().AsQueryable(), 1, query, Now);

        Assert.Equal([1], Ids(result).ToArray());
    }

    [Fact]
    public void Validate_accepts_empty_and_valid_query()
    {
        Assert.Empty(NoteQueries.Validate(null));
        Assert.Empty(NoteQueries.Validate(new NotesQuery()));
        Assert.Empty(NoteQueries.Validate(new NotesQuery("overdue", "avaria", "роутер", "remind")));
        Assert.Empty(NoteQueries.Validate(new NotesQuery(Tag: "VIP")));
        Assert.Empty(NoteQueries.Validate(new NotesQuery(Tag: new string('t', 64))));
    }

    [Fact]
    public void Validate_rejects_unknown_status_sort_and_long_fields()
    {
        var errors = NoteQueries.Validate(new NotesQuery("closed", new string('t', 65), new string('x', 101), "random"));

        Assert.Contains("status", errors.Keys);
        Assert.Contains("tag", errors.Keys);
        Assert.Contains("q", errors.Keys);
        Assert.Contains("sort", errors.Keys);
    }

    [Fact]
    public void Validate_allows_search_at_limit()
    {
        Assert.Empty(NoteQueries.Validate(new NotesQuery(Q: new string('x', 100))));
    }
}
