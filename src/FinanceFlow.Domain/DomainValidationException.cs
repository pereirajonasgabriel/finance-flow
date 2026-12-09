namespace FinanceFlow.Domain;

/// <summary>
/// Thrown when values break one or more domain invariants.
/// </summary>
/// <remarks>
/// <see cref="Errors"/> holds every violation, keyed by the name of the invalid argument, so callers
/// can report all problems at once. <see cref="ArgumentException.ParamName"/> is the first invalid argument.
/// </remarks>
public sealed class DomainValidationException : ArgumentException
{
    public DomainValidationException(IReadOnlyDictionary<string, string> errors)
        : base(BuildMessage(errors), errors?.Keys.FirstOrDefault())
    {
        Errors = errors!;
    }

    public DomainValidationException()
        : this(new Dictionary<string, string>())
    {
    }

    public DomainValidationException(string message)
        : base(message)
    {
        Errors = new Dictionary<string, string>();
    }

    public DomainValidationException(string message, Exception innerException)
        : base(message, innerException)
    {
        Errors = new Dictionary<string, string>();
    }

    /// <summary>The violations, keyed by argument name, with a human-readable message each.</summary>
    public IReadOnlyDictionary<string, string> Errors { get; }

    private static string BuildMessage(IReadOnlyDictionary<string, string> errors)
    {
        ArgumentNullException.ThrowIfNull(errors);

        return errors.Count == 0
            ? "One or more domain invariants were violated."
            : string.Join(" ", errors.Values);
    }
}
