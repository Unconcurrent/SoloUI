using System.Diagnostics.CodeAnalysis;

namespace SoloUI;

/// <summary>
/// The outcome of an operation that can fail in an expected way and produces a value when it succeeds,
/// such as reading the clipboard or choosing a file.
/// </summary>
/// <typeparam name="T">The type of the value produced on success.</typeparam>
/// <typeparam name="TError">
/// The exception type describing a failure. The exception object is returned, never thrown, and callers
/// match it by type, for example <see cref="OperationCanceledException"/> for a cancelled dialog.
/// </typeparam>
/// <remarks>
/// A <c>default</c> instance holds neither a value nor an error. It reports <see cref="IsSuccess"/> as
/// <see langword="false"/>, and reading <see cref="Value"/> or <see cref="Error"/> from it throws
/// <see cref="InvalidOperationException"/>, because it can only come from a programming error.
/// </remarks>
public readonly struct Result<T, TError> : IEquatable<Result<T, TError>>
    where TError : Exception
{
    // Holds the default value of T while the result is a failure.
    [AllowNull]
    private readonly T _value;
    private readonly TError? _error;
    private readonly bool _isSuccess;

    /// <summary>Creates a successful result holding <paramref name="value"/>.</summary>
    /// <param name="value">The value produced by the operation.</param>
    public Result(T value)
    {
        _value = value;
        _error = null;
        _isSuccess = true;
    }

    /// <summary>Creates a failed result carrying <paramref name="error"/>, without throwing it.</summary>
    /// <param name="error">The exception describing the failure.</param>
    /// <exception cref="ArgumentNullException"><paramref name="error"/> is <see langword="null"/>.</exception>
    public Result(TError error)
    {
        ArgumentNullException.ThrowIfNull(error);
        _value = default;
        _error = error;
        _isSuccess = false;
    }

    /// <summary>Gets whether the operation succeeded and <see cref="Value"/> can be read.</summary>
    [MemberNotNullWhen(false, nameof(Error))]
    public bool IsSuccess => _isSuccess;

    /// <summary>Gets the value produced by a successful operation.</summary>
    /// <exception cref="InvalidOperationException">
    /// The result is a failure, with the failure as the inner exception, or it is a <c>default</c> instance.
    /// </exception>
    public T Value
    {
        get
        {
            if (_isSuccess)
            {
                return _value;
            }

            throw new InvalidOperationException("The operation failed, so the result has no value.", Error);
        }
    }

    /// <summary>Gets the exception describing the failure, or <see langword="null"/> when the operation succeeded.</summary>
    /// <exception cref="InvalidOperationException">The result is a <c>default</c> instance.</exception>
    public TError? Error
    {
        get
        {
            if (!_isSuccess && _error is null)
            {
                throw new InvalidOperationException("A default result holds neither a value nor an error.");
            }

            return _error;
        }
    }

    /// <summary>Gets the value when the operation succeeded.</summary>
    /// <param name="value">The value on success; otherwise the default value of <typeparamref name="T"/>.</param>
    /// <returns><see langword="true"/> when the operation succeeded.</returns>
    public bool TryGetValue([MaybeNullWhen(false)] out T value)
    {
        value = _value;
        return _isSuccess;
    }

    /// <inheritdoc/>
    public bool Equals(Result<T, TError> other) =>
        _isSuccess == other._isSuccess
        && ReferenceEquals(_error, other._error)
        && EqualityComparer<T>.Default.Equals(_value, other._value);

    /// <inheritdoc/>
    public override bool Equals(object? obj) => obj is Result<T, TError> other && Equals(other);

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(_isSuccess, _error, _value);

    /// <summary>Returns whether two results hold the same outcome: equal values, or the same error object.</summary>
    /// <param name="left">The first result.</param>
    /// <param name="right">The second result.</param>
    /// <returns><see langword="true"/> when the results are equal.</returns>
    public static bool operator ==(Result<T, TError> left, Result<T, TError> right) => left.Equals(right);

    /// <summary>Returns whether two results hold different outcomes.</summary>
    /// <param name="left">The first result.</param>
    /// <param name="right">The second result.</param>
    /// <returns><see langword="true"/> when the results differ.</returns>
    public static bool operator !=(Result<T, TError> left, Result<T, TError> right) => !left.Equals(right);
}

/// <summary>
/// The outcome of an operation that can fail in an expected way and produces no value,
/// such as writing to the clipboard.
/// </summary>
/// <typeparam name="TError">
/// The exception type describing a failure. The exception object is returned, never thrown, and callers
/// match it by type.
/// </typeparam>
/// <remarks>A <c>default</c> instance, the same as <c>new Result&lt;TError&gt;()</c>, is a success.</remarks>
public readonly struct Result<TError> : IEquatable<Result<TError>>
    where TError : Exception
{
    private readonly TError? _error;

    /// <summary>Creates a failed result carrying <paramref name="error"/>, without throwing it.</summary>
    /// <param name="error">The exception describing the failure.</param>
    /// <exception cref="ArgumentNullException"><paramref name="error"/> is <see langword="null"/>.</exception>
    public Result(TError error)
    {
        ArgumentNullException.ThrowIfNull(error);
        _error = error;
    }

    /// <summary>Gets whether the operation succeeded.</summary>
    [MemberNotNullWhen(false, nameof(Error))]
    public bool IsSuccess => _error is null;

    /// <summary>Gets the exception describing the failure, or <see langword="null"/> when the operation succeeded.</summary>
    public TError? Error => _error;

    /// <inheritdoc/>
    public bool Equals(Result<TError> other) => ReferenceEquals(_error, other._error);

    /// <inheritdoc/>
    public override bool Equals(object? obj) => obj is Result<TError> other && Equals(other);

    /// <inheritdoc/>
    public override int GetHashCode() => _error is null ? 0 : _error.GetHashCode();

    /// <summary>Returns whether two results hold the same outcome: both successes, or the same error object.</summary>
    /// <param name="left">The first result.</param>
    /// <param name="right">The second result.</param>
    /// <returns><see langword="true"/> when the results are equal.</returns>
    public static bool operator ==(Result<TError> left, Result<TError> right) => left.Equals(right);

    /// <summary>Returns whether two results hold different outcomes.</summary>
    /// <param name="left">The first result.</param>
    /// <param name="right">The second result.</param>
    /// <returns><see langword="true"/> when the results differ.</returns>
    public static bool operator !=(Result<TError> left, Result<TError> right) => !left.Equals(right);
}
