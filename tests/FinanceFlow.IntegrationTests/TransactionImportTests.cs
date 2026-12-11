using System.Diagnostics;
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
/// Exercises POST /transactions/import with real multipart uploads and checks the rows in PostgreSQL.
/// Each test marks its rows with a unique description prefix, so counts are not affected by other tests.
/// </summary>
[Collection(ApiTestGroup.Name)]
public class TransactionImportTests(FinanceFlowApiFactory factory)
{
    private const string Url = "/transactions/import";
    private const string Header = "description,amount,currency,transactionDate";

    private readonly HttpClient _client = factory.CreateClient();
    private readonly string _marker = $"Import {Guid.NewGuid():N}";

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Import_WithValidFile_Returns200AndPersistsNormalizedUncategorizedTransactions()
    {
        var csv = "﻿TransactionDate,AMOUNT,Description,currency\n"
            + $"2026-12-01,18.50,\"  {_marker} coffee, \"\"best\"\"  \",brl\n"
            + $"2026-12-02,9.99,{_marker} subscription,usd\n";

        var response = await UploadAsync(csv);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<TransactionImportResponse>(CancellationToken);
        Assert.Equal(2, body!.ImportedCount);

        var stored = await LoadImportedAsync();
        Assert.Equal(2, stored.Count);
        var coffee = Assert.Single(stored, transaction => transaction.Amount == 18.50m);
        Assert.Equal($"{_marker} coffee, \"best\"", coffee.Description);
        Assert.Equal("BRL", coffee.Currency);
        Assert.Equal(new DateOnly(2026, 12, 1), coffee.TransactionDate);
        Assert.All(stored, transaction => Assert.Null(transaction.CategoryId));
    }

