namespace ShiftNote.Client;

public sealed class SessionChangedException : OperationCanceledException
{
    public const string DefaultMessage = "Сессия изменилась. Запрос отменён.";

    public SessionChangedException()
        : base(DefaultMessage)
    {
    }
}
