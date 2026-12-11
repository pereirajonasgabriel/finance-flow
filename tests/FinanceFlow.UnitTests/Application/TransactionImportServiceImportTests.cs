using System.Text;
using FinanceFlow.Application;
using FinanceFlow.Application.Transactions.Import;

namespace FinanceFlow.UnitTests.Application;

/// <summary>
/// Tests for <see cref="TransactionImportService.ImportAsync"/>: all-or-nothing validation and saving.
/// The parsing rules themselves are covered by <see cref="TransactionImportServiceTests"/>.
/// </summary>
public class TransactionImportServiceImportTests
{
    private const string Header = "description,amount,currency,transactionDate";

    private static readonly DateTimeOffset Now = new(2026, 12, 11, 9, 30, 0, TimeSpan.Zero);

    private readonly InMemoryTransactionRepository _repository = new();

    private readonly TransactionImportService _service;

    public TransactionImportServiceImportTests()
    {
        _service = new TransactionImportService(_repository, new FixedTimeProvider(Now));
    }

    [Fact]
    public async Task ImportAsync_WithValidFile_SavesEveryRowInOneCall()
    {
        var result = await ImportAsync($"""
            {Header}
            Coffee shop,18.50,BRL,2026-12-01
            Online subscription,9.99,USD,2026-12-02
            """);

        Assert.Equal(ResultStatus.Success, result.Status);
        Assert.Equal(2, result.Value!.ImportedCount);
        Assert.Equal(1, _repository.AddRangeCount);
        Assert.Equal(["Coffee shop", "Online subscription"], _repository.Items.Select(transaction => transaction.Description));
    }

    [Fact]
    public async Task ImportAsync_CreatesNormalizedUncategorizedTransactions()
    {
        await ImportAsync("TRANSACTIONDATE,currency,Amount,DESCRIPTION\n2026-12-01, brl ,18.5,\"  Dinner, \"\"Chez Paul\"\"  \"");

        var transaction = Assert.Single(_repository.Items);
        Assert.Equal("Dinner, \"Chez Paul\"", transaction.Description);
        Assert.Equal(18.5m, transaction.Amount);
        Assert.Equal("BRL", transaction.Currency);
        Assert.Equal(new DateOnly(2026, 12, 1), transaction.TransactionDate);
        Assert.Null(transaction.CategoryId);
        Assert.Null(transaction.Category);
        Assert.Equal(Now, transaction.CreatedAt);
        Assert.NotEqual(Guid.Empty, transaction.Id);
    }

    [Fact]
    public async Task ImportAsync_KeepsDuplicateRowsAsSeparateTransactions()
    {
        var result = await ImportAsync($"{Header}\nCoffee,18.50,BRL,2026-12-01\nCoffee,18.50,BRL,2026-12-01");

        Assert.Equal(2, result.Value!.ImportedCount);
        Assert.Equal(2, _repository.Items.Select(transaction => transaction.Id).Distinct().Count());
    }

    [Fact]
    public async Task ImportAsync_SameFileTwice_ImportsItTwice()
    {
        const string csv = $"{Header}\nCoffee,18.50,BRL,2026-12-01";

        await ImportAsync(csv);
        await ImportAsync(csv);

        Assert.Equal(2, _repository.Items.Count);
    }

    [Fact]
    public async Task ImportAsync_WithAnyInvalidRow_SavesNothingAndListsRowErrors()
    {
        var result = await ImportAsync($"""
            {Header}
            Coffee,18.50,BRL,2026-12-01
            ,-5,R$,2026-12-01
            Rent,1200,BRL,01/12/2026
            Lunch,25,BRL
            Dinner,40,BRL,2026-12-03
            """);

        Assert.Equal(ResultStatus.Invalid, result.Status);
        Assert.Empty(_repository.Items);
        Assert.Equal(0, _repository.AddRangeCount);
        Assert.Equal(
            ["row 3: description", "row 3: amount", "row 3: currency", "row 4: transactionDate", "row 5"],
            result.Errors.Keys);
        Assert.Equal("Amount must be greater than zero.", Assert.Single(result.Errors["row 3: amount"]));
        Assert.Equal(
            "Transaction date \"01/12/2026\" is not a valid date. Use the format yyyy-MM-dd, such as 2026-12-01.",
            Assert.Single(result.Errors["row 4: transactionDate"]));
        Assert.StartsWith("Expected 4 values", Assert.Single(result.Errors["row 5"]), StringComparison.Ordinal);
        Assert.Equal("3 of 5 rows are invalid, so nothing was imported. Fix them and upload the file again.", result.Detail);
    }

