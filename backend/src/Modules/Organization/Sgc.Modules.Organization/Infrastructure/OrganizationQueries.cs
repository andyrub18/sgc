using Microsoft.EntityFrameworkCore;
using Sgc.Modules.Organization.Contracts;
using Sgc.Modules.Organization.Contracts.Queries;
using Sgc.Modules.Organization.Domain;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Organization.Infrastructure;

/// <summary>
/// The Organization module's answers to other modules (<see cref="IOrganizationQueries"/>; Phase 1 task B6). Each is one statement,
/// whatever the number of ids, and the query filter and row-level security keep it to the current tenant (ADR-0005).
/// </summary>
internal sealed class OrganizationQueries(OrganizationDbContext db, TimeProvider clock) : IOrganizationQueries
{
    public async Task<IReadOnlyList<OpenAssignment>> FindOpenAssignmentsAsync(UserId userId, CancellationToken ct)
    {
        var now = clock.GetUtcNow();

        // Not ended by now, and not withdrawn: a withdrawn assignment that would have started later ends at its start, after now.
        var rows = await (
            from assignment in db.Assignments.AsNoTracking()
            where assignment.UserId == userId
                && (assignment.EndsAt == null || (assignment.EndsAt > now && assignment.EndsAt != assignment.StartsAt))
            join position in db.Positions on assignment.PositionId equals position.Id
            join unit in db.OrgUnits on position.UnitId equals unit.Id
            orderby assignment.StartsAt, assignment.Id
            select new { assignment.Id, PositionId = position.Id, UnitId = unit.Id, unit.Path, assignment.Kind, assignment.StartsAt, assignment.EndsAt })
            .ToListAsync(ct);

        return [.. rows.Select(row => new OpenAssignment(row.Id, row.PositionId, row.UnitId, row.Path.Value, row.Kind, row.StartsAt, row.EndsAt))];
    }

    public async Task<IReadOnlyDictionary<OrgUnitId, OrgUnitSummary>> FindUnitsAsync(IReadOnlyCollection<OrgUnitId> unitIds, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(unitIds);
        if (unitIds.Count == 0)
        {
            return new Dictionary<OrgUnitId, OrgUnitSummary>();
        }

        OrgUnitId[] ids = [.. unitIds.Distinct()];
        var rows = await db.OrgUnits.AsNoTracking()
            .Where(unit => ids.Contains(unit.Id))
            .Select(unit => new { unit.Id, unit.Code, unit.Name, unit.Path, unit.Status })
            .ToListAsync(ct);

        return rows.ToDictionary(
            row => row.Id, row => new OrgUnitSummary(row.Id, row.Code, row.Name, row.Path.Value, row.Status == OrgUnitStatus.Archived));
    }

    public async Task<IReadOnlyDictionary<PositionId, PositionSummary>> FindPositionsAsync(
        IReadOnlyCollection<PositionId> positionIds, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(positionIds);
        if (positionIds.Count == 0)
        {
            return new Dictionary<PositionId, PositionSummary>();
        }

        PositionId[] ids = [.. positionIds.Distinct()];
        return await (
            from position in db.Positions.AsNoTracking()
            where ids.Contains(position.Id)
            join unit in db.OrgUnits on position.UnitId equals unit.Id
            select new PositionSummary(
                position.Id, position.Code, position.Title, new OrgUnitReference(unit.Id, unit.Code, unit.Name), position.Status == PositionStatus.Archived))
            .ToDictionaryAsync(position => position.Id, ct);
    }

    public async Task<IReadOnlyDictionary<UserId, IReadOnlyList<CurrentPosition>>> FindCurrentPositionsAsync(
        IReadOnlyCollection<UserId> userIds, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(userIds);
        if (userIds.Count == 0)
        {
            return new Dictionary<UserId, IReadOnlyList<CurrentPosition>>();
        }

        UserId[] ids = [.. userIds.Distinct()];
        var rows = await (
            from assignment in db.CurrentAssignments(clock.GetUtcNow())
            where ids.Contains(assignment.UserId)
            join position in db.Positions on assignment.PositionId equals position.Id
            join unit in db.OrgUnits on position.UnitId equals unit.Id
            orderby assignment.Kind == AssignmentKind.Primary ? 0 : 1, assignment.StartsAt, assignment.Id
            select new
            {
                assignment.UserId,
                Position = new CurrentPosition(
                    assignment.Id, new PositionReference(position.Id, position.Code, position.Title), new OrgUnitReference(unit.Id, unit.Code, unit.Name),
                    assignment.Kind),
            }).ToListAsync(ct);

        // GroupBy keeps the rows' order within each group.
        return rows.GroupBy(row => row.UserId)
            .ToDictionary(group => group.Key, group => (IReadOnlyList<CurrentPosition>)[.. group.Select(row => row.Position)]);
    }

    public Task<long> GetAuthzVersionAsync(CancellationToken ct) => db.ReadAuthzVersionAsync(ct);
}
