using FinanceFlow.Domain.Categories;

namespace FinanceFlow.Domain.Transactions;

/// <summary>
/// A single financial transaction, such as a purchase or a payment received.
/// </summary>
/// <remarks>
/// Instances can only be created through <see cref="Create"/>, which enforces the invariants,
/// so a <see cref="Transaction"/> is always valid once it exists.
/// A transaction belongs to at most one <see cref="Categories.Category"/>; a category can be shared by
/// many transactions (a one-to-many relationship).
/// </remarks>
public sealed class Transaction
{
    /// <summary>Maximum length of <see cref="Description"/>.</summary>
    public const int DescriptionMaxLength = 200;

    /// <summary>Length of an ISO 4217 currency code, such as "BRL" or "USD".</summary>
    public const int CurrencyCodeLength = 3;

    /// <summary>Maximum number of decimal places allowed in <see cref="Amount"/>.</summary>
    public const int AmountMaxDecimalPlaces = 2;

    /// <summary>The message used when a currency code breaks the format rule.</summary>
    public const string InvalidCurrencyMessage = "Currency must be a three-letter ISO 4217 code, such as \"BRL\" or \"USD\".";

    // Used by EF Core when loading from the database.
    private Transaction()
    {
        Description = string.Empty;
        Currency = string.Empty;
    }

    private Transaction(
        Guid id,
        string description,
        decimal amount,
        string currency,
        DateOnly transactionDate,
        Category? category,
        DateTimeOffset createdAt)
    {
        Id = id;
        Description = description;
        Amount = amount;
        Currency = currency;
        TransactionDate = transactionDate;
        Category = category;
        CategoryId = category?.Id;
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

    /// <summary>Id of the category, or <see langword="null"/> when the transaction has none (the foreign key).</summary>
    public Guid? CategoryId { get; private set; }

    /// <summary>The category, when loaded (the navigation property).</summary>
    public Category? Category { get; private set; }

    /// <summary>When the transaction was recorded, in UTC.</summary>
    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>
    /// Creates a new transaction after validating its invariants.
    /// </summary>
    /// <param name="description">Required; surrounding whitespace is removed.</param>
    /// <param name="amount">Must be greater than zero, with at most two decimal places.</param>
    /// <param name="currency">A three-letter currency code; it is stored in upper case.</param>
    /// <param name="transactionDate">The day the transaction happened.</param>
    /// <param name="category">An existing category, or <see langword="null"/> for none.</param>
    /// <param name="createdAt">When the transaction is being recorded; stored in UTC.</param>
    /// <exception cref="DomainValidationException">One or more arguments break the invariants.</exception>
    public static Transaction Create(
        string description,
        decimal amount,
        string currency,
        DateOnly transactionDate,
        Category? category,
        DateTimeOffset createdAt)
    {
        var errors = Validate(description, amount, currency);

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
            category,
            createdAt.ToUniversalTime());
    }

    /// <summary>
    /// Replaces every editable value, applying the same invariants as <see cref="Create"/>.
    /// </summary>
    /// <remarks>
    /// <see cref="Id"/> and <see cref="CreatedAt"/> never change. Nothing is modified when a value is invalid.
    /// </remarks>
    /// <param name="description">Required; surrounding whitespace is removed.</param>
    /// <param name="amount">Must be greater than zero, with at most two decimal places.</param>
    /// <param name="currency">A three-letter currency code; it is stored in upper case.</param>
    /// <param name="transactionDate">The day the transaction happened.</param>
    /// <param name="category">An existing category, or <see langword="null"/> to remove the category.</param>
    /// <exception cref="DomainValidationException">One or more arguments break the invariants.</exception>
    public void Update(
        string description,
        decimal amount,
        string currency,
        DateOnly transactionDate,
        Category? category)
    {
        var errors = Validate(description, amount, currency);

        if (errors.Count > 0)
        {
            throw new DomainValidationException(errors);
        }

        Description = description.Trim();
        Amount = amount;
        Currency = NormalizeCurrency(currency);
        TransactionDate = transactionDate;
        Category = category;
        CategoryId = category?.Id;
    }

    /// <summary>
    /// Checks the values against the invariants without creating a transaction.
    /// </summary>
    /// <returns>
    /// Every violation, keyed by argument name (<c>description</c>, <c>amount</c>, <c>currency</c>);
    /// empty when the values are valid.
    /// </returns>
    public static IReadOnlyDictionary<string, string> Validate(
        string? description,
        decimal amount,
        string? currency)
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

        if (!TryNormalizeCurrency(currency, out _))
        {
            errors[nameof(currency)] = InvalidCurrencyMessage;
        }

        return errors;
    }

    /// <summary>
    /// Applies the currency rule: three ASCII letters, surrounding spaces ignored, any letter casing.
    /// </summary>
    /// <param name="currency">The code as typed, such as " brl ".</param>
    /// <param name="code">The upper-case code, such as "BRL", when valid; otherwise empty.</param>
    /// <returns><see langword="true"/> when the code follows the rule.</returns>
    public static bool TryNormalizeCurrency(string? currency, out string code)
    {
        var normalized = NormalizeCurrency(currency);
        var isValid = normalized.Length == CurrencyCodeLength && normalized.All(char.IsAsciiLetterUpper);

        code = isValid ? normalized : string.Empty;
        return isValid;
    }

    private static string NormalizeCurrency(string? currency) =>
        currency?.Trim().ToUpperInvariant() ?? string.Empty;
}
