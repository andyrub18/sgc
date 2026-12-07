using System.Diagnostics.CodeAnalysis;

namespace Sgc.Shared.Kernel;

/// <summary>The outcome of an operation that can fail in an expected way: success, or an <see cref="Kernel.Error"/>.</summary>
/// <remarks>Exceptions stay for bugs and infrastructure faults.</remarks>
public sealed class Result
{
    private static readonly Result _success = new(null);

    private Result(Error? error) => Error = error;

    /// <summary>The failure, or <see langword="null"/> on success.</summary>
    public Error? Error { get; }

    /// <summary>Whether the operation succeeded.</summary>
    [MemberNotNullWhen(false, nameof(Error))]
    public bool IsSuccess => Error is null;

    /// <summary>Whether the operation failed; <see cref="Error"/> then says why.</summary>
    [MemberNotNullWhen(true, nameof(Error))]
    public bool IsFailure => Error is not null;

    /// <summary>A successful outcome.</summary>
    public static Result Success() => _success;

    /// <summary>A failed outcome.</summary>
    public static Result Failure(Error error) => new(error ?? throw new ArgumentNullException(nameof(error)));

    /// <summary>A successful outcome with a value.</summary>
    public static Result<TValue> Success<TValue>(TValue value) => new(value);

    /// <summary>A failed outcome of an operation that would have returned a <typeparamref name="TValue"/>.</summary>
    public static Result<TValue> Failure<TValue>(Error error) => new(error);

    /// <summary>Lets an operation <c>return error;</c>.</summary>
    public static implicit operator Result(Error error) => Failure(error);
}

/// <summary>The outcome of an operation that returns a <typeparamref name="TValue"/> or fails in an expected way.</summary>
/// <remarks>
/// C# has no implicit conversion from an interface type, so <c>return value;</c> doesn't compile when <typeparamref name="TValue"/>
/// is an interface such as <c>IReadOnlyList&lt;T&gt;</c>. Write <c>return Result.Success(value);</c> there.
/// </remarks>
/// <typeparam name="TValue">The type of the value on success.</typeparam>
public sealed class Result<TValue>
{
    private readonly TValue _value;

    internal Result(TValue value) => _value = value;

    internal Result(Error error)
    {
        Error = error ?? throw new ArgumentNullException(nameof(error));
        _value = default!;
    }

    /// <summary>The failure, or <see langword="null"/> on success.</summary>
    public Error? Error { get; }

    /// <summary>Whether the operation succeeded; <see cref="Value"/> then holds its value.</summary>
    [MemberNotNullWhen(false, nameof(Error))]
    public bool IsSuccess => Error is null;

    /// <summary>Whether the operation failed; <see cref="Error"/> then says why.</summary>
    [MemberNotNullWhen(true, nameof(Error))]
    public bool IsFailure => Error is not null;

    /// <summary>The value of a successful outcome.</summary>
    /// <exception cref="InvalidOperationException">The outcome is a failure.</exception>
    public TValue Value => IsSuccess
        ? _value
        : throw new InvalidOperationException($"The operation failed with '{Error.Code}', so there is no value. Check IsSuccess first.");

    /// <summary>Lets an operation <c>return value;</c>.</summary>
    public static implicit operator Result<TValue>(TValue value) => new(value);

    /// <summary>Lets an operation <c>return error;</c>.</summary>
    public static implicit operator Result<TValue>(Error error) => new(error);
}
