namespace Sgc.Shared.Kernel;

/// <summary>
/// The languages of SGC (docs/vision.md): French, the default, Haitian Creole and English, as their ISO 639-1 codes.
/// A tenant enables some of them, and a user picks one.
/// </summary>
public static class Locales
{
    public const string French = "fr";

    public const string HaitianCreole = "ht";

    public const string English = "en";

    /// <summary>Every language SGC has, in the order the UI lists them.</summary>
    public static IReadOnlyList<string> Supported { get; } = [French, HaitianCreole, English];
}
