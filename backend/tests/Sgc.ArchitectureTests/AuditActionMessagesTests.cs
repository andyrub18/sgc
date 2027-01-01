using System.Reflection;
using System.Runtime.CompilerServices;
using Sgc.Modules.Audit.Contracts;

namespace Sgc.ArchitectureTests;

/// <summary>
/// Every action the audit log records has a name in each of the web app's languages (Phase 1 task E11): in <c>web/messages/{fr,ht,en}.json</c>,
/// <c>audit_action_</c> and the action with its dots as underscores. Without one, the log shows the action's code.
/// </summary>
/// <remarks>
/// <c>web/src/features/audit/actions.ts</c> lists the same messages by action, and the web tests compare the two. They also show an entry
/// of each action, with the data its facts' tests pin.
/// </remarks>
public sealed class AuditActionMessagesTests
{
    private const string Prefix = "audit_action_";

    private static readonly Lazy<IReadOnlyList<string>> _actions = new(FindActions);

    public static TheoryData<string> Locales => ["fr", "ht", "en"];

    [Fact]
    public void Actions_AreDistinct_AndSoAreTheirKeys()
    {
        // Two events under one action would read the same in the log, and a.b_c and a.b.c would share a key.
        Assert.NotEmpty(_actions.Value);
        Assert.Equal(_actions.Value.Distinct(), _actions.Value);
        Assert.Equal(_actions.Value.Count, _actions.Value.Select(KeyOf).Distinct().Count());
    }

    [Theory]
    [MemberData(nameof(Locales))]
    public void EveryAction_HasAName(string locale)
    {
        var messages = WebMessages.Of(locale);

        var missing = _actions.Value
            .Select(KeyOf)
            .Where(key => !messages.TryGetValue(key, out var message) || string.IsNullOrWhiteSpace(message))
            .ToList();

        Assert.True(
            missing.Count == 0,
            $"web/messages/{locale}.json doesn't have these messages. Add each to fr.json, ht.json and en.json, the action to " +
            "web/src/features/audit/actions.ts, and what its data says to AuditDetails.tsx next to it:" +
            Environment.NewLine + string.Join(Environment.NewLine, missing));
    }

    [Theory]
    [MemberData(nameof(Locales))]
    public void EveryActionMessage_HasAnAction(string locale)
    {
        var expected = _actions.Value.Select(KeyOf).ToHashSet(StringComparer.Ordinal);

        var orphans = WebMessages.Of(locale).Keys.Where(key => key.StartsWith(Prefix, StringComparison.Ordinal) && !expected.Contains(key));

        Assert.Empty(orphans);
    }

    private static string KeyOf(string action) => Prefix + action.Replace('.', '_');

    // An event's action is the same whatever the event says, so an instance without its values is enough to read it.
    private static List<string> FindActions() =>
        [.. SgcAssemblies.Paths
            .Select(Assembly.LoadFrom)
            .SelectMany(assembly => assembly.GetTypes())
            .Where(type => type is { IsClass: true, IsAbstract: false } && typeof(IAuditFact).IsAssignableFrom(type))
            .Select(type => ((IAuditFact)RuntimeHelpers.GetUninitializedObject(type)).Action)
            .Order(StringComparer.Ordinal)];
}
