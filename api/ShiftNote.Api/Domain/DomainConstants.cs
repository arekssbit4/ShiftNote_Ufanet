namespace ShiftNote.Api.Domain;

public sealed record SystemTag(string Key, string Label, string Color);

public static class NoteTags
{
    public const string Avaria = "avaria";
    public const string Oplata = "oplata";
    public const string Nastroika = "nastroika";
    public const string Zhaloba = "zhaloba";
    public const string Drugoe = "drugoe";
    public const int KeyMax = 64;
    public const int LabelMax = 32;

    public static readonly SystemTag[] System =
    [
        new(Avaria, "Авария", "#F87171"),
        new(Oplata, "Оплата", "#FBBF24"),
        new(Nastroika, "Настройка", "#60A5FA"),
        new(Zhaloba, "Жалоба", "#E879F9"),
        new(Drugoe, "Другое", "#6E727C")
    ];

    public static readonly string[] All = System.Select(t => t.Key).ToArray();

    public static bool IsSystemKey(string? value) =>
        value is not null && All.Contains(value.Trim().ToLowerInvariant());

    public static bool IsSystemName(string? value) =>
        value is not null && System.Any(t => string.Equals(t.Label, value.Trim(), StringComparison.OrdinalIgnoreCase));

    public static string? Resolve(string? raw, IEnumerable<string> ownerTags)
    {
        var cleaned = raw?.Trim() ?? "";
        if (cleaned.Length == 0) return null;

        var lower = cleaned.ToLowerInvariant();
        if (All.Contains(lower)) return lower;

        foreach (var tag in ownerTags)
            if (string.Equals(tag, cleaned, StringComparison.OrdinalIgnoreCase)) return tag;

        return null;
    }
}

public static class TagColors
{
    public const int HexLength = 7;

    public static readonly string[] Palette =
    [
        "#F87171", "#FBBF24", "#60A5FA", "#E879F9",
        "#4ADE80", "#A78BFA", "#F97316", "#38BDF8"
    ];

    public static bool IsValidHex(string? value) =>
        value is { Length: HexLength } && value[0] == '#' && value.Skip(1).All(Uri.IsHexDigit);

    public static string DefaultFor(int existingCustomTags) =>
        Palette[Math.Abs(existingCustomTags) % Palette.Length];
}

/// <summary>
/// Роли учётных записей (волна v0.5): обычный оператор и администратор (доступ к /api/admin/users).
/// Значение хранится в users.role (VARCHAR(16), по умолчанию 'operator') и кладётся в claim "role" JWT.
/// </summary>
public static class UserRoles
{
    public const string Operator = "operator";
    public const string Admin = "admin";
    // Имя claim в access-токене и политики авторизации админки.
    public const string RoleClaim = "role";
    public const string AdminPolicy = "Admin";
    public static readonly string[] All = [Operator, Admin];

    /// <summary>Пустая/пробельная роль трактуется как operator; иначе — значение после trim.</summary>
    public static string Normalize(string? role)
    {
        var cleaned = role?.Trim() ?? "";
        return cleaned.Length == 0 ? Operator : cleaned;
    }

    public static bool IsValid(string? role) => role is not null && All.Contains(role);
}

public static class NoteStatuses
{
    public const string Open = "open";
    public const string Done = "done";
    public static readonly string[] All = [Open, Done];
}

public static class CallbackStates
{
    public const string None = "none";
    public const string Pending = "pending";
    public const string Done = "done";
    public const string Missed = "missed";
}

public static class ReminderActions
{
    public const string Set = "set";
    public const string Snooze = "snooze";
    public const string Done = "done";
    public const string Missed = "missed";
    public static readonly string[] All = [Set, Snooze, Done, Missed];
}

public static class UtcTime
{
    public static DateTimeOffset? ToOffset(DateTime? value) =>
        value.HasValue ? new DateTimeOffset(DateTime.SpecifyKind(value.Value, DateTimeKind.Utc)) : null;

    public static DateTimeOffset ToOffset(DateTime value) =>
        new(DateTime.SpecifyKind(value, DateTimeKind.Utc));
}
