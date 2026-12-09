using System.ComponentModel;
using FinanceFlow.Domain.Transactions;

namespace FinanceFlow.Application.Transactions;

/// <summary>
/// Body of a request to create a transaction.
/// </summary>
/// <remarks>
/// Every property is nullable so that a missing field can be reported as a validation error
/// instead of silently becoming a default value such as 0 or 0001-01-01.
/// </remarks>
public sealed record CreateTransactionRequest(
    [property: Description("What the transaction was for. Required, at most 200 characters.")]
    string? Description,
    [property: Description("The value. Required, greater than zero, at most 2 decimal places.")]
    decimal? Amount,
    [property: Description("Three-letter ISO 4217 currency code, such as \"BRL\". Required; stored in upper case.")]
    string? Currency,
    [property: Description("The day the transaction happened (yyyy-MM-dd). Required.")]
    DateOnly? TransactionDate,
    [property: Description("Optional category, at most 100 characters.")]
    string? Category);

/// <summary>
/// A transaction as returned by the API.
/// </summary>
public sealed record TransactionResponse(
    [property: Description("Unique identifier.")]
    Guid Id,
    [property: Description("What the transaction was for.")]
    string Description,
    [property: Description("The value, greater than zero.")]
    decimal Amount,
    [property: Description("Upper-case ISO 4217 currency code.")]
    string Currency,
    [property: Description("The day the transaction happened.")]
    DateOnly TransactionDate,
    [property: Description("Optional category; null when not set.")]
    string? Category,
    [property: Description("When the transaction was recorded, in UTC.")]
    DateTimeOffset CreatedAt)
{
    public static TransactionResponse FromDomain(Transaction transaction)
    {
        ArgumentNullException.ThrowIfNull(transaction);

        return new TransactionResponse(
            transaction.Id,
            transaction.Description,
            transaction.Amount,
            transaction.Currency,
            transaction.TransactionDate,
            transaction.Category,
            transaction.CreatedAt);
    }
}

/// <summary>
/// One page of a list.
/// </summary>
public sealed record PagedResponse<T>(
    [property: Description("The items on this page.")]
    IReadOnlyList<T> Items,
    [property: Description("The current page number, starting at 1.")]
    int Page,
    [property: Description("The maximum number of items per page.")]
    int PageSize,
    [property: Description("The total number of items across all pages.")]
    int TotalCount,
    [property: Description("The total number of pages.")]
    int TotalPages);
