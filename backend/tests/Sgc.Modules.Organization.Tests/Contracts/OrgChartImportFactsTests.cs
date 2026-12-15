using System.Text.Json;
using Sgc.Modules.Audit.Contracts;
using Sgc.Modules.Organization.Contracts;
using Sgc.Modules.Organization.Contracts.Events;
using Sgc.Shared.Infrastructure.Http;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Organization.Tests.Contracts;

/// <summary>
/// What an import of the org chart says to the audit log (tasks B7 and B8, ADR-0014, ADR-0022): a configuration change, by the user who imported the files,
/// about the import, with each file's hash and counts. <c>ImportTests</c> in Sgc.IntegrationTests checks the stored entry.
/// </summary>
public sealed class OrgChartImportFactsTests
{
    private static readonly DateTimeOffset _at = new(2026, 12, 14, 15, 30, 0, TimeSpan.Zero);

    private static readonly JsonSerializerOptions _json = new(JsonSerializerOptions.Web) { Converters = { new StronglyTypedIdJsonConverter() } };

    private static readonly OrgChartImportId _import = OrgChartImportId.From(Guid.Parse("019b1c2e-0000-7000-8000-0000000000f1"));

    private static readonly string _unitsHash = new('a', 64);

    private static readonly string _peopleHash = new('b', 64);

    private readonly UserId _admin = UserId.New();

    [Fact]
    public void Imported_IsTheUserImportingTheFiles_WithEachFilesHashAndCounts()
    {
        IAuditFact fact = new OrgChartImported(_import, new ImportedFile(_unitsHash, 12, 3, 40), null, new ImportedFile(_peopleHash, 6, 0, 2), _admin, _at);

        Assert.Equal("organization.chart.imported", fact.Action);
        Assert.Equal(new AuditSubject("org_chart_import", _import.Value.ToString("D")), fact.Subject);
        var expected = JsonDocument.Parse(
            $$"""
            {
              "units":{"sha256":"{{_unitsHash}}","created":12,"updated":3,"unchanged":40},
              "positions":null,
              "people":{"sha256":"{{_peopleHash}}","created":6,"updated":0,"unchanged":2}
            }
            """).RootElement;
        var actual = JsonSerializer.SerializeToElement(fact.Data, _json);
        Assert.True(JsonElement.DeepEquals(expected, actual), $"Expected {expected}, got {actual}.");
        Assert.Equal(_admin, fact.Actor);
        Assert.Null(fact.OnBehalfOf);
        Assert.Null(fact.ConcernedTenant);
        Assert.Equal(_at, fact.OccurredAt);
    }

    [Fact]
    public void EachFact_HasItsOwnFactId_AUuidVersion7()
    {
        IAuditFact[] facts =
        [
            new OrgChartImported(_import, null, new ImportedFile(_unitsHash, 0, 0, 1), null, _admin, _at),
            new OrgChartImported(_import, null, new ImportedFile(_unitsHash, 0, 0, 1), null, _admin, _at),
        ];

        Assert.All(facts, fact => Assert.Equal(7, fact.FactId.Version));
        Assert.NotEqual(facts[0].FactId, facts[1].FactId);
    }
}
