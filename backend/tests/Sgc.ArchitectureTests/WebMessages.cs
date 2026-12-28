using System.Text.Json;

namespace Sgc.ArchitectureTests;

/// <summary>The web app's messages, <c>web/messages/{fr,ht,en}.json</c>, for the tests that check them against the backend.</summary>
internal static class WebMessages
{
    /// <summary>A language's messages, by key.</summary>
    public static Dictionary<string, string> Of(string locale)
    {
        using var file = JsonDocument.Parse(File.ReadAllText(Path.Combine(FindDirectory(), $"{locale}.json")));
        return file.RootElement.EnumerateObject()
            .Where(member => member.Name != "$schema")
            .ToDictionary(member => member.Name, member => member.Value.GetString() ?? "");
    }

    // Found from the test's output folder up to the repository's root.
    private static string FindDirectory()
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
}
