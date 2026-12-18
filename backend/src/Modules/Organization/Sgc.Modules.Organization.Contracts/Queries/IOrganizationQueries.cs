using Sgc.Shared.Kernel;

namespace Sgc.Modules.Organization.Contracts.Queries;

/// <summary>
/// What other modules ask the Organization module, in process (ADR-0002; Phase 1 task B6). <c>AddOrganizationModule</c> registers it, scoped.
/// Every answer is the current tenant's, which the scope sets: another tenant's id is as missing as one that never existed (ADR-0005).
/// </summary>
/// <remarks>
/// <para>
/// Access builds a user's effective assignments from <see cref="FindOpenAssignmentsAsync"/> and <see cref="FindUnitsAsync"/>, and caches them
/// under <see cref="GetAuthzVersionAsync"/> (ADR-0007). Read the version first, then the data it covers: a change that commits in between
/// then caches newer data under the older version, which the next request replaces, and never older data under the newer one.
/// A version read inside a change's transaction, before its commit, is never another change's: if that change rolls back, no reader sees it again.
/// Inside a change's own transaction, read before its first write: a move writes the subtree's paths before the save that bumps the version,
/// so a read in between would take the new paths under the old version.
/// </para>
/// <para>
/// A path (<see cref="OpenAssignment.UnitPath"/>, <see cref="OrgUnitSummary.Path"/>) is an <c>ltree</c> written as text: the ids of the unit's
/// ancestors and its own, from the top, each as 32 lowercase hex digits (a Guid's <c>"N"</c> format), separated by dots. A unit lies within another
/// when its path is the other's, or starts with the other's followed by a dot. A rename never changes it; a move changes the paths of the whole subtree.
/// </para>
/// </remarks>
public interface IOrganizationQueries
{
    /// <summary>
    /// <paramref name="userId"/>'s assignments that haven't ended, current and future, each with its position, the position's unit and that unit's path,
    /// sorted by start, then id. A withdrawn one, ended at its start, is left out: it never gives the position. The version covers all of it.
    /// </summary>
    /// <param name="userId">The user. A user the tenant doesn't have holds nothing.</param>
    /// <param name="ct">Cancels the query.</param>
    Task<IReadOnlyList<OpenAssignment>> FindOpenAssignmentsAsync(UserId userId, CancellationToken ct);

    /// <summary>
    /// Those of <paramref name="unitIds"/> that the current tenant has, archived ones included, each with its path, code and name, by id, in one query:
    /// an id the tenant doesn't have is left out. No ids, no query. The version covers the paths, not the codes, names and statuses.
    /// </summary>
    /// <param name="unitIds">The units. An id given twice counts once.</param>
    /// <param name="ct">Cancels the query.</param>
    Task<IReadOnlyDictionary<OrgUnitId, OrgUnitSummary>> FindUnitsAsync(IReadOnlyCollection<OrgUnitId> unitIds, CancellationToken ct);

    /// <summary>
    /// Those of <paramref name="positionIds"/> that the current tenant has, archived ones included, each with its code, title and unit, by id,
    /// in one query: an id the tenant doesn't have is left out. No ids, no query. The version covers the unit's id, not the codes, titles,
    /// names and statuses.
    /// </summary>
    /// <param name="positionIds">The positions. An id given twice counts once.</param>
    /// <param name="ct">Cancels the query.</param>
    Task<IReadOnlyDictionary<PositionId, PositionSummary>> FindPositionsAsync(IReadOnlyCollection<PositionId> positionIds, CancellationToken ct);

    /// <summary>
    /// The positions each of <paramref name="userIds"/> holds now, by user, in one query: started, and not ended, the end excluded.
    /// Each user's come primary first, then by start, then by assignment. A user who holds none now, or whom the tenant doesn't have, is left out.
    /// No ids, no query. Identity's users list asks it once per page (Phase 1 task D6).
    /// </summary>
    /// <param name="userIds">The users. An id given twice counts once.</param>
    /// <param name="ct">Cancels the query.</param>
    Task<IReadOnlyDictionary<UserId, IReadOnlyList<CurrentPosition>>> FindCurrentPositionsAsync(IReadOnlyCollection<UserId> userIds, CancellationToken ct);

    /// <summary>
    /// Organization's authz version in the current tenant (ADR-0007): a counter that a change that can alter an access decision bumps, in the
    /// transaction of the change. Those are an assignment started, ended or withdrawn, a unit moved, which changes the paths of its subtree,
    /// and a position moved to another unit, which changes its holders' <see cref="OpenAssignment.UnitPath"/>. A rename doesn't bump it.
    /// 0 until the tenant's first such change; then it only grows, with gaps: compare two versions for equality, and never count changes with them.
    /// One query.
    /// </summary>
    /// <param name="ct">Cancels the query.</param>
    Task<long> GetAuthzVersionAsync(CancellationToken ct);
}
