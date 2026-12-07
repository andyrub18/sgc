namespace Sgc.Shared.Infrastructure.Validation;

/// <summary>The codes of request validation. The web app keeps a message for each one, in every language.</summary>
public static class ValidationCodes
{
    /// <summary>The <c>code</c> of the 400 problem; its <c>errors</c> member holds each field's code.</summary>
    public const string Failed = "validation.failed";

    /// <summary>The field is missing, empty or whitespace.</summary>
    public const string Required = "validation.required";

    /// <summary>The text is shorter or longer than allowed.</summary>
    public const string Length = "validation.length";

    /// <summary>The value is outside the allowed range.</summary>
    public const string Range = "validation.range";

    /// <summary>The text doesn't have the expected format.</summary>
    public const string Format = "validation.format";
}
