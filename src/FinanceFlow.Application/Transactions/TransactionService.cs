using FinanceFlow.Application.Categories;
using FinanceFlow.Domain.Transactions;

namespace FinanceFlow.Application.Transactions;

/// <summary>
/// Use cases for transactions: create, get by id and list.
/// </summary>
/// <remarks>
/// Business rules live in <see cref="Transaction"/>. This service checks that the request is complete,
/// turns domain violations into validation errors, and maps entities to response DTOs.
/// </remarks>
public sealed class TransactionService(
    ITransactionRepository repository,
    ICategoryRepository categoryRepository,
    TimeProvider timeProvider)
{
    /// <summary>Page size used when the caller does not choose one.</summary>
    public const int DefaultPageSize = 20;

    /// <summary>Largest page size a caller may request.</summary>
    public const int MaxPageSize = 100;

    public async Task<Result<TransactionResponse>> CreateAsync(
        CreateTransactionRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var errors = Transaction
            .Validate(request.Description, request.Amount ?? 0, request.Currency)
            .ToDictionary(error => error.Key, error => new[] { error.Value });

        // Missing values get a clearer message than the domain rule they would otherwise break.
        if (request.Amount is null)
        {
            errors["amount"] = ["Amount is required."];
        }

        if (request.Currency is null)
        {
            errors["currency"] = ["Currency is required."];
        }

        if (request.TransactionDate is null)
        {
            errors["transactionDate"] = ["Transaction date is required."];
        }

        if (errors.Count > 0)
        {
            return Result<TransactionResponse>.Invalid(errors);
        }

        var category = request.CategoryId is { } categoryId
            ? await categoryRepository.GetByIdAsync(categoryId, cancellationToken).ConfigureAwait(false)
            : null;

        if (request.CategoryId is { } missingId && category is null)
        {
            return CategoryService.NotFound<TransactionResponse>(missingId);
        }

        var transaction = Transaction.Create(
            request.Description!,
            request.Amount!.Value,
            request.Currency!,
            request.TransactionDate!.Value,
            category,
            timeProvider.GetUtcNow());

        try
        {
            await repository.AddAsync(transaction, cancellationToken).ConfigureAwait(false);
        }
        catch (PersistenceConflictException exception) when (exception.Conflict == PersistenceConflict.CategoryNotFound)
        {
            // The category was deleted between the check above and the insert.
            return CategoryService.NotFound<TransactionResponse>(request.CategoryId!.Value);
        }

        return Result<TransactionResponse>.Success(TransactionResponse.FromDomain(transaction));
    }

    public async Task<TransactionResponse?> GetByIdAsync(Guid id, CancellationToken cancellationToken)
    {
        var transaction = await repository.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);

        return transaction is null ? null : TransactionResponse.FromDomain(transaction);
    }

    /// <param name="page">Page number, starting at 1. Defaults to 1.</param>
    /// <param name="pageSize">Items per page, from 1 to <see cref="MaxPageSize"/>. Defaults to <see cref="DefaultPageSize"/>.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    public async Task<Result<PagedResponse<TransactionResponse>>> ListAsync(
        int? page,
        int? pageSize,
        CancellationToken cancellationToken)
    {
        var pageNumber = page ?? 1;
        var size = pageSize ?? DefaultPageSize;
        var errors = new Dictionary<string, string[]>();

        if (pageNumber < 1)
        {
            errors["page"] = ["Page must be 1 or greater."];
        }

        if (size is < 1 or > MaxPageSize)
        {
            errors["pageSize"] = [$"Page size must be between 1 and {MaxPageSize}."];
        }

        if (errors.Count > 0)
        {
            return Result<PagedResponse<TransactionResponse>>.Invalid(errors);
        }

        var (items, totalCount) = await repository
            .ListAsync(CalculateSkip(pageNumber, size), size, cancellationToken)
            .ConfigureAwait(false);

        var totalPages = (int)Math.Ceiling(totalCount / (double)size);

        return Result<PagedResponse<TransactionResponse>>.Success(new PagedResponse<TransactionResponse>(
            [.. items.Select(TransactionResponse.FromDomain)],
            pageNumber,
            size,
            totalCount,
            totalPages));
    }

    /// <summary>
    /// Number of items before the requested page, computed without overflow.
    /// </summary>
    /// <remarks>
    /// <c>(page - 1) * pageSize</c> can exceed <see cref="int.MaxValue"/> for large page numbers. The product
    /// is computed as a <see langword="long"/> and capped at <see cref="int.MaxValue"/>: the total count is an
    /// <see langword="int"/>, so a capped offset is already past the last item and the page is simply empty.
    /// </remarks>
    internal static int CalculateSkip(int page, int pageSize)
    {
        var skip = (long)(page - 1) * pageSize;

        return (int)Math.Min(skip, int.MaxValue);
    }
}
