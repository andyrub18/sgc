namespace Sgc.Shared.Kernel;

/// <summary>
/// An identifier that wraps a <see cref="Guid"/> with its own type, so the ids of different aggregates can't be mixed up.
/// Declare one as a positional <c>readonly record struct</c> with <c>New()</c>, <c>From(Guid)</c>, <c>ToString()</c>,
/// <c>Parse</c> and <c>TryParse</c> (through <see cref="StronglyTypedId"/>), and a constructor that rejects <see cref="Guid.Empty"/>, like <see cref="TenantId"/>.
/// </summary>
/// <remarks>
/// EF Core stores it as its <see cref="Guid"/> value through one convention (<c>AddStronglyTypedIds</c>).
/// In raw SQL, pass <see cref="Value"/>: EF Core has no mapping for the id type itself in SQL parameters.
/// The API binds it from routes and query strings through <see cref="IParsable{TSelf}"/>, and writes it in JSON and OpenAPI as a plain UUID string (C6).
/// </remarks>
/// <typeparam name="TSelf">The id type itself.</typeparam>
public interface IStronglyTypedId<TSelf> : IParsable<TSelf>
    where TSelf : struct, IStronglyTypedId<TSelf>
{
    /// <summary>The wrapped value.</summary>
    Guid Value { get; }

    /// <summary>Creates a new, time-ordered id (UUID version 7).</summary>
    static abstract TSelf New();

    /// <summary>Wraps an existing value, such as one read from the database.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="value"/> is <see cref="Guid.Empty"/>.</exception>
    static abstract TSelf From(Guid value);
}
