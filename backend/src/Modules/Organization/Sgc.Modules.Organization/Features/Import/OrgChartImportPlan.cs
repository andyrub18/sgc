using Sgc.Modules.Organization.Contracts;
using Sgc.Modules.Organization.Domain;
using Sgc.Shared.Infrastructure.Validation;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Organization.Features.Import;

/// <summary>
/// What an import's rows would do to the tenant's org chart (tasks B7 and B8): each row's errors, and what each file's rows create, update or leave unchanged.
/// A plan without errors applies to the tenant's units and positions, through their own methods, so that the import raises the same facts as the same
/// changes made by hand.
/// </summary>
/// <remarks>
/// <para>
/// Rows name units and positions by code, whatever the case. A code that an active unit or position has updates it; any other code creates one,
/// a code that only an archived one has included (owner's decision, 2026-12-14). Every cell replaces the stored value, an empty one too:
/// an empty <c>parent_code</c> makes the unit a top-level one, an empty <c>reports_to_code</c> clears the reporting line,
/// and a <c>unit_head</c> that says no clears the head the position is. An import archives and deletes nothing.
/// </para>
/// <para>
/// The plan checks what the domain would refuse, against the units and positions as the files would leave them, so that applying never meets
/// a refusal: an unknown unit or position, a code twice in a file, a loop of parents or reporting lines, a tree with too many levels, two heads for one unit.
/// Each row gets every error it has, so that one report lists them all. A row's code that isn't valid, or that an earlier row has, leaves the row out
/// of the plan; any other row stays in, so that rows naming it get no error of their own.
/// </para>
/// <para>
/// Applying takes three steps, with a save after the first: <see cref="ApplyStructure"/> creates and changes units and positions, <see cref="ApplyHeads"/>
/// then sets and clears heads, and <see cref="ApplyAssignments"/> gives the people their positions. A new unit whose head is a new position would otherwise
/// need both rows inserted before each other. The people file's rules are in <c>OrgChartImportPlan.People.cs</c>.
/// </para>
/// </remarks>
internal sealed partial class OrgChartImportPlan
{
    // unit_head's values, whatever the case: in English, French and Haitian Creole, and as spreadsheets write a checkbox (owner's decision, 2026-12-14).
    private static readonly HashSet<string> _yes = new(["1", "true", "yes", "oui", "wi", "x"], StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> _no = new(["", "0", "false", "no", "non"], StringComparer.OrdinalIgnoreCase);

    private readonly List<ImportError> _errors = [];

    // Every unit and position: the tenant's, archived ones included, then those the rows create.
    private readonly List<UnitNode> _units = [];
    private readonly List<PositionNode> _positions = [];

    // The rows that stay in the plan, in line order.
    private readonly List<UnitNode> _unitRows = [];
    private readonly List<PositionNode> _positionRows = [];

    // Each unit that a row makes a position the head of, with that row.
    private readonly Dictionary<UnitNode, PositionNode> _heads = [];

    private readonly Dictionary<PositionId, Position> _positionsById = [];

    private Step _step;

    private OrgChartImportPlan()
    {
    }

    private enum Step
    {
        Planned,
        StructureApplied,
        HeadsApplied,
        AssignmentsApplied,
    }

    /// <summary>The rows' errors, by file, line and column. A plan with one applies nothing.</summary>
    public IReadOnlyList<ImportError> Errors { get; private set; } = [];

    /// <summary>What the units file's rows do, or <see langword="null"/> without a units file.</summary>
    public ImportCounts? Units { get; private set; }

    /// <summary>What the positions file's rows do, or <see langword="null"/> without a positions file.</summary>
    public ImportCounts? Positions { get; private set; }

    /// <summary>What the people file's lines do, or <see langword="null"/> without a people file.</summary>
    public PeopleCounts? People { get; private set; }

    /// <summary>Plans the import of <paramref name="units"/>, <paramref name="positions"/> and <paramref name="people"/> into the tenant's org chart.</summary>
    /// <param name="units">The units file's rows, or <see langword="null"/> without a units file.</param>
    /// <param name="positions">The positions file's rows, or <see langword="null"/> without a positions file.</param>
    /// <param name="tenantUnits">Every unit of the tenant, archived ones included, tracked, read under the structure lock.</param>
    /// <param name="tenantPositions">Every position of the tenant, archived ones included, tracked, read under the structure lock.</param>
    /// <param name="people">The people file, with what its lines are checked against, or <see langword="null"/> without a people file.</param>
    /// <exception cref="ArgumentException">No file is given.</exception>
    public static OrgChartImportPlan Create(
        IReadOnlyList<UnitRow>? units,
        IReadOnlyList<PositionRow>? positions,
        IEnumerable<OrgUnit> tenantUnits,
        IEnumerable<Position> tenantPositions,
        PeopleImport? people = null)
    {
        ArgumentNullException.ThrowIfNull(tenantUnits);
        ArgumentNullException.ThrowIfNull(tenantPositions);
        if (units is null && positions is null && people is null)
        {
            throw new ArgumentException("An import has a units file, a positions file, a people file, or several.", nameof(units));
        }

        var plan = new OrgChartImportPlan();
        var (fileUnits, activeUnits, unitsById) = plan.PlanUnits(units ?? [], tenantUnits);
        var (filePositions, activePositions) = plan.PlanPositions(positions ?? [], tenantPositions, fileUnits, activeUnits, unitsById);
        if (people is not null)
        {
            plan.PlanPeople(people, filePositions, activePositions);
        }

        plan.Errors = [.. plan._errors.OrderBy(error => error.File).ThenBy(error => error.Line).ThenBy(ColumnIndex)];
        if (units is not null)
        {
            plan.Units = Count(plan._unitRows, node => node.HasError, node => node.Existing is null, plan.Changes);
        }

        if (positions is not null)
        {
            plan.Positions = Count(plan._positionRows, node => node.HasError, node => node.Existing is null, plan.Changes);
        }

        if (people is not null)
        {
            plan.People = plan.CountPeople();
        }

        return plan;
    }

    /// <summary>
    /// Creates the rows' new units and positions, and changes and moves the others, parents first and reporting lines first.
    /// Units under a unit that moves take its new path, as a move by hand moves its subtree. Save the changes, then call <see cref="ApplyHeads"/>.
    /// </summary>
    /// <param name="importedBy">The user who imports the files: each fact names them.</param>
    /// <param name="importedAt">When.</param>
    /// <returns>The units and positions it created, for the caller to add to the context.</returns>
    /// <exception cref="InvalidOperationException">The plan has errors, is a dry run's, or was applied already.</exception>
    public (IReadOnlyList<OrgUnit> Units, IReadOnlyList<Position> Positions) ApplyStructure(UserId importedBy, DateTimeOffset importedAt)
    {
        if (Errors.Count > 0)
        {
            throw new InvalidOperationException("An import with errors applies nothing.");
        }

        if (_dryRun)
        {
            throw new InvalidOperationException("A dry run applies nothing: its people may not be users yet.");
        }

        if (_step != Step.Planned)
        {
            throw new InvalidOperationException("The import was applied already.");
        }

        _step = Step.StructureApplied;

        var newUnits = new List<OrgUnit>();
        foreach (var node in ParentsFirst(_units, node => node.Parent))
        {
            if (node.Existing is not { } unit)
            {
                var row = node.Row!;
                var created = Applied(OrgUnit.Create(node.Parent?.Entity, row.Code, row.Name, row.Type, codeTaken: false, importedBy, importedAt));
                node.Entity = created;
                newUnits.Add(created);
                continue;
            }

            if (node.Row is { } changed)
            {
                Applied(unit.Change(changed.Code, changed.Name, changed.Type, codeTaken: false, importedBy, importedAt));
            }

            // Parents come first, so a parent already has its final path, which the unit takes, by a move or by following it.
            if (node.Parent != node.CurrentParent)
            {
                // Its sub-units follow later in this loop, or leave it: the plan checked how deep each unit ends up.
                Applied(unit.MoveUnder(node.Parent?.Entity, node.CurrentParent?.Entity, levelsBelow: 0, importedBy, importedAt));
            }
            else
            {
                unit.FollowParent(node.Parent?.Entity);
            }
        }

        var newPositions = new List<Position>();
        foreach (var node in ParentsFirst(_positions, node => node.ReportsTo))
        {
            if (node.Existing is not { } position)
            {
                var row = node.Row!;
                var created = Applied(
                    Position.Create(node.Unit!.Entity, row.Code, row.Title, node.ReportsTo?.Entity, codeTaken: false, importedBy, importedAt));
                node.Entity = created;
                newPositions.Add(created);
                _positionsById.Add(created.Id, created);
                continue;
            }

            if (node.Row is not { } changed)
            {
                continue;
            }

            var newReportsTo = node.ReportsTo?.Entity;
            IReadOnlyCollection<PositionId> chain = newReportsTo is not null && newReportsTo.Id != position.ReportsToId ? ChainFrom(newReportsTo) : [];
            Applied(position.Change(
                node.CurrentUnit!.Entity,
                node.Unit!.Entity,
                changed.Code,
                changed.Title,
                node.CurrentReportsTo?.Entity,
                newReportsTo,
                chain,
                codeTaken: false,
                importedBy,
                importedAt));
        }

        return (newUnits, newPositions);
    }

    /// <summary>
    /// Makes each position whose row says so its unit's head, replacing the head the unit had, and clears the head of a unit whose head's row says no,
    /// unless another row gives the unit a head. Call it once the changes of <see cref="ApplyStructure"/> are saved.
    /// </summary>
    /// <param name="importedBy">The user who imports the files: each fact names them.</param>
    /// <param name="importedAt">When.</param>
    /// <exception cref="InvalidOperationException"><see cref="ApplyStructure"/> wasn't called, or this was called already.</exception>
    public void ApplyHeads(UserId importedBy, DateTimeOffset importedAt)
    {
        if (_step != Step.StructureApplied)
        {
            throw new InvalidOperationException("Heads are applied once, after the structure.");
        }

        _step = Step.HeadsApplied;

        foreach (var node in _positionRows)
        {
            var unitNode = node.Unit!;
            var unit = unitNode.Entity;
            var position = node.Entity;
            if (node.Head is true)
            {
                var currentHead = unit.HeadPositionId is { } headId ? _positionsById[headId].Reference() : null;
                Applied(unit.SetHead(position, currentHead, importedBy, importedAt));
            }
            else if (unit.HeadPositionId == position.Id && !_heads.ContainsKey(unitNode))
            {
                Applied(unit.SetHead(null, position.Reference(), importedBy, importedAt));
            }
        }
    }

    private (Dictionary<string, UnitNode> FileUnits, Dictionary<string, UnitNode> ActiveUnits, Dictionary<OrgUnitId, UnitNode> UnitsById) PlanUnits(
        IReadOnlyList<UnitRow> rows, IEnumerable<OrgUnit> tenantUnits)
    {
        var byId = new Dictionary<OrgUnitId, UnitNode>();
        var active = new Dictionary<string, UnitNode>(StringComparer.OrdinalIgnoreCase);
        foreach (var unit in tenantUnits)
        {
            var node = new UnitNode(unit);
            _units.Add(node);
            byId.Add(unit.Id, node);
            if (unit.Status == OrgUnitStatus.Active)
            {
                active.Add(unit.Code, node);
            }
        }

        foreach (var node in _units)
        {
            node.CurrentParent = node.Parent = node.Existing!.ParentId is { } parentId ? byId[parentId] : null;
        }

        // Each code of the file, to the node of its first row: the active unit it updates, or the unit it creates.
        var file = new Dictionary<string, UnitNode>(StringComparer.OrdinalIgnoreCase);
        var parentCodes = new List<(UnitNode Node, bool Valid)>();
        foreach (var raw in rows)
        {
            var row = new UnitRow(raw.Line, raw.Code.Trim(), raw.Name.Trim(), raw.Type.Trim(), raw.ParentCode.Trim());
            var codeValid = !Fail(ImportFile.Units, row.Line, ImportColumns.Code, CodeError(row.Code, required: true));
            var hasError = !codeValid;
            hasError |= Fail(ImportFile.Units, row.Line, ImportColumns.Name, LineError(row.Name, OrgUnit.NameMaxLength));
            hasError |= Fail(ImportFile.Units, row.Line, ImportColumns.Type, LineError(row.Type, OrgUnit.TypeMaxLength));
            var parentValid = !Fail(ImportFile.Units, row.Line, ImportColumns.ParentCode, CodeError(row.ParentCode, required: false));
            hasError |= !parentValid;

            if (!codeValid)
            {
                continue;
            }

            if (file.ContainsKey(row.Code))
            {
                Fail(ImportFile.Units, row.Line, ImportColumns.Code, OrganizationErrors.ImportDuplicateCode);
                continue;
            }

            if (!active.TryGetValue(row.Code, out var node))
            {
                node = new UnitNode(null);
                _units.Add(node);
            }

            node.Row = row;
            node.HasError = hasError;
            file.Add(row.Code, node);
            _unitRows.Add(node);
            parentCodes.Add((node, parentValid));
        }

        // A parent that isn't known, or a cell that isn't a code, leaves the row at the top for the loop check: it has an error already.
        foreach (var (node, valid) in parentCodes)
        {
            var parentCode = node.Row!.ParentCode;
            node.Parent = null;
            if (!valid || parentCode.Length == 0)
            {
                continue;
            }

            if (file.TryGetValue(parentCode, out var parent) || active.TryGetValue(parentCode, out parent))
            {
                node.Parent = parent;
            }
            else
            {
                node.HasError |= Fail(ImportFile.Units, node.Row.Line, ImportColumns.ParentCode, OrganizationErrors.ImportUnknownUnit);
            }
        }

        // The tenant's tree has no loop, so a loop goes through a row: each of its rows gets the error.
        var onLoops = OnLoops(_units, node => node.Parent);
        foreach (var node in onLoops.Where(node => node.Row is not null))
        {
            node.HasError |= Fail(ImportFile.Units, node.Row!.Line, ImportColumns.ParentCode, OrganizationErrors.ImportParentCycle);
        }

        // A unit past the last level is reported once, on its row, or on the closest row above it when the file leaves it out: that row, or one above, moves it.
        var tooDeep = _units.Where(node => IsTooDeep(node, onLoops)).Select(ClosestRow).OfType<UnitNode>().Distinct().ToList();
        foreach (var node in tooDeep)
        {
            node.HasError |= Fail(ImportFile.Units, node.Row!.Line, ImportColumns.ParentCode, OrganizationErrors.TooDeep.Code);
        }

        return (file, active, byId);
    }

    private (Dictionary<string, PositionNode> FilePositions, Dictionary<string, PositionNode> ActivePositions) PlanPositions(
        IReadOnlyList<PositionRow> rows,
        IEnumerable<Position> tenantPositions,
        Dictionary<string, UnitNode> fileUnits,
        Dictionary<string, UnitNode> activeUnits,
        Dictionary<OrgUnitId, UnitNode> unitsById)
    {
        var byId = new Dictionary<PositionId, PositionNode>();
        var active = new Dictionary<string, PositionNode>(StringComparer.OrdinalIgnoreCase);
        foreach (var position in tenantPositions)
        {
            var node = new PositionNode(position);
            _positions.Add(node);
            byId.Add(position.Id, node);
            _positionsById.Add(position.Id, position);
            if (position.Status == PositionStatus.Active)
            {
                active.Add(position.Code, node);
            }
        }

        foreach (var node in _positions)
        {
            var position = node.Existing!;
            node.CurrentUnit = node.Unit = unitsById[position.UnitId];
            node.CurrentReportsTo = node.ReportsTo = position.ReportsToId is { } reportsToId ? byId[reportsToId] : null;
        }

        var file = new Dictionary<string, PositionNode>(StringComparer.OrdinalIgnoreCase);
        var references = new List<(PositionNode Node, bool UnitValid, bool ReportsToValid)>();
        foreach (var raw in rows)
        {
            var row = new PositionRow(raw.Line, raw.Code.Trim(), raw.Title.Trim(), raw.UnitCode.Trim(), raw.ReportsToCode.Trim(), raw.UnitHead.Trim());
            var codeValid = !Fail(ImportFile.Positions, row.Line, ImportColumns.Code, CodeError(row.Code, required: true));
            var hasError = !codeValid;
            hasError |= Fail(ImportFile.Positions, row.Line, ImportColumns.Title, LineError(row.Title, Position.TitleMaxLength));
            var unitValid = !Fail(ImportFile.Positions, row.Line, ImportColumns.UnitCode, CodeError(row.UnitCode, required: true));
            var reportsToValid = !Fail(ImportFile.Positions, row.Line, ImportColumns.ReportsToCode, CodeError(row.ReportsToCode, required: false));
            bool? head = _yes.Contains(row.UnitHead) ? true : _no.Contains(row.UnitHead) ? false : null;
            hasError |= Fail(ImportFile.Positions, row.Line, ImportColumns.UnitHead, head is null ? ValidationCodes.Format : null);
            hasError |= !unitValid || !reportsToValid;

            if (!codeValid)
            {
                continue;
            }

            if (file.ContainsKey(row.Code))
            {
                Fail(ImportFile.Positions, row.Line, ImportColumns.Code, OrganizationErrors.ImportDuplicateCode);
                continue;
            }

            if (!active.TryGetValue(row.Code, out var node))
            {
                node = new PositionNode(null);
                _positions.Add(node);
            }

            node.Row = row;
            node.Head = head;
            node.HasError = hasError;
            file.Add(row.Code, node);
            _positionRows.Add(node);
            references.Add((node, unitValid, reportsToValid));
        }

        // As for parents: a reference that isn't known leaves it empty, and the row has an error.
        foreach (var (node, unitValid, reportsToValid) in references)
        {
            var row = node.Row!;
            node.Unit = null;
            if (unitValid)
            {
                if (fileUnits.TryGetValue(row.UnitCode, out var unit) || activeUnits.TryGetValue(row.UnitCode, out unit))
                {
                    node.Unit = unit;
                }
                else
                {
                    node.HasError |= Fail(ImportFile.Positions, row.Line, ImportColumns.UnitCode, OrganizationErrors.ImportUnknownUnit);
                }
            }

            node.ReportsTo = null;
            if (reportsToValid && row.ReportsToCode.Length > 0)
            {
                if (file.TryGetValue(row.ReportsToCode, out var reportsTo) || active.TryGetValue(row.ReportsToCode, out reportsTo))
                {
                    node.ReportsTo = reportsTo;
                }
                else
                {
                    node.HasError |= Fail(ImportFile.Positions, row.Line, ImportColumns.ReportsToCode, OrganizationErrors.ImportUnknownPosition);
                }
            }
        }

        foreach (var node in OnLoops(_positions, node => node.ReportsTo).Where(node => node.Row is not null))
        {
            node.HasError |= Fail(ImportFile.Positions, node.Row!.Line, ImportColumns.ReportsToCode, OrganizationErrors.ImportReportingCycle);
        }

        foreach (var node in _positionRows.Where(node => node is { Head: true, Unit: not null }))
        {
            if (!_heads.TryAdd(node.Unit!, node))
            {
                node.HasError |= Fail(ImportFile.Positions, node.Row!.Line, ImportColumns.UnitHead, OrganizationErrors.ImportTwoHeads);
            }
        }

        return (file, active);
    }

    // Whether the row changes its unit: a code in another case counts, as it does by hand. Values are compared trimmed, as they're stored.
    private bool Changes(UnitNode node)
    {
        var (row, unit) = (node.Row!, node.Existing!);
        return row.Code != unit.Code || row.Name != unit.Name || row.Type != unit.Type || node.Parent != node.CurrentParent;
    }

    // Whether the row changes its position, or which position heads its unit.
    private bool Changes(PositionNode node)
    {
        var (row, position) = (node.Row!, node.Existing!);
        if (row.Code != position.Code || row.Title != position.Title || node.Unit != node.CurrentUnit || node.ReportsTo != node.CurrentReportsTo)
        {
            return true;
        }

        // The unit is the current one, so it's one of the tenant's.
        var unit = node.Unit!;
        var head = unit.Existing!.HeadPositionId;
        return node.Head is true ? head != position.Id : head == position.Id && !_heads.ContainsKey(unit);
    }

    // Records the error, when there is one, and says whether there was.
    private bool Fail(ImportFile file, int line, string column, string? code)
    {
        if (code is null)
        {
            return false;
        }

        _errors.Add(new ImportError(file, line, column, code));
        return true;
    }

    // The trimmed cell's error as a code (OrgTextRules), or null.
    private static string? CodeError(string cell, bool required) =>
        cell.Length == 0 ? (required ? ValidationCodes.Required : null)
        : cell.Length > OrgTextRules.CodeMaxLength ? ValidationCodes.Length
        : OrgTextRules.IsValidCode(cell) ? null
        : ValidationCodes.Format;

    // The trimmed cell's error as a line of text (OrgTextRules), or null.
    private static string? LineError(string cell, int maxLength) =>
        cell.Length == 0 ? ValidationCodes.Required
        : cell.Length > maxLength ? ValidationCodes.Length
        : OrgTextRules.HasControlCharacter(cell) ? ValidationCodes.Format
        : null;

    private PositionId[] ChainFrom(Position start)
    {
        var chain = new HashSet<PositionId>();
        for (Position? position = start; position is not null && chain.Add(position.Id);)
        {
            position = position.ReportsToId is { } above ? _positionsById[above] : null;
        }

        return [.. chain];
    }

    private static ImportCounts Count<TNode>(IEnumerable<TNode> rows, Func<TNode, bool> hasError, Func<TNode, bool> isNew, Func<TNode, bool> changes)
    {
        var (created, updated, unchanged) = (0, 0, 0);
        foreach (var row in rows.Where(row => !hasError(row)))
        {
            if (isNew(row))
            {
                created++;
            }
            else if (changes(row))
            {
                updated++;
            }
            else
            {
                unchanged++;
            }
        }

        return new ImportCounts(created, updated, unchanged);
    }

    // Whether the files would leave the unit past the tree's last level. A loop has no top to count from, and its rows have their own error.
    private static bool IsTooDeep(UnitNode unit, HashSet<UnitNode> onLoops)
    {
        var level = 0;
        for (UnitNode? node = unit; node is not null; node = node.Parent)
        {
            if (onLoops.Contains(node))
            {
                return false;
            }

            if (++level > OrgUnit.MaxDepth)
            {
                return true;
            }
        }

        return false;
    }

    // The unit itself when the file has a row for it, else the closest unit above it that has one. The tenant's own tree has no loop, so the walk ends.
    private static UnitNode? ClosestRow(UnitNode unit)
    {
        var node = unit;
        while (node is { Row: null })
        {
            node = node.Parent;
        }

        return node;
    }

    // The nodes on a loop of next(…). Each walk goes up until it meets a node seen before: on this walk, it closed a loop.
    // Iterative, so that a chain thousands of rows long can't overflow the stack.
    private static HashSet<TNode> OnLoops<TNode>(IReadOnlyList<TNode> nodes, Func<TNode, TNode?> next)
        where TNode : class
    {
        var onWalk = new HashSet<TNode>();
        var seen = new HashSet<TNode>();
        var onLoops = new HashSet<TNode>();
        var walk = new List<TNode>();
        foreach (var start in nodes)
        {
            walk.Clear();
            onWalk.Clear();
            for (var node = start; node is not null && seen.Add(node); node = next(node))
            {
                walk.Add(node);
                onWalk.Add(node);
            }

            var end = walk.Count > 0 ? next(walk[^1]) : null;
            if (end is not null && onWalk.Contains(end))
            {
                onLoops.UnionWith(walk.Skip(walk.IndexOf(end)));
            }
        }

        return onLoops;
    }

    // The nodes ordered so that each comes after next(…), its parent or the position it reports to. They have no loop: the plan has no error.
    private static List<TNode> ParentsFirst<TNode>(IReadOnlyList<TNode> nodes, Func<TNode, TNode?> next)
        where TNode : class
    {
        var depths = new Dictionary<TNode, int>();
        var walk = new List<TNode>();
        foreach (var start in nodes)
        {
            walk.Clear();
            var node = start;
            for (; node is not null && !depths.ContainsKey(node); node = next(node))
            {
                walk.Add(node);
                if (walk.Count > nodes.Count)
                {
                    throw new InvalidOperationException("The import's plan has a loop, which it should have reported.");
                }
            }

            var depth = node is null ? -1 : depths[node];
            for (var i = walk.Count - 1; i >= 0; i--)
            {
                depths[walk[i]] = ++depth;
            }
        }

        return [.. nodes.OrderBy(node => depths[node])];
    }

    private static T Applied<T>(Result<T> result) =>
        result.IsSuccess ? result.Value : throw Refused(result.Error);

    private static void Applied(Result result)
    {
        if (result.Error is { } error)
        {
            throw Refused(error);
        }
    }

    private static InvalidOperationException Refused(Error error) =>
        new($"The import's plan let through a change that the domain refuses ({error.Code}): the plan's checks are incomplete.");

    // Where the error's column is in its file, so that a line's errors come in the columns' order.
    private static int ColumnIndex(ImportError error)
    {
        var columns = ImportColumns.Of(error.File);
        for (var i = 0; i < columns.Count; i++)
        {
            if (columns[i] == error.Column)
            {
                return i;
            }
        }

        return -1;
    }

    // A unit of the plan: one of the tenant's, which a row may update, or one a row creates.
    private sealed class UnitNode(OrgUnit? existing)
    {
        public OrgUnit? Existing { get; } = existing;

        public UnitRow? Row { get; set; }

        public bool HasError { get; set; }

        public UnitNode? CurrentParent { get; set; }

        // The parent the files leave it under.
        public UnitNode? Parent { get; set; }

        // The unit itself: the tenant's, or the one ApplyStructure creates.
        public OrgUnit Entity { get; set; } = existing!;
    }

    // A position of the plan: one of the tenant's, which a row may update, or one a row creates.
    private sealed class PositionNode(Position? existing)
    {
        public Position? Existing { get; } = existing;

        public PositionRow? Row { get; set; }

        public bool? Head { get; set; }

        public bool HasError { get; set; }

        public UnitNode? CurrentUnit { get; set; }

        // The unit the files leave it in.
        public UnitNode? Unit { get; set; }

        public PositionNode? CurrentReportsTo { get; set; }

        // The position the files leave it reporting to.
        public PositionNode? ReportsTo { get; set; }

        // The position itself: the tenant's, or the one ApplyStructure creates.
        public Position Entity { get; set; } = existing!;
    }
}
