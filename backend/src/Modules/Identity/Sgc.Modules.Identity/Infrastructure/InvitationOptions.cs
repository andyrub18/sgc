namespace Sgc.Modules.Identity.Infrastructure;

/// <summary>The invitations' settings (Phase 1 task D3, ADR-0027), in the section <c>Identity</c>, checked at startup.</summary>
internal sealed class InvitationOptions
{
    public const string SectionName = "Identity";

    /// <summary>The longest lifetime Keycloak takes for a link: it reads the lifespan as a number of seconds that fits a 32-bit integer.</summary>
    public static readonly TimeSpan MaxLifetime = TimeSpan.FromSeconds(int.MaxValue);

    /// <summary>
    /// <c>Identity:InvitationLifetime</c>: how long the link of an invitation's email works, 7 days by default. Each email sent again
    /// has a new link of this lifetime, and the earlier links work until their own end.
    /// </summary>
    public TimeSpan InvitationLifetime { get; set; } = TimeSpan.FromDays(7);
}
