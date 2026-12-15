using System.Globalization;
using Sgc.Modules.Identity.Contracts.Queries;
using Sgc.Modules.Organization.Contracts;
using Sgc.Modules.Organization.Domain;
using Sgc.Shared.Infrastructure.Time;
using Sgc.Shared.Infrastructure.Validation;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Organization.Features.Import;

/// <summary>
/// The people file of an import (task B8): each line gives a person a position, primary or acting, from a day, as giving it by hand does (B4).
/// </summary>
/// <remarks>
/// <para>
/// A line names its person by their address, whatever the case of its ASCII letters (<see cref="EmailAddress.Fold"/>), and its position by its code: an active position's, or a row's of the positions file,
/// so that one import can create positions and fill them. In a dry run, an address that no user has counts as someone to invite; in a commit,
/// it's an error, since the import wizard invites the people first (D7, E7). Two users with one address make the line an error.
/// </para>
/// <para>
/// A line whose user already holds the position, in an assignment that hasn't ended, changes nothing, whatever its kind and start: an import
/// never changes or ends an assignment. Any other line starts one under B4's rules, in line order, each checked against the user's assignments
/// and the file's earlier lines, which hold their position from their start with no end:
/// </para>
/// <list type="bullet">
/// <item><description>a deactivated user can't be given a position;</description></item>
/// <item><description>
/// a user has one primary assignment at a time, so a second primary in the file, or a primary while the user has another, is an error on its line:
/// an import replaces none (owner's decision, 2026-12-15);
/// </description></item>
/// <item><description>a user holds a position once at a time, so a person and a position on two lines is an error on the later one.</description></item>
/// </list>
/// <para>
/// A start date is a day, which begins at midnight in the browser's zone (<see cref="TimeZones.StartOfDay"/>), at that day's own offset,
/// as the browser does for a day picked on screen (owner's decision, 2026-12-15). Without a date, the line starts when the import runs.
/// </para>
/// </remarks>
internal sealed partial class OrgChartImportPlan
{
    // kind's values, whatever the case, in English, French and Haitian Creole, as the web app's messages name the kinds; empty for primary
    // (owner's decision, 2026-12-15). A cell in another case of intérim, or without its accent, reads too.
    private static readonly Dictionary<string, AssignmentKind> _kinds = new(StringComparer.OrdinalIgnoreCase)
    {
        [""] = AssignmentKind.Primary,
        ["primary"] = AssignmentKind.Primary,
        ["principal"] = AssignmentKind.Primary,
        ["principale"] = AssignmentKind.Primary,
        ["prensipal"] = AssignmentKind.Primary,
        ["acting"] = AssignmentKind.Acting,
        ["intérim"] = AssignmentKind.Acting,
        ["interim"] = AssignmentKind.Acting,
        ["enterim"] = AssignmentKind.Acting,
    };

    // The people file's lines, in line order.
    private readonly List<PersonLine> _people = [];

    // In a dry run, each address no user has.
    private readonly HashSet<string> _toInvite = new(EmailAddress.Comparer);

    // The file's users' assignments, withdrawn ones aside, by user.
    private ILookup<UserId, Assignment> _assignments = Array.Empty<Assignment>().ToLookup(assignment => assignment.UserId);

    private bool _dryRun;

