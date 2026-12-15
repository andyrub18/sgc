using Sgc.Modules.Organization.Contracts;
using Sgc.Modules.Organization.Contracts.Events;
using Sgc.Modules.Organization.Domain;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Organization.Tests.Domain;

/// <summary>The record of a committed import (tasks B7 and B8): what it keeps, and the fact it raises.</summary>
public sealed class OrgChartImportTests
{
    private static readonly DateTimeOffset _at = new(2026, 12, 14, 15, 30, 0, TimeSpan.Zero);

    private readonly UserId _admin = UserId.New();

    [Fact]
    public void Record_KeepsTheFiles_AndRaisesTheImport()
    {
        var units = new ImportedFile(new string('a', 64), 2, 1, 0);
        var people = new ImportedFile(new string('b', 64), 5, 0, 1);

        var import = OrgChartImport.Record(units, null, people, _admin, _at);

        Assert.Equal(
            (units, (ImportedFile?)null, people, _admin, _at),
            (import.Units, import.Positions, import.People, import.ImportedBy, import.ImportedAt));
        var imported = Assert.IsType<OrgChartImported>(Assert.Single(((IHasIntegrationEvents)import).IntegrationEvents));
        Assert.Equal(new OrgChartImported(import.Id, units, null, people, _admin, _at) { FactId = imported.FactId }, imported);
    }

    [Fact]
    public void Record_OfAPeopleFileAlone_IsAnImport()
    {
        var people = new ImportedFile(new string('b', 64), 6, 0, 0);

        var import = OrgChartImport.Record(null, null, people, _admin, _at);

        Assert.Equal(people, import.People);
    }

    [Fact]
    public void Record_WithoutAFile_IsABug()
    {
        Assert.Throws<ArgumentException>(() => OrgChartImport.Record(null, null, null, _admin, _at));
    }
}
