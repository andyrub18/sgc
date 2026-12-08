using JasperFx;
using Sgc.Shared.Infrastructure.Tenancy;
using Sgc.Shared.Kernel;
using Wolverine;
using Wolverine.Runtime.Handlers;

namespace Sgc.Shared.Infrastructure.Messaging;

/// <summary>
/// Restores the tenant a message was published for, before its handler runs (ADR-0005, ADR-0010).
/// The outbox writes the tenant on the envelope (<see cref="Envelope.TenantId"/>), and this sets it on the message's scope,
/// so that the handler's DbContext filters and stamps that tenant and sets it for row-level security when it opens a connection.
/// A message published without a tenant runs without one, so tenant-owned data stays out of its reach.
/// Wolverine tags the handler's span with the envelope's <c>tenant.id</c> before the handler runs, so the handler's logs carry it too (C7).
/// </summary>
/// <remarks>Public only because Wolverine's generated code calls it (ADR-0019). Never call it yourself.</remarks>
public static class MessageTenantMiddleware
{
    /// <summary>Called by Wolverine before each handler of an SGC message.</summary>
    /// <exception cref="InvalidMessageTenantException">The envelope's tenant isn't a tenant id: something other than the outbox wrote it.</exception>
    public static void Before(Envelope envelope, TenantContext tenantContext)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        ArgumentNullException.ThrowIfNull(tenantContext);

        // Wolverine writes its default tenant ("*DEFAULT*") on an envelope published without one.
        if (envelope.TenantId is not { Length: > 0 } tenant || tenant == StorageConstants.DefaultTenantId)
        {
            return;
        }

        if (!Guid.TryParse(tenant, out var tenantId) || tenantId == Guid.Empty)
        {
            throw new InvalidMessageTenantException($"Message {envelope.Id} carries a tenant that isn't a tenant id.");
        }

        tenantContext.Set(TenantId.From(tenantId));
    }

    // Wolverine's own messages (agent commands, node events) carry no tenant and need no scope of their own.
    internal static bool AppliesTo(HandlerChain chain) =>
        chain.MessageType.Namespace?.StartsWith("Sgc.", StringComparison.Ordinal) == true;
}
