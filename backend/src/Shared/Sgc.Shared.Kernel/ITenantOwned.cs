namespace Sgc.Shared.Kernel;

/// <summary>
/// An entity that belongs to one tenant (ADR-0005). Its table gets a <c>tenant_id</c> column, an EF Core query filter
/// and a Postgres row-level security policy. The tenant is stamped on insert and can't change afterwards.
/// </summary>
public interface ITenantOwned
{
    /// <summary>The tenant that owns the entity. Expose it as a public property with a private setter.</summary>
    TenantId TenantId { get; }
}
