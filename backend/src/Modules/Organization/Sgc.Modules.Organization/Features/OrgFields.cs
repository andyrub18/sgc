using Sgc.Modules.Organization.Domain;
using Sgc.Shared.Infrastructure.Validation;

namespace Sgc.Modules.Organization.Features;

/// <summary>The request checks of codes and one-line texts that units and positions share. <see cref="OrgTextRules"/> holds the same rules.</summary>
internal static class OrgFields
{
    /// <summary>A required code: 1 to 32 letters, digits, <c>-</c> or <c>_</c>, not trimmed (the files name units and positions by it, B7).</summary>
    public static ValidationErrors ValidateCode(this ValidationErrors errors, string field, string? code)
    {
        errors.Required(field, code).Length(field, code, 1, OrgTextRules.CodeMaxLength);
        if (code is not null && !OrgTextRules.IsValidCode(code))
        {
            errors.Add(field, ValidationCodes.Format);
        }

        return errors;
    }

    /// <summary>
    /// A required line of text, checked trimmed as the domain checks and stores it: " A " passes, a line break inside doesn't.
    /// A field keeps its first error.
    /// </summary>
    public static ValidationErrors ValidateLine(this ValidationErrors errors, string field, string? text, int maxLength)
    {
        var trimmed = text?.Trim();
        errors.Required(field, text).Length(field, trimmed, 1, maxLength);
        if (trimmed is not null && OrgTextRules.HasControlCharacter(trimmed))
        {
            errors.Add(field, ValidationCodes.Format);
        }

        return errors;
    }
}
