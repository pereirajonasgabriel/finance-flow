namespace FinanceFlow.Application;

/// <summary>
/// How a use case ended. The API maps each status to an HTTP status code.
/// </summary>
public enum ResultStatus
{
    /// <summary>The use case succeeded (2xx).</summary>
    Success,

    /// <summary>The input breaks a validation rule (400).</summary>
    Invalid,

    /// <summary>A resource the use case needs does not exist (404).</summary>
    NotFound,

    /// <summary>The request conflicts with the current state, such as a duplicate name (409).</summary>
    Conflict,
}

/// <summary>
/// The outcome of a use case: a value, or the reason it failed.
/// </summary>
/// <remarks>
/// Expected failures (bad input, missing resource, conflict) are returned instead of thrown, so callers
/// handle them explicitly. Validation errors are keyed by field name with one or more messages each, the
/// same shape the API returns in a validation Problem Details response.
/// </remarks>
public sealed class Result<T>
{
    private static readonly IReadOnlyDictionary<string, string[]> NoErrors = new Dictionary<string, string[]>();

    private Result(ResultStatus status, T? value, IReadOnlyDictionary<string, string[]> errors, string? title, string? detail)
    {
        Status = status;
        Value = value;
        Errors = errors;
        Title = title;
        Detail = detail;
    }

    public ResultStatus Status { get; }

    public T? Value { get; }

    /// <summary>Validation errors by field; empty unless <see cref="Status"/> is <see cref="ResultStatus.Invalid"/>.</summary>
    public IReadOnlyDictionary<string, string[]> Errors { get; }

    /// <summary>Short summary of a not-found or conflict failure.</summary>
    public string? Title { get; }

    /// <summary>Explanation of the failure as a whole (not-found, conflict, or optionally invalid).</summary>
    public string? Detail { get; }

    public bool IsSuccess => Status == ResultStatus.Success;

#pragma warning disable CA1000 // Factory methods on the generic type keep call sites simple: Result<T>.Success(value).
    public static Result<T> Success(T value) => new(ResultStatus.Success, value, NoErrors, null, null);

    /// <param name="errors">Messages by field; at least one.</param>
    /// <param name="detail">Optional explanation of the failure as a whole.</param>
    public static Result<T> Invalid(IReadOnlyDictionary<string, string[]> errors, string? detail = null)
    {
        ArgumentNullException.ThrowIfNull(errors);

        if (errors.Count == 0)
        {
            throw new ArgumentException("An invalid result needs at least one error.", nameof(errors));
        }

        return new Result<T>(ResultStatus.Invalid, default, errors, null, detail);
    }

    public static Result<T> NotFound(string title, string detail) =>
        new(ResultStatus.NotFound, default, NoErrors, title, detail);

    public static Result<T> Conflict(string title, string detail) =>
        new(ResultStatus.Conflict, default, NoErrors, title, detail);
#pragma warning restore CA1000
}
