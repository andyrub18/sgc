using ArchUnitNET.Domain;
using ArchUnitNET.Fluent;

namespace Sgc.ArchitectureTests;

/// <summary>Fails the test with every violation of an ArchUnitNET rule. Stands in for the ArchUnitNET xUnit adapter.</summary>
internal static class ArchAssert
{
    public static void NoViolations(IArchRule rule, Architecture architecture)
    {
        var violations = rule.Evaluate(architecture)
            .Where(result => !result.Passed)
            .Select(result => "- " + result.Description)
            .ToList();

        if (violations.Count > 0)
        {
            Assert.Fail($"{rule.Description}{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");
        }
    }
}