    /// <summary>
    /// Gives each line's user its position, in line order, through <see cref="Assignment.Start"/>, which raises the same facts as giving it by hand.
    /// A line that changes nothing starts nothing. Call it after <see cref="ApplyHeads"/>: the units and positions the import created are saved by then,
    /// so the assignments' inserts find them.
    /// </summary>
    /// <param name="importedBy">The user who imports the files: each fact names them.</param>
    /// <param name="importedAt">When.</param>
    /// <returns>The assignments it started, for the caller to add to the context. None without a people file.</returns>
    /// <exception cref="InvalidOperationException"><see cref="ApplyHeads"/> wasn't called, or this was called already.</exception>
    public IReadOnlyList<Assignment> ApplyAssignments(UserId importedBy, DateTimeOffset importedAt)
    {
        if (_step != Step.HeadsApplied)
        {
            throw new InvalidOperationException("Assignments are applied once, after the heads.");
        }

        _step = Step.AssignmentsApplied;

        // Every unit by id, the new ones included: a position's unit is the one the import leaves it in.
        var units = _units.ToDictionary(node => node.Entity.Id, node => node.Entity);
        var heldByUser = new Dictionary<UserId, List<HeldPosition>>();
        var started = new List<Assignment>();
        foreach (var line in _people.Where(line => !line.Unchanged))
        {
            // A commit's lines all name a user: an address without one is an error, and a plan with errors applies nothing.
            var user = line.User!;
            var position = line.Position!.Entity;
            var unit = units[position.UnitId];
            if (!heldByUser.TryGetValue(user.Id, out var held))
            {
                held = [.. _assignments[user.Id].Select(assignment => Held(assignment, units))];
                heldByUser.Add(user.Id, held);
            }

            var assignment = Applied(Assignment.Start(
                position,
                unit,
                user.Id,
                user.DisplayName,
                user.IsDeactivated,
                line.Kind!.Value,
                line.StartsAt,
                endsAt: null,
                replacePrimary: false,
                held,
                importedBy,
                importedAt));

            // The user's next line meets it, as the plan's checks did.
            held.Add(new HeldPosition(assignment, position, unit));
            started.Add(assignment);
        }

        return started;
    }

    private void PlanPeople(PeopleImport people, Dictionary<string, PositionNode> filePositions, Dictionary<string, PositionNode> activePositions)
    {
        _dryRun = people.DryRun;
        _assignments = people.Assignments.Where(assignment => !assignment.IsWithdrawn).ToLookup(assignment => assignment.UserId);
        var now = Assignment.Instant(people.Now);

        // Each person of the file, by address, with the positions their earlier lines give them.
        var persons = new Dictionary<string, Person>(EmailAddress.Comparer);
        foreach (var raw in people.Rows)
        {
            var row = new PersonRow(raw.Line, raw.Email.Trim(), raw.PositionCode.Trim(), raw.Kind.Trim(), raw.StartDate.Trim());
            var line = new PersonLine(row);
            _people.Add(line);

            var emailValid = !Fail(ImportFile.People, row.Line, ImportColumns.Email, EmailError(row.Email));
            var positionValid = !Fail(ImportFile.People, row.Line, ImportColumns.PositionCode, CodeError(row.PositionCode, required: true));
            line.HasError = !emailValid || !positionValid;
            line.Kind = _kinds.TryGetValue(row.Kind, out var kind) ? kind : null;
            line.HasError |= Fail(ImportFile.People, row.Line, ImportColumns.Kind, line.Kind is null ? ValidationCodes.Format : null);
            line.StartsAt = StartOf(row.StartDate, people.TimeZone, now, out var dateError);
            line.HasError |= Fail(ImportFile.People, row.Line, ImportColumns.StartDate, dateError);

            var known = emailValid && Identify(line, people);
            if (positionValid)
            {
                if (filePositions.TryGetValue(row.PositionCode, out var position) || activePositions.TryGetValue(row.PositionCode, out position))
                {
                    line.Position = position;
                }
                else
                {
                    line.HasError |= Fail(ImportFile.People, row.Line, ImportColumns.PositionCode, OrganizationErrors.ImportUnknownPosition);
                }
            }

            // The rules need to know who: a user, or in a dry run someone to invite, who holds nothing yet.
            if (known)
            {
                if (!persons.TryGetValue(row.Email, out var person))
                {
                    person = new Person();
                    persons.Add(row.Email, person);
                }

                CheckAssignmentRules(line, person, now);
            }
        }
    }

    // Finds the line's user, or counts the address as someone to invite in a dry run, and says whether the line's person is known.
    private bool Identify(PersonLine line, PeopleImport people)
    {
        var row = line.Row;
        if (!people.Users.TryGetValue(row.Email, out var users) || users.Count == 0)
        {
            if (people.DryRun)
            {
                _toInvite.Add(row.Email);
                return true;
            }

            line.HasError |= Fail(ImportFile.People, row.Line, ImportColumns.Email, OrganizationErrors.ImportUserNotFound);
            return false;
        }

        if (users.Count > 1)
        {
            line.HasError |= Fail(ImportFile.People, row.Line, ImportColumns.Email, OrganizationErrors.ImportUserAmbiguous);
            return false;
        }

        line.User = users[0];
        return true;
    }