    [Fact]
    public async Task Import_ImportedTransactionsAreServedByTheApi()
    {
        await UploadAsync($"{Header}\n{_marker},42.00,BRL,2026-12-03");
        var id = Assert.Single(await LoadImportedAsync()).Id;

        var response = await _client.GetAsync($"/transactions/{id}", CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var content = await response.Content.ReadAsStringAsync(CancellationToken);
        Assert.Contains("\"categoryId\":null", content, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Import_WithAnyInvalidRow_Returns400WithRowErrorsAndPersistsNothing()
    {
        var csv = $"{Header}\n{_marker} ok,10.00,BRL,2026-12-01\n{_marker} bad,-1,BRL,2026-12-01\n{_marker} ok too,5,BRL,2026-31-12";

        var response = await UploadAsync(csv);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await response.Content.ReadFromJsonAsync<HttpValidationProblemDetails>(CancellationToken);
        Assert.Equal(["row 3: amount", "row 4: transactionDate"], problem!.Errors.Keys);
        Assert.Equal("Amount must be greater than zero.", Assert.Single(problem.Errors["row 3: amount"]));
        Assert.Equal("2 of 3 rows are invalid, so nothing was imported. Fix them and upload the file again.", problem.Detail);
        Assert.Empty(await LoadImportedAsync());
    }

    [Fact]
    public async Task Import_WithHeaderOnly_Returns400()
    {
        var response = await UploadAsync(Header);

        await AssertFileErrorAsync(response, "The file has a header row but no transactions.");
    }

    [Fact]
    public async Task Import_WithoutFile_Returns400()
    {
        var response = await _client.PostAsync(Url, content: null, CancellationToken);

        await AssertFileErrorAsync(response, "Upload the file as multipart/form-data in a field named \"file\".");
    }

    [Theory]
    [InlineData("description,amount,currency\nCoffee,1,BRL", "The header row is missing the column(s): transactionDate. The first row must name the columns description, amount, currency, transactionDate (any order).")]
    [InlineData("", "The file is empty. Upload a CSV with a header row and at least one transaction.")]
    public async Task Import_WithFileLevelProblem_Returns400(string csv, string message)
    {
        await AssertFileErrorAsync(await UploadAsync(csv), message);
    }

    [Fact]
    public async Task Import_WithInvalidUtf8_Returns400AndPersistsNothing()
    {
        var bytes = Encoding.ASCII.GetBytes($"{Header}\n{_marker} Caf").Concat(new byte[] { 0xE9 }).Concat(Encoding.ASCII.GetBytes(",1,BRL,2026-12-01")).ToArray();

        await AssertFileErrorAsync(await UploadAsync(bytes), "The file must be UTF-8 encoded text. Save it as \"CSV UTF-8\" and try again.");
        Assert.Empty(await LoadImportedAsync());
    }

    [Fact]
    public async Task Import_WithFileOver5MB_Returns400()
    {
        await AssertFileErrorAsync(
            await UploadAsync(new byte[TransactionImportService.MaxFileSizeBytes + 1]),
            "The file must be at most 5 MB.");
    }

    [Fact]
    public async Task Import_WithMoreThan50000Rows_Returns400AndPersistsNothing()
    {
        var csv = Header + string.Concat(Enumerable.Repeat($"\n{_marker},1,BRL,2026-12-01", TransactionImportService.MaxRows + 1));

        await AssertFileErrorAsync(
            await UploadAsync(csv),
            "The file has more than 50,000 transactions. Split it into files of at most 50,000 rows each.");
        Assert.Empty(await LoadImportedAsync());
    }

    [Fact]
    public async Task Import_WithExactly50000Rows_PersistsThemAll()
    {
        var csv = Header + string.Concat(Enumerable.Range(1, TransactionImportService.MaxRows).Select(i => $"\n{_marker} {i},1.00,BRL,2026-12-01"));
        var stopwatch = Stopwatch.StartNew();

        var response = await UploadAsync(csv);

        stopwatch.Stop();
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(TransactionImportService.MaxRows, (await response.Content.ReadFromJsonAsync<TransactionImportResponse>(CancellationToken))!.ImportedCount);
        Assert.Equal(TransactionImportService.MaxRows, await CountImportedAsync());
        TestContext.Current.SendDiagnosticMessage($"Imported 50,000 rows in {stopwatch.Elapsed.TotalSeconds:F1} s.");
    }

    [Fact]
    public async Task Import_DuplicateRowsAndRepeatedUploads_CreateSeparateTransactions()
    {
        var csv = $"{Header}\n{_marker},18.50,BRL,2026-12-01\n{_marker},18.50,BRL,2026-12-01";

        var first = await UploadAsync(csv);
        var second = await UploadAsync(csv);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal(4, await CountImportedAsync());
    }

    [Fact]
    public async Task Import_WhenTheDatabaseFailsOnTheLastRow_PersistsNothing()
    {
        // A trigger rejects one specific description. With 2,000 rows, EF Core sends several INSERT batches before
        // reaching the failing row, so this proves the whole SaveChanges is rolled back, not only the last batch.
        var failingDescription = $"{_marker} fail";
        var rows = Enumerable.Range(1, 1_999).Select(i => $"{_marker} {i},1.00,BRL,2026-12-01").Append($"{failingDescription},1.00,BRL,2026-12-01");
        await ExecuteSqlAsync($"""
            CREATE FUNCTION reject_import_test_row() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
                IF NEW.description = '{failingDescription}' THEN
                    RAISE EXCEPTION 'Simulated persistence failure';
                END IF;
                RETURN NEW;
            END $$;
            CREATE TRIGGER reject_import_test_row BEFORE INSERT ON transactions
                FOR EACH ROW EXECUTE FUNCTION reject_import_test_row();
            """);

        try
        {
            var response = await UploadAsync($"{Header}\n{string.Join('\n', rows)}");

            Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
            Assert.Equal(0, await CountImportedAsync());
        }
        finally
        {
            await ExecuteSqlAsync("""
                DROP TRIGGER reject_import_test_row ON transactions;
                DROP FUNCTION reject_import_test_row();
                """);
        }
    }

    [Fact]
    public async Task Preview_StillWritesNothing()
    {
        var response = await UploadAsync($"{Header}\n{_marker},10.00,BRL,2026-12-01", url: "/transactions/import/preview");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty(await LoadImportedAsync());
    }

    [Fact]
    public async Task OpenApiDocument_DescribesTheImportEndpoint()
    {
        var document = await _client.GetStringAsync("/openapi/v1.json", CancellationToken);

        Assert.Contains("\"/transactions/import\"", document, StringComparison.Ordinal);
        Assert.Contains("\"ImportTransactions\"", document, StringComparison.Ordinal);
        Assert.Contains("\"TransactionImportResponse\"", document, StringComparison.Ordinal);
        Assert.Contains("NOT idempotent", document, StringComparison.Ordinal);
    }

    private Task<HttpResponseMessage> UploadAsync(string csv, string url = Url) =>
        UploadAsync(Encoding.UTF8.GetBytes(csv), url);

    private async Task<HttpResponseMessage> UploadAsync(byte[] csv, string url = Url)
    {
        using var file = new ByteArrayContent(csv);
        file.Headers.ContentType = new MediaTypeHeaderValue("text/csv");
        using var form = new MultipartFormDataContent { { file, "file", "statement.csv" } };

        return await _client.PostAsync(url, form, CancellationToken);
    }

    /// <summary>Reads this test's rows with a fresh DbContext, bypassing the API.</summary>
    private async Task<List<Domain.Transactions.Transaction>> LoadImportedAsync()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<FinanceFlowDbContext>()
            .Transactions.AsNoTracking()
            .Where(transaction => transaction.Description.StartsWith(_marker))
            .ToListAsync(CancellationToken);
    }

    private async Task<int> CountImportedAsync()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<FinanceFlowDbContext>()
            .Transactions.CountAsync(transaction => transaction.Description.StartsWith(_marker), CancellationToken);
    }

    private async Task ExecuteSqlAsync(string sql)
    {
        await using var scope = factory.Services.CreateAsyncScope();
#pragma warning disable EF1002 // Test-only DDL built from a GUID-based marker, not from user input.
        await scope.ServiceProvider.GetRequiredService<FinanceFlowDbContext>().Database.ExecuteSqlRawAsync(sql, CancellationToken);
#pragma warning restore EF1002
    }

    private static async Task AssertFileErrorAsync(HttpResponseMessage response, string message)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await response.Content.ReadFromJsonAsync<HttpValidationProblemDetails>(CancellationToken);
        Assert.Equal(message, Assert.Single(problem!.Errors[TransactionImportService.FileErrorKey]));
    }
}
