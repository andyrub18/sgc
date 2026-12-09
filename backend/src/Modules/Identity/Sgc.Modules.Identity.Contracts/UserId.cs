using System.Diagnostics.CodeAnalysis;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Identity.Contracts;

/// <summary>Identifies a user in SGC: a person with a login in one tenant (docs/vision.md). Signed-in requests carry it as <c>sgc:user_id</c>.</summary>
public readonly record struct UserId(Guid Value) : IStronglyTypedId<UserId>
{
    /// <summary>The wrapped value, never <see cref="Guid.Empty"/>.</summary>
    public Guid Value { get; } = Value == Guid.Empty ? throw new ArgumentOutOfRangeException(nameof(Value), "A user id can't be empty.") : Value;

    /// <inheritdoc />
    public static UserId New() => new(Guid.CreateVersion7());

    /// <inheritdoc />
    public static UserId From(Guid value) => new(value);

    /// <inheritdoc />
    public static UserId Parse(string s, IFormatProvider? provider) => StronglyTypedId.Parse<UserId>(s);

    /// <inheritdoc />
    public static bool TryParse([NotNullWhen(true)] string? s, IFormatProvider? provider, out UserId result) =>
        StronglyTypedId.TryParse(s, out result);

    /// <inheritdoc />
    public override string ToString() => Value.ToString();
}