    // B4's rules, as Assignment.Start checks them and in its order, against the user's assignments and the person's earlier lines.
    private void CheckAssignmentRules(PersonLine line, Person person, DateTimeOffset now)
    {
        var row = line.Row;
        var held = line.User is { } user ? _assignments[user.Id] : [];

        if (line.Position is { } position && !person.Positions.Add(position))
        {
            line.HasError |= Fail(ImportFile.People, row.Line, ImportColumns.PositionCode, OrganizationErrors.AlreadyHolder.Code);
            return;
        }

        // A line that changes nothing breaks no rule: a user deactivated since still holds what they held (Phase 1 §1).
        if (line.Position?.Existing is { } existing
            && held.Any(assignment => assignment.PositionId == existing.Id && (assignment.EndsAt is null || assignment.EndsAt > now)))
        {
            line.Unchanged = true;
            return;
        }

        if (line.User is { IsDeactivated: true })
        {
            line.HasError |= Fail(ImportFile.People, row.Line, ImportColumns.Email, OrganizationErrors.AssignmentUserDeactivated.Code);
            return;
        }

        // A kind or a date that doesn't read has its error already; the rules below need both.
        if (line.Kind is not { } kind || line.StartsAt is not { } start)
        {
            return;
        }

        // The user's own assignments overlap from their dates; the person's earlier lines always do, since none of them ends.
        var overlapping = held.Where(assignment => assignment.Overlaps(start, null)).ToList();
        if (kind == AssignmentKind.Primary && (person.HasPrimary || overlapping.Any(assignment => assignment.Kind == AssignmentKind.Primary)))
        {
            line.HasError |= Fail(ImportFile.People, row.Line, ImportColumns.Kind, OrganizationErrors.PrimaryExists.Code);
            return;
        }

        // An assignment of this position that ended after the line's start: the user would hold it twice during that time.
        if (line.Position?.Existing is { } current && overlapping.Any(assignment => assignment.PositionId == current.Id))
        {
            line.HasError |= Fail(ImportFile.People, row.Line, ImportColumns.PositionCode, OrganizationErrors.AlreadyHolder.Code);
            return;
        }

        person.HasPrimary |= kind == AssignmentKind.Primary;
    }

    private PeopleCounts CountPeople() => new(
        _people.Count(line => line is { HasError: false, Unchanged: false }),
        _people.Count(line => line is { HasError: false, Unchanged: true }),
        _toInvite.Count);

    private HeldPosition Held(Assignment assignment, Dictionary<OrgUnitId, OrgUnit> units)
    {
        var position = _positionsById[assignment.PositionId];
        return new HeldPosition(assignment, position, units[position.UnitId]);
    }

    // The trimmed address's error as a code, or null.
    private static string? EmailError(string cell) =>
        cell.Length == 0 ? ValidationCodes.Required
        : cell.Length > EmailAddress.MaxLength ? ValidationCodes.Length
        : EmailAddress.IsValid(cell) ? null
        : ValidationCodes.Format;

    // The line's start: now without a date, otherwise the day's first instant in the browser's zone; null with the date's error.
    private static DateTimeOffset? StartOf(string cell, TimeZoneInfo zone, DateTimeOffset now, out string? error)
    {
        error = null;
        if (cell.Length == 0)
        {
            return now;
        }

        if (!DateOnly.TryParseExact(cell, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
        {
            error = ValidationCodes.Format;
            return null;
        }

        // The first and last days a date can have: an offset could take them out of an instant's range.
        if (day == DateOnly.MinValue || day == DateOnly.MaxValue)
        {
            error = ValidationCodes.Range;
            return null;
        }

        return Assignment.Instant(TimeZones.StartOfDay(day, zone));
    }

    // A line of the people file, as planned.
    private sealed class PersonLine(PersonRow row)
    {
        public PersonRow Row { get; } = row;

        public bool HasError { get; set; }

        // The user, or null: someone to invite in a dry run, or an error.
        public UserSummary? User { get; set; }

        public PositionNode? Position { get; set; }

        public AssignmentKind? Kind { get; set; }

        public DateTimeOffset? StartsAt { get; set; }

        // The user already holds the position.
        public bool Unchanged { get; set; }
    }

    // A person of the file: the positions their earlier lines name, and whether one of those starts a primary assignment.
    private sealed class Person
    {
        public HashSet<PositionNode> Positions { get; } = [];

        public bool HasPrimary { get; set; }
    }
}
