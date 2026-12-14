using System.ComponentModel;
using FinanceFlow.Domain.Transactions;

namespace FinanceFlow.Application.Transactions;

/// <summary>
/// Body of a request to create a transaction (POST) or replace one (PUT): both send every editable field.
/// </summary>
/// <remarks>
/// Every property is nullable so that a missing field can be reported as a validation error
/// instead of silently becoming a default value such as 0 or 0001-01-01.
/// </remarks>
public sealed record TransactionRequest(
    [property: Description("What the transaction was for. Required, at most 200 characters.")]
    string? Description,
    [property: Description("The value. Required, greater than zero, at most 2 decimal places.")]
    decimal? Amount,
    [property: Description("Three-letter ISO 4217 currency code, such as \"BRL\". Required; stored in upper case.")]
    string? Currency,
    [property: Description("The day the transaction happened (yyyy-MM-dd). Required.")]
    DateOnly? TransactionDate,
    [property: Description("Optional id of an existing category (see /categories). Omit or send null for no category. An unknown id returns 404.")]
    Guid? CategoryId);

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
    [property: Description("Id of the transaction's category; null when it has none.")]
    Guid? CategoryId,
    [property: Description("Current name of the transaction's category; null when it has none.")]
    string? CategoryName,
    [property: Description("When the transaction was recorded, in UTC.")]
    DateTimeOffset CreatedAt)
{
    public static TransactionResponse FromDomain(Transaction transaction)
    {
        ArgumentNullException.ThrowIfNull(transaction);

        if (transaction.CategoryId is not null && transaction.Category is null)
        {
            throw new InvalidOperationException(
                $"Transaction '{transaction.Id}' has a category, but it was not loaded. Include it in the query.");
        }

        return new TransactionResponse(
            transaction.Id,
            transaction.Description,
            transaction.Amount,
            transaction.Currency,
            transaction.TransactionDate,
            transaction.CategoryId,
            transaction.Category?.Name,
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

/// <summary>
/// Query string of <c>GET /transactions</c>: paging plus optional filters, which can be combined.
/// </summary>
/// <remarks>
/// The filters arrive as text and are validated by <see cref="TransactionService.ListAsync"/>, so a malformed
/// value gets a clear message in the same Problem Details as the other errors. An empty value means "no filter".
/// </remarks>
public sealed record TransactionListRequest(
    int? Page = null,
    int? PageSize = null,
    string? From = null,
    string? To = null,
    string? CategoryId = null,
    string? Currency = null);
