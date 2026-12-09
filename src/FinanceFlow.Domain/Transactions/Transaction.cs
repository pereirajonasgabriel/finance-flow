namespace FinanceFlow.Domain.Transactions;

/// <summary>
/// A single financial transaction, such as a purchase or a payment received.
/// </summary>
/// <remarks>
/// Instances can only be created through <see cref="Create"/>, which enforces the invariants,
/// so a <see cref="Transaction"/> is always valid once it exists.
/// </remarks>
public sealed class Transaction
{
    /// <summary>Maximum length of <see cref="Description"/>.</summary>
    public const int DescriptionMaxLength = 200;

    /// <summary>Maximum length of <see cref="Category"/>.</summary>
    public const int CategoryMaxLength = 100;

    /// <summary>Length of an ISO 4217 currency code, such as "BRL" or "USD".</summary>
    public const int CurrencyCodeLength = 3;

    /// <summary>Maximum number of decimal places allowed in <see cref="Amount"/>.</summary>
    public const int AmountMaxDecimalPlaces = 2;

    private Transaction(
        Guid id,
        string description,
        decimal amount,
        string currency,
        DateOnly transactionDate,
        string? category,
        DateTimeOffset createdAt)
    {
        Id = id;
        Description = description;
        Amount = amount;
        Currency = currency;
        TransactionDate = transactionDate;
        Category = category;
        CreatedAt = createdAt;
    }

    public Guid Id { get; private set; }

    public string Description { get; private set; }

    /// <summary>The transaction value. Always greater than zero.</summary>
    public decimal Amount { get; private set; }

    /// <summary>Upper-case ISO 4217 currency code, such as "BRL".</summary>
    public string Currency { get; private set; }

    /// <summary>The day the transaction happened.</summary>
    public DateOnly TransactionDate { get; private set; }

    /// <summary>Optional free-text category, such as "Groceries".</summary>
    public string? Category { get; private set; }

    /// <summary>When the transaction was recorded, in UTC.</summary>
    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>
    /// Creates a new transaction after validating its invariants.
    /// </summary>
    /// <param name="description">Required; surrounding whitespace is removed.</param>
    /// <param name="amount">Must be greater than zero, with at most two decimal places.</param>
    /// <param name="currency">A three-letter currency code; it is stored in upper case.</param>
    /// <param name="transactionDate">The day the transaction happened.</param>
    /// <param name="category">Optional; blank values are stored as <see langword="null"/>.</param>
    /// <param name="createdAt">When the transaction is being recorded; stored in UTC.</param>
    /// <exception cref="DomainValidationException">One or more arguments break the invariants.</exception>
    public static Transaction Create(
        string description,
        decimal amount,
        string currency,
        DateOnly transactionDate,
        string? category,
        DateTimeOffset createdAt)
    {
        var errors = Validate(description, amount, currency, category);

        if (errors.Count > 0)
        {
            throw new DomainValidationException(errors);
        }

        return new Transaction(
            Guid.CreateVersion7(createdAt),
            description.Trim(),
            amount,
            NormalizeCurrency(currency),
            transactionDate,
            NormalizeCategory(category),
            createdAt.ToUniversalTime());
    }

    /// <summary>
    /// Checks the values against the invariants without creating a transaction.
    /// </summary>
    /// <returns>
    /// Every violation, keyed by argument name (<c>description</c>, <c>amount</c>, <c>currency</c>,
    /// <c>category</c>); empty when the values are valid.
    /// </returns>
    public static IReadOnlyDictionary<string, string> Validate(
        string? description,
        decimal amount,
        string? currency,
        string? category)
    {
        var errors = new Dictionary<string, string>();

        var trimmedDescription = description?.Trim();
        if (string.IsNullOrEmpty(trimmedDescription))
        {
            errors[nameof(description)] = "Description is required.";
        }
        else if (trimmedDescription.Length > DescriptionMaxLength)
        {
            errors[nameof(description)] = $"Description must be at most {DescriptionMaxLength} characters.";
        }

        if (amount <= 0)
        {
            errors[nameof(amount)] = "Amount must be greater than zero.";
        }
        else if (decimal.Round(amount, AmountMaxDecimalPlaces) != amount)
        {
            errors[nameof(amount)] = $"Amount must have at most {AmountMaxDecimalPlaces} decimal places.";
        }

        var code = NormalizeCurrency(currency);
        if (code.Length != CurrencyCodeLength || !code.All(char.IsAsciiLetterUpper))
        {
            errors[nameof(currency)] = "Currency must be a three-letter ISO 4217 code, such as \"BRL\" or \"USD\".";
        }

        if (NormalizeCategory(category)?.Length > CategoryMaxLength)
        {
            errors[nameof(category)] = $"Category must be at most {CategoryMaxLength} characters.";
        }

        return errors;
    }

    private static string NormalizeCurrency(string? currency) =>
        currency?.Trim().ToUpperInvariant() ?? string.Empty;

    private static string? NormalizeCategory(string? category)
    {
        var trimmed = category?.Trim();

        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }
}
