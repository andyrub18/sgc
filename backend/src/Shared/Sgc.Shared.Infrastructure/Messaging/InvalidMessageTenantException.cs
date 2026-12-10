namespace Sgc.Shared.Infrastructure.Messaging;

/// <summary>
/// A message's envelope carries a tenant that isn't a tenant id. Retrying can't fix it, so the message goes straight to the dead-letter table.
/// </summary>
internal sealed class InvalidMessageTenantException : UnprocessableMessageException
{
    public InvalidMessageTenantException()
    {
    }

    public InvalidMessageTenantException(string message)
        : base(message)
    {
    }

    public InvalidMessageTenantException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
