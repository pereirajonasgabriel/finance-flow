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
    /// <exception cref="ArgumentException">An argument breaks one of the invariants.</exception>
    public static Transaction Create(
        string description,
        decimal amount,
        string currency,
        DateOnly transactionDate,
        string? category,
        DateTimeOffset createdAt)
    {
        return new Transaction(
            Guid.CreateVersion7(createdAt),
            NormalizeDescription(description),
            ValidateAmount(amount),
            NormalizeCurrency(currency),
            transactionDate,
            NormalizeCategory(category),
            createdAt.ToUniversalTime());
    }

    private static string NormalizeDescription(string description)
    {
        var trimmed = description?.Trim();

        if (string.IsNullOrEmpty(trimmed))
        {
            throw new ArgumentException("Description is required.", nameof(description));
        }

        if (trimmed.Length > DescriptionMaxLength)
        {
            throw new ArgumentException(
                $"Description must be at most {DescriptionMaxLength} characters.", nameof(description));
        }

        return trimmed;
    }

    private static decimal ValidateAmount(decimal amount)
    {
        if (amount <= 0)
        {
            throw new ArgumentException("Amount must be greater than zero.", nameof(amount));
        }

        if (decimal.Round(amount, AmountMaxDecimalPlaces) != amount)
        {
            throw new ArgumentException(
                $"Amount must have at most {AmountMaxDecimalPlaces} decimal places.", nameof(amount));
        }

        return amount;
    }

    private static string NormalizeCurrency(string currency)
    {
        var code = currency?.Trim().ToUpperInvariant();

        if (code is null || code.Length != CurrencyCodeLength || !code.All(char.IsAsciiLetterUpper))
        {
            throw new ArgumentException(
                "Currency must be a three-letter ISO 4217 code, such as \"BRL\" or \"USD\".", nameof(currency));
        }

        return code;
    }

    private static string? NormalizeCategory(string? category)
    {
        var trimmed = category?.Trim();

        if (string.IsNullOrEmpty(trimmed))
        {
            return null;
        }

        if (trimmed.Length > CategoryMaxLength)
        {
            throw new ArgumentException(
                $"Category must be at most {CategoryMaxLength} characters.", nameof(category));
        }

        return trimmed;
    }
}
