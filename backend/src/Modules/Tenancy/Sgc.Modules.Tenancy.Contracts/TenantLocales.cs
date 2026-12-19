namespace Sgc.Modules.Tenancy.Contracts;

/// <summary>A tenant's languages, from <see cref="Queries.ITenancyQueries.GetLocalesAsync"/>, as locale codes of <c>Locales.Supported</c>.</summary>
/// <param name="Default">The language of a user who hasn't picked one. It is one of <paramref name="Enabled"/>.</param>
/// <param name="Enabled">The languages the tenant's users may have, such as an invitee's (Phase 1 task D3).</param>
public sealed record TenantLocales(string Default, IReadOnlyList<string> Enabled);
