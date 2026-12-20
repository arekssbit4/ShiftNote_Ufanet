using ShiftNote.Api.Domain;
using ShiftNote.Shared;

namespace ShiftNote.Api.Data;

public static class NoteQueries
{
    public const int SearchMax = 100;

    private static readonly string[] KnownStatuses = ["open", "done", "overdue"];
    private static readonly string[] KnownSorts = ["new", "old", "remind"];

    public static Dictionary<string, string[]> Validate(NotesQuery? query)
    {
        var errors = new Dictionary<string, string[]>();
        if (query is null) return errors;

        var status = Clean(query.Status);
        if (status.Length > 0 && !KnownStatuses.Contains(status))
            errors["status"] = ["Статус: open, done или overdue."];

        var tag = Clean(query.Tag);
        if (tag.Length > NoteTags.KeyMax)
            errors["tag"] = [$"Тег — не длиннее {NoteTags.KeyMax} символов."];

        var search = Clean(query.Q);
        if (search.Length > SearchMax)
            errors["q"] = [$"Строка поиска — не длиннее {SearchMax} символов."];

        var sort = Clean(query.Sort);
        if (sort.Length > 0 && !KnownSorts.Contains(sort))
            errors["sort"] = ["Сортировка: new, old или remind."];

        return errors;
    }

    public static IQueryable<Note> Apply(IQueryable<Note> source, int ownerId, NotesQuery? query, DateTimeOffset now)
    {
        var nowUtc = now.UtcDateTime;
        var result = source.Where(n => n.OwnerId == ownerId);

        result = Clean(query?.Status) switch
        {
            "open" => result.Where(n => n.Status == NoteStatuses.Open),
            "done" => result.Where(n => n.Status == NoteStatuses.Done),
            "overdue" => result.Where(n => n.CbState == CallbackStates.Pending && n.RemindAt != null && n.RemindAt < nowUtc),
            _ => result
        };

        var tag = Clean(query?.Tag);
        if (tag.Length > 0) result = result.Where(n => n.Tag == tag);

        var needle = Clean(query?.Q).ToLowerInvariant();
        if (needle.Length > 0)
        {
            result = result.Where(n =>
                n.TicketNo.ToString().Contains(needle) ||
                n.Text.ToLower().Contains(needle));
        }

        return Clean(query?.Sort) switch
        {
            "old" => result.OrderBy(n => n.CreatedAt).ThenBy(n => n.Id),
            "remind" => result.OrderBy(n => n.RemindAt == null).ThenBy(n => n.RemindAt).ThenByDescending(n => n.Id),
            _ => result.OrderByDescending(n => n.CreatedAt).ThenByDescending(n => n.Id)
        };
    }

    private static string Clean(string? value) => value?.Trim() ?? "";
}
