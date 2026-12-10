namespace Sgc.Shared.Infrastructure.Messaging;

/// <summary>
/// A message that can never succeed, such as an audit fact about another tenant than the one it was published in (ADR-0022).
/// Retrying can't fix it, so Wolverine moves it to the dead-letter table at once, where it waits for someone to look at it.
/// </summary>
/// <remarks>
/// A handler throws it for what no retry can fix, and anything else for a passing fault (a lost connection, a timeout), which is retried (ADR-0010).
/// Its message is logged: name ids and the reason, never personal data.
/// </remarks>
public class UnprocessableMessageException : Exception
{
    public UnprocessableMessageException()
    {
    }

    public UnprocessableMessageException(string message)
        : base(message)
    {
    }

    public UnprocessableMessageException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
