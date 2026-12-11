namespace FinanceFlow.Application.Transactions;

/// <summary>
/// Validated filters for listing transactions. A <see langword="null"/> value means "do not filter on this".
/// </summary>
/// <param name="From">Earliest transaction date, inclusive.</param>
/// <param name="To">Latest transaction date, inclusive.</param>
/// <param name="CategoryId">Only transactions in this category.</param>
/// <param name="Currency">Only transactions in this currency, as an upper-case code (the stored form).</param>
public sealed record TransactionFilter(DateOnly? From, DateOnly? To, Guid? CategoryId, string? Currency)
{
    /// <summary>No filter: every transaction.</summary>
    public static readonly TransactionFilter None = new(null, null, null, null);
}
