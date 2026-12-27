using System.Reflection;
using System.Text.Json;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Sgc.Shared.Infrastructure.Http;
using Sgc.Shared.Kernel;

namespace Sgc.ArchitectureTests;

/// <summary>
/// Every code the API can answer with has a message in each of the web app's languages (Phase 0 task G8). Users see the message that
/// <c>web/messages/{fr,ht,en}.json</c> keeps for a problem's code, never its English <c>detail</c> (C4). A code's key is <c>err_</c>
/// and the code with its dots as underscores (G3, <c>web/src/api/server-error-messages.ts</c>).
/// </summary>
/// <remarks>
/// The codes come from the SGC assemblies: every <c>static readonly <see cref="Error"/></c> field, wherever it is
/// (the modules' <c>&lt;Name&gt;Errors</c>, and Shared.Infrastructure's tenant resolution, CSRF filter and permission handler),
/// the <c>const string</c> validation codes of the <c>&lt;Name&gt;Errors</c> classes and of <c>ValidationCodes</c>,
/// and the codes the framework's statuses get. Two rules make sure no code escapes the scan: an <see cref="Error"/> is created only
/// in a static field's initializer, and a validation error is recorded only with a constant code.
/// </remarks>
public sealed class ErrorMessagesTests
{
    // The statuses the framework sets that a user can meet, which get a code from ErrorHandlingExtensions.DefaultCode:
    // a malformed request, an unknown route, a request over the server's limit (the import's files, B7), an unhandled exception.
    // A 401 sends the SPA to sign-in instead of showing a message, and 405 or 415 come only from a client bug: those, like any code
    // without a message, show the general one (err_unknown).
    private static readonly int[] _frameworkStatuses = [400, 404, 413, 500];

    // Codes only the web app uses: a call that got no answer.
    private static readonly string[] _clientCodes = ["network.unreachable"];

    private const string UnknownKey = "err_unknown";

    // Error's constructor is private, so its factories (Invalid, NotFound, Conflict, Forbidden, Unavailable) are the only way to create one.
    private static readonly HashSet<string> _errorFactories =
    [
        .. typeof(Error).GetMethods(BindingFlags.Public | BindingFlags.Static)
            .Where(method => method.ReturnType == typeof(Error))
            .Select(method => $"{typeof(Error).FullName}::{method.Name}"),
    ];

    private const string ValidationAdd = "Sgc.Shared.Infrastructure.Validation.ValidationErrors::Add";

    private static readonly Lazy<IReadOnlyList<string>> _codes = new(FindCodes);

    public static TheoryData<string> Locales => ["fr", "ht", "en"];

    [Fact]
    public void Scan_FindsTheCodesOfEverySource()
    {
        Assert.Contains("audit.entries.unreadable", _codes.Value); // a module's Error
        Assert.Contains("tenancy.tenant.not_found", _codes.Value); // an Error outside the modules
        Assert.Contains("csrf.header_missing", _codes.Value);
        Assert.Contains("authorization.permission_missing", _codes.Value);
        Assert.Contains("identity.preferences.theme_not_supported", _codes.Value); // a module's validation code
        Assert.Contains("validation.failed", _codes.Value); // ValidationCodes
        Assert.Contains("http.internal_server_error", _codes.Value); // a status the framework sets
    }

    [Fact]
    public void Codes_AreWellFormed_AndNoTwoShareAMessageKey()
    {
        Assert.All(_codes.Value, code => Assert.True(Error.IsValidCode(code), $"'{code}' isn't a well-formed code."));

        var shared = _codes.Value.Concat(_clientCodes)
            .GroupBy(MessageKey)
            .Where(group => group.Count() > 1)
            .Select(group => $"{group.Key}: {string.Join(", ", group)}");
        Assert.Empty(shared);
    }

    [Theory]
    [MemberData(nameof(Locales))]
    public void EveryCode_HasAMessage(string locale)
    {
        var messages = Messages(locale);

        var missing = _codes.Value
            .Where(code => !messages.TryGetValue(MessageKey(code), out var message) || string.IsNullOrWhiteSpace(message))
            .Select(code => $"{MessageKey(code)} ({code})")
            .ToList();

        Assert.True(
            missing.Count == 0,
            $"web/messages/{locale}.json has no message for these codes. Add each to fr.json, ht.json and en.json, " +
            "and its line to web/src/api/server-error-messages.ts:" + Environment.NewLine + string.Join(Environment.NewLine, missing));
    }

