using System.ComponentModel;
using FinanceFlow.Application;
using FinanceFlow.Application.Transactions;
using FinanceFlow.Application.Transactions.Import;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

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
                + $"(default {TransactionService.DefaultPageSize}). Optional filters, combined with AND: from and to "
                + "(inclusive dates, yyyy-MM-dd, from not after to), categoryId (UUID; an unknown id returns an empty "
                + "page) and currency (three letters, any casing). Filters are applied before paging, so totalCount "
                + "and totalPages count only the matching transactions. Invalid values return 400 with every "
                + "invalid parameter.");

        group.MapPut("/{id:guid}", UpdateAsync)
            .WithName("UpdateTransaction")
            .WithSummary("Replace a transaction")
            .WithDescription(
                "Replaces every editable field of an existing transaction (full replacement: send all fields). "
                + "categoryId assigns or changes the category; null or omitted removes it. Returns 200 with the "
                + "updated transaction, 400 with a validation Problem Details, or 404 when the transaction or the "
                + "given categoryId does not exist. Never creates a transaction.")
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapDelete("/{id:guid}", DeleteAsync)
            .WithName("DeleteTransaction")
            .WithSummary("Delete a transaction")
            .WithDescription(
                "Deletes the transaction. Its category and other transactions are not affected. Returns 204, "
                + "or 404 when the transaction does not exist.")
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("/import/preview", PreviewImportAsync)
            .WithName("PreviewTransactionImport")
            .WithSummary("Preview a CSV import")
            .WithDescription(
                "Parses an uploaded CSV file (multipart/form-data, field \"file\") and validates every row "
                + "without saving anything. The file must be UTF-8, comma-separated, at most 5 MB and 50,000 data "
                + "rows, with a header row naming the columns description, amount, currency and transactionDate in "
                + "any order and casing. Returns 200 with one result per data row (normalized values, or validation "
                + "messages by column), or 400 with a validation Problem Details for file-level problems: no file, "
                + "empty, too large or too many rows, not CSV or UTF-8, missing or repeated columns, or CSV that "
                + "cannot be parsed.")
            // Documents the multipart body for OpenAPI only. (.Accepts would also make routing answer 415 for
            // other content types, instead of the clear 400 the endpoint returns.)
            .AddOpenApiOperationTransformer(DescribeImportUpload);

        group.MapPost("/import", ImportAsync)
            .WithName("ImportTransactions")
            .WithSummary("Import transactions from a CSV file")
            .WithDescription(
                "Validates the uploaded CSV again with exactly the rules of the preview (nothing from a previous "
                + "preview is reused) and, when every row is valid, creates one uncategorized transaction per row in "
                + "a single database transaction. Returns 200 with importedCount. Returns 400 with a validation "
                + "Problem Details, and saves nothing, for the same file-level problems as the preview or when any "
                + "row is invalid; row errors use keys \"row N: column\" (N is the CSV row number, the header being "
                + "row 1), at most 100 rows are listed. NOT idempotent: there is no duplicate detection, so repeated "
                + "rows become separate transactions and uploading the same file again imports it again.")
            .AddOpenApiOperationTransformer(DescribeImportUpload);

        return app;
    }

    private static async Task<Results<Ok<TransactionImportResponse>, ValidationProblem>> ImportAsync(
        HttpRequest request,
        TransactionImportService service,
        CancellationToken cancellationToken)
    {
        var (result, error) = await MultipartFileReader.ReadFileAsync(
            request,
            "file",
            (fileName, content) => service.ImportAsync(fileName, content, cancellationToken),
            cancellationToken);

        if (result is null)
        {
            return TypedResults.ValidationProblem(
                new Dictionary<string, string[]> { [TransactionImportService.FileErrorKey] = [error!] });
        }

        return result.IsSuccess ? TypedResults.Ok(result.Value!) : result.ToValidationProblem();
    }

    private static async Task<Results<Ok<TransactionResponse>, ValidationProblem, ProblemHttpResult>> UpdateAsync(
        Guid id,
        [FromBody] TransactionRequest request,
        TransactionService service,
        CancellationToken cancellationToken)
    {
        var result = await service.UpdateAsync(id, request, cancellationToken);

        return result.Status switch
        {
            ResultStatus.Success => TypedResults.Ok(result.Value!),
            ResultStatus.Invalid => result.ToValidationProblem(),
            _ => result.ToProblem(),
        };
    }

    private static Task DescribeImportUpload(
        OpenApiOperation operation,
        OpenApiOperationTransformerContext context,
        CancellationToken cancellationToken)
    {
        operation.RequestBody = new OpenApiRequestBody
        {
            Required = true,
            Content = new Dictionary<string, OpenApiMediaType>
            {
                ["multipart/form-data"] = new()
                {
                    Schema = new OpenApiSchema
                    {
                        Type = JsonSchemaType.Object,
                        Required = new HashSet<string> { "file" },
                        Properties = new Dictionary<string, IOpenApiSchema>
                        {
                            ["file"] = new OpenApiSchema
                            {
                                Type = JsonSchemaType.String,
                                Format = "binary",
                                Description = "The CSV file: UTF-8, comma-separated, header row with description, amount, "
                                    + "currency and transactionDate; at most 5 MB.",
                            },
                        },
                    },
                },
            },
        };

        return Task.CompletedTask;
    }

    private static async Task<Results<Ok<TransactionImportPreviewResponse>, ValidationProblem>> PreviewImportAsync(
        HttpRequest request,
        TransactionImportService service,
        CancellationToken cancellationToken)
    {
        var (result, error) = await MultipartFileReader.ReadFileAsync(
            request,
            "file",
            (fileName, content) => service.PreviewAsync(fileName, content, cancellationToken),
            cancellationToken);

        if (result is null)
        {
            return TypedResults.ValidationProblem(
                new Dictionary<string, string[]> { [TransactionImportService.FileErrorKey] = [error!] });
        }

        return result.IsSuccess ? TypedResults.Ok(result.Value!) : result.ToValidationProblem();
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> DeleteAsync(
        Guid id,
        TransactionService service,
        CancellationToken cancellationToken)
    {
        var result = await service.DeleteAsync(id, cancellationToken);

        return result.IsSuccess ? TypedResults.NoContent() : result.ToProblem();
    }

    private static async Task<Results<Created<TransactionResponse>, ValidationProblem, ProblemHttpResult>> CreateAsync(
        [FromBody] TransactionRequest request,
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
        [Description("Page number, starting at 1. Default 1.")] int? page,
        [Description("Items per page, 1 to 100. Default 20.")] int? pageSize,
        [Description("Only transactions on or after this date (inclusive), yyyy-MM-dd.")] string? from,
        [Description("Only transactions on or before this date (inclusive), yyyy-MM-dd. Must not be before from.")] string? to,
        [Description("Only transactions in this category (UUID). An unknown id returns an empty page.")] string? categoryId,
        [Description("Only transactions in this currency: three letters, any casing (brl matches BRL).")] string? currency,
        TransactionService service,
        CancellationToken cancellationToken)
    {
        // The filters are bound as text and validated strictly by the service (ISO dates, UUID, currency rule),
        // so a malformed value gets a field-specific message instead of a generic binding error.
        var result = await service.ListAsync(
            new TransactionListRequest(page, pageSize, from, to, categoryId, currency),
            cancellationToken);

        return result.IsSuccess
            ? TypedResults.Ok(result.Value!)
            : result.ToValidationProblem();
    }
}
