namespace FinanceFlow.Application;

/// <summary>
/// The outcome of a use case that can fail validation: either a value or a set of validation errors.
/// </summary>
/// <remarks>
/// Errors are keyed by field name with one or more messages each, the same shape the API returns in
/// a validation Problem Details response.
/// </remarks>
public sealed class Result<T>
{
    private static readonly IReadOnlyDictionary<string, string[]> NoErrors = new Dictionary<string, string[]>();

    private Result(T? value, IReadOnlyDictionary<string, string[]> errors)
    {
        Value = value;
        Errors = errors;
    }

    public T? Value { get; }

    public IReadOnlyDictionary<string, string[]> Errors { get; }

    public bool IsValid => Errors.Count == 0;

#pragma warning disable CA1000 // Factory methods on the generic type keep call sites simple: Result<T>.Success(value).
    public static Result<T> Success(T value) => new(value, NoErrors);

    public static Result<T> Invalid(IReadOnlyDictionary<string, string[]> errors)
    {
        ArgumentNullException.ThrowIfNull(errors);

        if (errors.Count == 0)
        {
            throw new ArgumentException("An invalid result needs at least one error.", nameof(errors));
        }

        return new Result<T>(default, errors);
    }
#pragma warning restore CA1000
}