    [Theory]
    [MemberData(nameof(Locales))]
    public void EveryErrorMessage_HasACode(string locale)
    {
        var keys = _codes.Value.Concat(_clientCodes).Select(MessageKey).Append(UnknownKey).ToHashSet();

        var orphans = Messages(locale).Keys.Where(key => key.StartsWith("err_", StringComparison.Ordinal) && !keys.Contains(key));

        Assert.Empty(orphans);
    }

    [Fact]
    public void Errors_AreCreatedOnlyInStaticFields()
    {
        // Anywhere else, an Error's code could escape the scan: a field holds each code, so the scan reads them all.
        Assert.Equal(5, _errorFactories.Count); // Invalid, NotFound, Conflict, Forbidden, Unavailable

        var violations = Calls()
            .Where(call => _errorFactories.Contains(call.Member) && call.MethodName != ".cctor")
            .Select(call => $"{call.Method} calls {call.Member}")
            .ToList();

        Assert.True(
            violations.Count == 0,
            "Create each Error in a static readonly field of the module's <Name>Errors class:" + Environment.NewLine + string.Join(Environment.NewLine, violations));
    }

    [Fact]
    public void ValidationErrors_AreRecordedWithAKnownCode()
    {
        // A constant compiles to the string itself (ldstr) just before the call: anything else is a code the scan can't see.
        var calls = Calls().Where(call => call.Member == ValidationAdd).ToList();
        Assert.NotEmpty(calls);

        var violations = calls
            .Where(call => call.PreviousString is not { } code || !_codes.Value.Contains(code))
            .Select(call => $"{call.Method} records {call.PreviousString ?? "a code that isn't a constant"}")
            .ToList();

        Assert.True(
            violations.Count == 0,
            "Record a validation error with a ValidationCodes constant, or a const string of the module's <Name>Errors class:" +
            Environment.NewLine + string.Join(Environment.NewLine, violations));
    }

    private static string MessageKey(string code) => "err_" + code.Replace('.', '_');

    private static List<string> FindCodes()
    {
        var types = SgcAssemblies.Paths
            .Select(Assembly.LoadFrom)
            .SelectMany(assembly => assembly.GetTypes())
            .ToList();
        const BindingFlags allStatic = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

        var errors = types
            .SelectMany(type => type.GetFields(allStatic))
            .Where(field => field.FieldType == typeof(Error) && field.IsInitOnly)
            .Select(field => ((Error)field.GetValue(null)!).Code);

        // The static classes that hold codes: each module's <Name>Errors, and ValidationCodes.
        var validationCodes = types
            .Where(type => type is { IsAbstract: true, IsSealed: true } &&
                           (type.Name.EndsWith("Errors", StringComparison.Ordinal) || type.Name == "ValidationCodes"))
            .SelectMany(type => type.GetFields(allStatic))
            .Where(field => field is { IsLiteral: true } && field.FieldType == typeof(string))
            .Select(field => (string)field.GetRawConstantValue()!);

        var statusCodes = _frameworkStatuses.Select(ErrorHandlingExtensions.DefaultCode);

        return [.. errors.Concat(validationCodes).Concat(statusCodes).Distinct().Order(StringComparer.Ordinal)];
    }

    private static Dictionary<string, string> Messages(string locale)
    {
        using var file = JsonDocument.Parse(File.ReadAllText(Path.Combine(MessagesDirectory(), $"{locale}.json")));
        return file.RootElement.EnumerateObject()
            .Where(member => member.Name != "$schema")
            .ToDictionary(member => member.Name, member => member.Value.GetString() ?? "");
    }

    // web/messages, found from the test's output folder up to the repository's root.
    private static string MessagesDirectory()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var messages = Path.Combine(directory.FullName, "web", "messages");
            if (Directory.Exists(messages))
            {
                return messages;
            }
        }

        throw new DirectoryNotFoundException($"No web/messages above {AppContext.BaseDirectory}.");
    }

    private static List<Call> Calls() =>
    [
        .. from path in SgcAssemblies.Paths
           from call in CallsIn(path)
           select call,
    ];

    private static List<Call> CallsIn(string assemblyPath)
    {
        using var module = ModuleDefinition.ReadModule(assemblyPath);

        return
        [
            .. from type in module.GetTypes()
               from method in type.Methods
               where method.HasBody
               from instruction in method.Body.Instructions
               let target = instruction.Operand as MethodReference
               where target is not null
               let previous = instruction.Previous
               select new Call(
                   $"{type.FullName}::{method.Name}",
                   method.Name,
                   $"{target.DeclaringType.FullName}::{target.Name}",
                   previous is { OpCode.Code: Code.Ldstr } ? (string)previous.Operand : null),
        ];
    }

    private sealed record Call(string Method, string MethodName, string Member, string? PreviousString);
}
