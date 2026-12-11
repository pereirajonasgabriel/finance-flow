using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using FinanceFlow.Application.Transactions.Import;
using FinanceFlow.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FinanceFlow.IntegrationTests;

/// <summary>
/// Exercises POST /transactions/import/preview with real multipart uploads and checks that PostgreSQL is untouched.
/// </summary>
[Collection(ApiTestGroup.Name)]
public class TransactionImportPreviewTests(FinanceFlowApiFactory factory)
{
    private const string Url = "/transactions/import/preview";

    private readonly HttpClient _client = factory.CreateClient();

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Preview_WithValidAndInvalidRows_Returns200WithRowResults()
    {
        var csv = "﻿TransactionDate,AMOUNT,Description,currency\n"
            + "2026-12-01,18.50,\"Coffee, \"\"best\"\" shop\",brl\n"
            + "2026-13-01,1.999,,R$\n"
            + "2026-12-02,9.99,Online subscription,usd\n";

        var response = await UploadAsync(csv);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var preview = await response.Content.ReadFromJsonAsync<TransactionImportPreviewResponse>(CancellationToken);
        Assert.NotNull(preview);
        Assert.Equal(3, preview.TotalRows);
        Assert.Equal(2, preview.ValidRows);
        Assert.Equal(1, preview.InvalidRows);
        Assert.Equal([2, 3, 4], preview.Rows.Select(row => row.RowNumber));
        Assert.Equal(new TransactionImportValues("Coffee, \"best\" shop", 18.50m, "BRL", new DateOnly(2026, 12, 1)), preview.Rows[0].Transaction);
        Assert.Equal(new TransactionImportValues("Online subscription", 9.99m, "USD", new DateOnly(2026, 12, 2)), preview.Rows[2].Transaction);
        Assert.False(preview.Rows[1].IsValid);
        Assert.Equal(["amount", "currency", "description", "transactionDate"], preview.Rows[1].Errors.Keys.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Preview_DoesNotWriteToTheDatabase()
    {
        var marker = $"Import preview {Guid.NewGuid():N}";
        var before = await CountRowsAsync();

        var response = await UploadAsync($"description,amount,currency,transactionDate\n{marker},10.00,BRL,2026-12-01\n");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(before, await CountRowsAsync());
        await using var scope = factory.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<FinanceFlowDbContext>();
        Assert.False(await dbContext.Transactions.AnyAsync(transaction => transaction.Description == marker, CancellationToken));
    }

    [Fact]
    public async Task Preview_WithOtherFormFields_FindsTheFileField()
    {
        using var form = new MultipartFormDataContent
        {
            { new StringContent("ignored"), "note" },
            { CsvContent("description,amount,currency,transactionDate\nCoffee,1,BRL,2026-12-01"), "file", "statement.csv" },
        };

        var response = await _client.PostAsync(Url, form, CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Preview_WithoutBody_Returns400()
    {
        var response = await _client.PostAsync(Url, content: null, CancellationToken);

        await AssertFileErrorAsync(response, "Upload the file as multipart/form-data in a field named \"file\".");
    }

    [Fact]
    public async Task Preview_WithJsonBody_Returns400()
    {
        var response = await _client.PostAsJsonAsync(Url, new { file = "a,b" }, CancellationToken);

        await AssertFileErrorAsync(response, "Upload the file as multipart/form-data in a field named \"file\".");
    }

    [Fact]
    public async Task Preview_WithFileInAnotherField_Returns400()
    {
        using var form = new MultipartFormDataContent
        {
            { CsvContent("description,amount,currency,transactionDate\nCoffee,1,BRL,2026-12-01"), "upload", "statement.csv" },
        };

        var response = await _client.PostAsync(Url, form, CancellationToken);

        await AssertFileErrorAsync(response, "Upload the file as multipart/form-data in a field named \"file\".");
    }

    [Fact]
    public async Task Preview_WithTextFieldNamedFile_Returns400()
    {
        using var form = new MultipartFormDataContent { { new StringContent("description,amount"), "file" } };

        var response = await _client.PostAsync(Url, form, CancellationToken);

        await AssertFileErrorAsync(response, "Upload the file as multipart/form-data in a field named \"file\".");
    }

    [Fact]
    public async Task Preview_WithTruncatedMultipartBody_Returns400()
    {
        using var content = new StringContent(
            "--boundary\r\nContent-Disposition: form-data; name=\"file\"; filename=\"a.csv\"\r\n\r\ndescription,amount",
            Encoding.UTF8);
        content.Headers.ContentType = MediaTypeHeaderValue.Parse("multipart/form-data; boundary=boundary");

        var response = await _client.PostAsync(Url, content, CancellationToken);

        await AssertFileErrorAsync(response, "The multipart/form-data request body is malformed.");
    }

    [Fact]
    public async Task Preview_WithEmptyFile_Returns400()
    {
        var response = await UploadAsync(string.Empty);

        await AssertFileErrorAsync(response, "The file is empty. Upload a CSV with a header row and at least one transaction.");
    }

    [Fact]
    public async Task Preview_WithFileOver5MB_Returns400()
    {
        var response = await UploadAsync(new byte[TransactionImportService.MaxFileSizeBytes + 1], "big.csv");

        await AssertFileErrorAsync(response, "The file must be at most 5 MB.");
    }

    [Fact]
    public async Task Preview_WithMoreThan50000Rows_Returns400()
    {
        // About 1 MB: well under the size limit, so only the row limit applies.
        var csv = "description,amount,currency,transactionDate"
            + string.Concat(Enumerable.Repeat("\nA,1,BRL,2026-12-01", TransactionImportService.MaxRows + 1));

        var response = await UploadAsync(csv);

        await AssertFileErrorAsync(
            response,
            "The file has more than 50,000 transactions. Split it into files of at most 50,000 rows each.");
    }

    [Fact]
    public async Task Preview_WithNonCsvFile_Returns400()
    {
        var response = await UploadAsync("description,amount,currency,transactionDate\nCoffee,1,BRL,2026-12-01", "statement.xlsx");

        await AssertFileErrorAsync(response, "Only CSV files are supported: upload a file with the .csv extension.");
    }

    [Fact]
    public async Task Preview_WithMissingColumns_Returns400()
    {
        var response = await UploadAsync("description,value,currency,date\nCoffee,1,BRL,2026-12-01");

        await AssertFileErrorAsync(
            response,
            "The header row is missing the column(s): amount, transactionDate. The first row must name the columns "
            + "description, amount, currency, transactionDate (any order).");
    }

    [Fact]
    public async Task Preview_WithDuplicateColumn_Returns400()
    {
        var response = await UploadAsync("description,amount,currency,transactionDate,Currency\nCoffee,1,BRL,2026-12-01,USD");

        await AssertFileErrorAsync(response, "The column \"currency\" appears more than once in the header row.");
    }

    [Fact]
    public async Task Preview_WithMalformedCsv_Returns400()
    {
        var response = await UploadAsync("description,amount,currency,transactionDate\nThe \"best\" coffee,1,BRL,2026-12-01");

        await AssertFileErrorAsync(
            response,
            "Row 2 is not valid CSV: a quote (\") appears in a value that is not enclosed in quotes. Enclose values "
            + "that contain quotes or commas in double quotes, and write a quote inside them as \"\".");
    }

    [Fact]
    public async Task OpenApiDocument_DescribesTheMultipartUpload()
    {
        var document = await _client.GetStringAsync("/openapi/v1.json", CancellationToken);

        Assert.Contains("\"/transactions/import/preview\"", document, StringComparison.Ordinal);
        Assert.Contains("\"PreviewTransactionImport\"", document, StringComparison.Ordinal);
        Assert.Contains("\"multipart/form-data\"", document, StringComparison.Ordinal);
        Assert.Contains("\"TransactionImportPreviewResponse\"", document, StringComparison.Ordinal);
    }

    private Task<HttpResponseMessage> UploadAsync(string csv, string fileName = "statement.csv") =>
        UploadAsync(Encoding.UTF8.GetBytes(csv), fileName);

    private async Task<HttpResponseMessage> UploadAsync(byte[] csv, string fileName = "statement.csv")
    {
        using var file = new ByteArrayContent(csv);
        file.Headers.ContentType = new MediaTypeHeaderValue("text/csv");
        using var form = new MultipartFormDataContent { { file, "file", fileName } };

        return await _client.PostAsync(Url, form, CancellationToken);
    }

    private static StringContent CsvContent(string csv) => new(csv, Encoding.UTF8, "text/csv");

    private async Task<(int Transactions, int Categories)> CountRowsAsync()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<FinanceFlowDbContext>();
        return (await dbContext.Transactions.CountAsync(CancellationToken), await dbContext.Categories.CountAsync(CancellationToken));
    }

    private static async Task AssertFileErrorAsync(HttpResponseMessage response, string message)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await response.Content.ReadFromJsonAsync<HttpValidationProblemDetails>(CancellationToken);
        Assert.Equal(message, Assert.Single(problem!.Errors[TransactionImportService.FileErrorKey]));
    }
}
