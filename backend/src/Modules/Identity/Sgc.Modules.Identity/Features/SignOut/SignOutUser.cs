using Microsoft.EntityFrameworkCore;
using Sgc.Modules.Identity.Infrastructure;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Identity.Features.SignOut;

/// <summary>
/// Records that a user signed out with <c>POST /bff/logout</c>: publishes <c>UserSignedOut</c> through the user (ADR-0014). The endpoint ends the session itself.
/// </summary>
internal sealed class SignOutUser(IdentityDbContext db, TimeProvider clock)
{
    public async Task HandleAsync(UserId userId, CancellationToken ct)
    {
        // The query filter keeps it to the request's tenant. The session's validation let only an active user of the tenant through (Phase 1 task D5),
        // so one is missing only if they were removed since: nothing to record.
        var user = await db.Users.SingleOrDefaultAsync(candidate => candidate.Id == userId, ct);
        if (user is null)
        {
            return;
        }

        user.SignOut(clock.GetUtcNow());
        await db.SaveChangesAsync(ct);
    }
}
