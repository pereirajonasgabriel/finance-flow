using FinanceFlow.Application;
using FinanceFlow.Application.Transactions;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace FinanceFlow.Api.Transactions;

/// <summary>
/// HTTP endpoints for transactions. They translate HTTP to use-case calls and back; the rules live in
/// the Application and Domain layers.
/// </summary>
internal static class TransactionEndpoints
{
    public static IEndpointRouteBuilder MapTransactionEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/transactions").WithTags("Transactions");

        group.MapPost("/", CreateAsync)
            .WithName("CreateTransaction")
            .WithSummary("Create a transaction")
            .WithDescription(
                "Validates and stores a new transaction, optionally in an existing category (categoryId). Returns "
                + "201 with the created transaction and a Location header, 400 with a validation Problem Details "
                + "listing every invalid field, or 404 when categoryId does not match a category.")
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapGet("/{id:guid}", GetByIdAsync)
            .WithName("GetTransactionById")
            .WithSummary("Get a transaction by id")
            .WithDescription("Returns the transaction, or 404 with a Problem Details when it does not exist.")
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapGet("/", ListAsync)
            .WithName("ListTransactions")
            .WithSummary("List transactions")
            .WithDescription(
                "Returns one page of transactions, newest transaction date first. "
                + $"page starts at 1 (default 1); pageSize is 1 to {TransactionService.MaxPageSize} "
                + $"(default {TransactionService.DefaultPageSize}). Out-of-range values return 400.");

        return app;
    }

    private static async Task<Results<Created<TransactionResponse>, ValidationProblem, ProblemHttpResult>> CreateAsync(
        [FromBody] CreateTransactionRequest request,
        TransactionService service,
        CancellationToken cancellationToken)
    {
        var result = await service.CreateAsync(request, cancellationToken);

        return result.Status switch
        {
            ResultStatus.Success => TypedResults.Created($"/transactions/{result.Value!.Id}", result.Value),
            ResultStatus.Invalid => result.ToValidationProblem(),
            _ => result.ToProblem(),
        };
    }

    private static async Task<Results<Ok<TransactionResponse>, ProblemHttpResult>> GetByIdAsync(
        Guid id,
        TransactionService service,
        CancellationToken cancellationToken)
    {
        var transaction = await service.GetByIdAsync(id, cancellationToken);

        return transaction is null
            ? TypedResults.Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: "Transaction not found",
                detail: $"No transaction exists with id '{id}'.")
            : TypedResults.Ok(transaction);
    }

    private static async Task<Results<Ok<PagedResponse<TransactionResponse>>, ValidationProblem>> ListAsync(
        int? page,
        int? pageSize,
        TransactionService service,
        CancellationToken cancellationToken)
    {
        var result = await service.ListAsync(page, pageSize, cancellationToken);

        return result.IsSuccess
            ? TypedResults.Ok(result.Value!)
            : result.ToValidationProblem();
    }
}