    [Fact]
    public async Task ImportAsync_WithManyInvalidRows_ListsOnlyTheFirstHundred()
    {
        var csv = Header + string.Concat(Enumerable.Repeat("\nCoffee,0,BRL,2026-12-01", 150));

        var result = await ImportAsync(csv);

        Assert.Equal(TransactionImportService.MaxReportedInvalidRows, result.Errors.Count);
        Assert.Contains("row 2: amount", result.Errors.Keys);
        Assert.Contains("row 101: amount", result.Errors.Keys);
        Assert.DoesNotContain("row 102: amount", result.Errors.Keys);
        Assert.Equal(
            "150 of 150 rows are invalid, so nothing was imported. Fix them and upload the file again. Only the first "
            + "100 invalid rows are listed; the import preview lists all of them.",
            result.Detail);
        Assert.Empty(_repository.Items);
    }

    [Fact]
    public async Task ImportAsync_WithHeaderOnly_IsRejected()
    {
        var result = await ImportAsync(Header);

        AssertFileError(result, "The file has a header row but no transactions.");
        Assert.Equal(0, _repository.AddRangeCount);
    }

    [Theory]
    [InlineData("", "The file is empty. Upload a CSV with a header row and at least one transaction.")]
    [InlineData("description,amount\nCoffee,1", "The header row is missing the column(s): currency, transactionDate. The first row must name the columns description, amount, currency, transactionDate (any order).")]
    [InlineData("description,amount,currency,transactionDate\nThe \"best\",1,BRL,2026-12-01", "Row 2 is not valid CSV: a quote (\") appears in a value that is not enclosed in quotes. Enclose values that contain quotes or commas in double quotes, and write a quote inside them as \"\".")]
    public async Task ImportAsync_WithFileLevelProblem_UsesThePreviewRules(string csv, string message)
    {
        AssertFileError(await ImportAsync(csv), message);
        Assert.Equal(0, _repository.AddRangeCount);
    }

    [Fact]
    public async Task ImportAsync_WithMoreThanMaxRows_IsRejected()
    {
        var csv = Header + string.Concat(Enumerable.Repeat("\nA,1,BRL,2026-12-01", TransactionImportService.MaxRows + 1));

        AssertFileError(
            await ImportAsync(csv),
            "The file has more than 50,000 transactions. Split it into files of at most 50,000 rows each.");
        Assert.Empty(_repository.Items);
    }

    [Fact]
    public async Task ImportAsync_WithNonCsvFile_IsRejected()
    {
        AssertFileError(
            await ImportAsync($"{Header}\nCoffee,1,BRL,2026-12-01", "statement.txt"),
            "Only CSV files are supported: upload a file with the .csv extension.");
    }

    [Fact]
    public async Task ImportAsync_WhenSavingFails_PropagatesTheError()
    {
        var failure = new InvalidOperationException("Database unavailable.");
        _repository.FailOnNextAddRange = failure;

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => ImportAsync($"{Header}\nCoffee,1,BRL,2026-12-01"));

        Assert.Same(failure, exception);
        Assert.Empty(_repository.Items);
    }

    private async Task<Result<TransactionImportResponse>> ImportAsync(string csv, string fileName = "statement.csv")
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(csv));
        return await _service.ImportAsync(fileName, stream, TestContext.Current.CancellationToken);
    }

    private static void AssertFileError(Result<TransactionImportResponse> result, string message)
    {
        Assert.Equal(ResultStatus.Invalid, result.Status);
        Assert.Equal(message, Assert.Single(Assert.Single(result.Errors, error => error.Key == TransactionImportService.FileErrorKey).Value));
    }
}
