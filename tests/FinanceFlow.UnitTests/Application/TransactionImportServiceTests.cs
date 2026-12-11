using System.Text;
using FinanceFlow.Application;
using FinanceFlow.Application.Transactions.Import;

namespace FinanceFlow.UnitTests.Application;

public class TransactionImportServiceTests
{
    private const string Header = "description,amount,currency,transactionDate";

    private static readonly string LongDescription = new('d', 100);

    private readonly InMemoryTransactionRepository _repository = new();

    private readonly TransactionImportService _service;

    public TransactionImportServiceTests()
    {
        _service = new TransactionImportService(_repository, new FixedTimeProvider(new DateTimeOffset(2026, 12, 9, 12, 0, 0, TimeSpan.Zero)));
    }

    [Fact]
    public async Task PreviewAsync_NeverSaves()
    {
        AssertSuccess(await PreviewAsync($"{Header}\nCoffee,1,BRL,2026-12-01"));

        Assert.Empty(_repository.Items);
        Assert.Equal(0, _repository.AddRangeCount);
    }

    [Fact]
    public async Task PreviewAsync_WithDocumentedFormat_ReturnsNormalizedRows()
    {
        var result = await PreviewAsync($"""
            {Header}
            Coffee shop,18.50,BRL,2026-12-01
            Online subscription,9.99,USD,2026-12-02
            """);

        var preview = AssertSuccess(result);
        Assert.Equal(2, preview.TotalRows);
        Assert.Equal(2, preview.ValidRows);
        Assert.Equal(0, preview.InvalidRows);
        Assert.Equal(
            [
                new TransactionImportValues("Coffee shop", 18.50m, "BRL", new DateOnly(2026, 12, 1)),
                new TransactionImportValues("Online subscription", 9.99m, "USD", new DateOnly(2026, 12, 2)),
            ],
            preview.Rows.Select(row => row.Transaction));
        Assert.All(preview.Rows, row => Assert.Empty(row.Errors));
    }

    [Fact]
    public async Task PreviewAsync_NormalizesDescriptionAndCurrency()
    {
        var preview = AssertSuccess(await PreviewAsync($"{Header}\n  Coffee shop  , 18.5 , brl ,2026-12-01"));

        Assert.Equal(new TransactionImportValues("Coffee shop", 18.5m, "BRL", new DateOnly(2026, 12, 1)), preview.Rows[0].Transaction);
    }

    [Fact]
    public async Task PreviewAsync_IgnoresHeaderOrderAndCasing()
    {
        var preview = AssertSuccess(await PreviewAsync("TRANSACTIONDATE,Currency,AMOUNT,Description\n2026-12-01,brl,18.50,Coffee"));

        Assert.Equal(new TransactionImportValues("Coffee", 18.50m, "BRL", new DateOnly(2026, 12, 1)), preview.Rows[0].Transaction);
    }

    [Fact]
    public async Task PreviewAsync_WithUtf8Bom_ReadsFirstColumnName()
    {
        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes($"{Header}\nCafé,1.00,BRL,2026-12-01")).ToArray();

        var preview = AssertSuccess(await PreviewAsync(bytes));

        Assert.Equal("Café", preview.Rows[0].Transaction!.Description);
    }

    [Fact]
    public async Task PreviewAsync_WithQuotedFields_KeepsCommasQuotesAndLineBreaks()
    {
        var preview = AssertSuccess(await PreviewAsync(
            $"{Header}\n\"Dinner, \"\"Chez Paul\"\"\",120.00,EUR,2026-12-01\n\"Two\nlines\",\"5.00\",\"USD\",\"2026-12-02\""));

        Assert.Equal("Dinner, \"Chez Paul\"", preview.Rows[0].Transaction!.Description);
        Assert.Equal("Two\nlines", preview.Rows[1].Transaction!.Description);
        Assert.Equal(5.00m, preview.Rows[1].Transaction!.Amount);
    }

    [Fact]
    public async Task PreviewAsync_WithExtraColumns_IgnoresThem()
    {
        var preview = AssertSuccess(await PreviewAsync("id,description,amount,notes,currency,transactionDate\n7,Coffee,18.50,x,BRL,2026-12-01"));

        Assert.True(preview.Rows[0].IsValid);
    }

    [Fact]
    public async Task PreviewAsync_RowNumbers_StartAtTwoAndFollowTheFile()
    {
        var preview = AssertSuccess(await PreviewAsync($"{Header}\nA,1,BRL,2026-12-01\nB,2,BRL,2026-12-01\nC,3,BRL,2026-12-01"));

        Assert.Equal([2, 3, 4], preview.Rows.Select(row => row.RowNumber));
    }

    [Fact]
    public async Task PreviewAsync_WithInvalidRow_ReportsItAndKeepsProcessingLaterRows()
    {
        var preview = AssertSuccess(await PreviewAsync($"""
            {Header}
            Coffee,18.50,BRL,2026-12-01
            ,-5,R$,2026-02-30
            Rent,1200,brl,2026-12-05
            """));

        Assert.Equal(3, preview.TotalRows);
        Assert.Equal(2, preview.ValidRows);
        Assert.Equal(1, preview.InvalidRows);
        var invalid = preview.Rows[1];
        Assert.Equal(3, invalid.RowNumber);
        Assert.False(invalid.IsValid);
        Assert.Null(invalid.Transaction);
        Assert.Equal(["amount", "currency", "description", "transactionDate"], invalid.Errors.Keys.Order(StringComparer.Ordinal));
        Assert.Equal("Amount must be greater than zero.", Assert.Single(invalid.Errors["amount"]));
        Assert.Equal("Description is required.", Assert.Single(invalid.Errors["description"]));
        Assert.True(preview.Rows[2].IsValid);
        Assert.Equal("BRL", preview.Rows[2].Transaction!.Currency);
    }

    [Theory]
    [InlineData("1,000.00")]
    [InlineData("18,50")]
    [InlineData("1e3")]
    [InlineData("R$ 10")]
    [InlineData("ten")]
    public async Task PreviewAsync_WithNonInvariantAmount_ExplainsTheFormat(string amount)
    {
        var row = await SingleRowAsync($"Coffee,\"{amount}\",BRL,2026-12-01");

        Assert.Equal(
            $"Amount \"{amount}\" is not a number. Use a dot as the decimal separator and no thousands separator, such as 18.50.",
            Assert.Single(row.Errors["amount"]));
    }

    [Theory]
    [InlineData("0", "Amount must be greater than zero.")]
    [InlineData("-1.00", "Amount must be greater than zero.")]
    [InlineData("10.999", "Amount must have at most 2 decimal places.")]
    [InlineData("", "Amount is required.")]
    public async Task PreviewAsync_WithInvalidAmount_UsesDomainRules(string amount, string message)
    {
        var row = await SingleRowAsync($"Coffee,{amount},BRL,2026-12-01");

        Assert.Equal(message, Assert.Single(row.Errors["amount"]));
    }

    [Theory]
    [InlineData("BR", "Currency must be a three-letter ISO 4217 code, such as \"BRL\" or \"USD\".")]
    [InlineData("R$1", "Currency must be a three-letter ISO 4217 code, such as \"BRL\" or \"USD\".")]
    [InlineData("ÇÃO", "Currency must be a three-letter ISO 4217 code, such as \"BRL\" or \"USD\".")]
    [InlineData(" ", "Currency is required.")]
    public async Task PreviewAsync_WithInvalidCurrency_ReportsIt(string currency, string message)
    {
        var row = await SingleRowAsync($"Coffee,1.00,{currency},2026-12-01");

        Assert.Equal(message, Assert.Single(row.Errors["currency"]));
    }

    [Theory]
    [InlineData("01/12/2026")]
    [InlineData("2026-12-1")]
    [InlineData("2026-02-30")]
    [InlineData("2026-12-01T10:00:00")]
    public async Task PreviewAsync_WithNonIsoDate_ExplainsTheFormat(string date)
    {
        var row = await SingleRowAsync($"Coffee,1.00,BRL,{date}");

        Assert.Equal(
            $"Transaction date \"{date}\" is not a valid date. Use the format yyyy-MM-dd, such as 2026-12-01.",
            Assert.Single(row.Errors["transactionDate"]));
    }

    [Fact]
    public async Task PreviewAsync_WithEmptyDate_SaysItIsRequired()
    {
        var row = await SingleRowAsync("Coffee,1.00,BRL,");

        Assert.Equal("Transaction date is required.", Assert.Single(row.Errors["transactionDate"]));
    }

    [Fact]
    public async Task PreviewAsync_WithTooLongDescription_UsesDomainLimit()
    {
        var row = await SingleRowAsync($"{new string('x', 201)},1.00,BRL,2026-12-01");

        Assert.Equal("Description must be at most 200 characters.", Assert.Single(row.Errors["description"]));
    }

    [Theory]
    [InlineData("Coffee,1.00,BRL", 3)]
    [InlineData("Coffee,1,000.00,BRL,2026-12-01", 5)]
    public async Task PreviewAsync_WithWrongNumberOfValues_ReportsRowError(string line, int found)
    {
        var preview = AssertSuccess(await PreviewAsync($"{Header}\n{line}\nRent,10,BRL,2026-12-01"));

        var row = preview.Rows[0];
        Assert.Equal(
            $"Expected 4 values (one per header column) but found {found}. Check for a missing value, or a comma "
            + "inside a value that is not enclosed in double quotes.",
            Assert.Single(row.Errors[TransactionImportService.RowErrorKey]));
        Assert.True(preview.Rows[1].IsValid);
    }

    [Fact]
    public async Task PreviewAsync_SkipsBlankLinesButKeepsTheirRowNumbers()
    {
        var preview = AssertSuccess(await PreviewAsync($"{Header}\nA,1,BRL,2026-12-01\n\nB,2,BRL,2026-12-01\n\n"));

        Assert.Equal(2, preview.TotalRows);
        Assert.Equal([2, 4], preview.Rows.Select(row => row.RowNumber));
    }

    [Fact]
    public async Task PreviewAsync_RowNumbers_CountRecordsNotLines_ForMultiLineValues()
    {
        var preview = AssertSuccess(await PreviewAsync($"{Header}\n\"Two\nlines\",1,BRL,2026-12-01\nNext,2,BRL,2026-12-01"));

        Assert.Equal([2, 3], preview.Rows.Select(row => row.RowNumber));
    }

    [Theory]
    [InlineData("amount,currency,transactionDate", "description")]
    [InlineData("description,amount,date,currency", "transactionDate")]
    [InlineData("desc,value,currency,transactionDate", "description, amount")]
    public async Task PreviewAsync_WithMissingColumns_FailsNamingThem(string header, string missing)
    {
        var result = await PreviewAsync($"{header}\nCoffee,1.00,BRL,2026-12-01");

        AssertFileError(
            result,
            $"The header row is missing the column(s): {missing}. The first row must name the columns "
            + "description, amount, currency, transactionDate (any order).");
    }

    [Fact]
    public async Task PreviewAsync_WithDuplicateColumn_FailsNamingIt()
    {
        var result = await PreviewAsync("description,amount,Amount,currency,transactionDate\nCoffee,1,2,BRL,2026-12-01");

        AssertFileError(result, "The column \"amount\" appears more than once in the header row.");
    }

    [Theory]
    [InlineData("")]
    [InlineData("\n\n")]
    public async Task PreviewAsync_WithEmptyFile_Fails(string content)
    {
        AssertFileError(
            await PreviewAsync(content),
            "The file is empty. Upload a CSV with a header row and at least one transaction.");
    }

    [Fact]
    public async Task PreviewAsync_WithBomOnly_FailsAsEmpty()
    {
        AssertFileError(
            await PreviewAsync(Encoding.UTF8.GetPreamble()),
            "The file is empty. Upload a CSV with a header row and at least one transaction.");
    }

    [Fact]
    public async Task PreviewAsync_WithHeaderOnly_Fails()
    {
        AssertFileError(await PreviewAsync(Header), "The file has a header row but no transactions.");
    }

    [Theory]
    [InlineData("transactions.txt")]
    [InlineData("transactions.xlsx")]
    [InlineData("transactions")]
    [InlineData(null)]
    public async Task PreviewAsync_WithoutCsvExtension_Fails(string? fileName)
    {
        var result = await PreviewAsync($"{Header}\nCoffee,1,BRL,2026-12-01", fileName);

        AssertFileError(result, "Only CSV files are supported: upload a file with the .csv extension.");
    }

    [Fact]
    public async Task PreviewAsync_AcceptsUpperCaseExtension()
    {
        AssertSuccess(await PreviewAsync($"{Header}\nCoffee,1,BRL,2026-12-01", "EXTRATO.CSV"));
    }

    [Fact]
    public async Task PreviewAsync_WithInvalidUtf8_Fails()
    {
        // "Café" in Windows-1252: the 0xE9 byte is not valid UTF-8.
        var bytes = Encoding.ASCII.GetBytes($"{Header}\nCaf").Concat(new byte[] { 0xE9 }).Concat(Encoding.ASCII.GetBytes(",1,BRL,2026-12-01")).ToArray();

        AssertFileError(
            await PreviewAsync(bytes),
            "The file must be UTF-8 encoded text. Save it as \"CSV UTF-8\" and try again.");
    }

    [Fact]
    public async Task PreviewAsync_WithStrayQuote_FailsWithRowNumber()
    {
        var result = await PreviewAsync($"{Header}\nCoffee,1,BRL,2026-12-01\nThe \"best\" coffee,1,BRL,2026-12-01");

        AssertFileError(
            result,
            "Row 3 is not valid CSV: a quote (\") appears in a value that is not enclosed in quotes. Enclose values "
            + "that contain quotes or commas in double quotes, and write a quote inside them as \"\".");
    }

    [Fact]
    public async Task PreviewAsync_WithFileOfExactlyMaxSize_IsAccepted()
    {
        var content = CsvOfSize(TransactionImportService.MaxFileSizeBytes);

        var preview = AssertSuccess(await PreviewAsync(content));

        Assert.Equal(preview.TotalRows, preview.ValidRows);
    }

    [Fact]
    public async Task PreviewAsync_WithFileOverMaxSize_Fails()
    {
        var content = CsvOfSize(TransactionImportService.MaxFileSizeBytes + 1);

        AssertFileError(await PreviewAsync(content), "The file must be at most 5 MB.");
    }

    [Fact]
    public async Task PreviewAsync_WithExactlyMaxRows_IsAccepted()
    {
        var preview = AssertSuccess(await PreviewAsync(CsvWithRows(TransactionImportService.MaxRows)));

        Assert.Equal(50_000, preview.TotalRows);
        Assert.Equal(50_000, preview.ValidRows);
        Assert.Equal(50_001, preview.Rows[^1].RowNumber);
    }

    [Fact]
    public async Task PreviewAsync_WithMoreThanMaxRows_Fails()
    {
        AssertFileError(
            await PreviewAsync(CsvWithRows(TransactionImportService.MaxRows + 1)),
            "The file has more than 50,000 transactions. Split it into files of at most 50,000 rows each.");
    }

    [Fact]
    public async Task PreviewAsync_RowLimit_CountsInvalidRowsButNotBlankLines()
    {
        var invalidRows = string.Concat(Enumerable.Repeat("\n,0,X,2026-99-99", TransactionImportService.MaxRows));

        var preview = AssertSuccess(await PreviewAsync($"{Header}{invalidRows}\n\n\n"));

        Assert.Equal(TransactionImportService.MaxRows, preview.InvalidRows);
        AssertFileError(
            await PreviewAsync($"{Header}{invalidRows}\n,0,X,2026-99-99"),
            "The file has more than 50,000 transactions. Split it into files of at most 50,000 rows each.");
    }

    [Fact]
    public async Task PreviewAsync_StopsReadingAtTheLimit()
    {
        using var endless = new EndlessStream();

        var result = await _service.PreviewAsync("big.csv", endless, TestContext.Current.CancellationToken);

        AssertFileError(result, "The file must be at most 5 MB.");
        Assert.InRange(endless.BytesRead, TransactionImportService.MaxFileSizeBytes, TransactionImportService.MaxFileSizeBytes + 1);
    }

    private Task<Result<TransactionImportPreviewResponse>> PreviewAsync(string content, string? fileName = "transactions.csv") =>
        PreviewAsync(Encoding.UTF8.GetBytes(content), fileName);

    private async Task<Result<TransactionImportPreviewResponse>> PreviewAsync(byte[] content, string? fileName = "transactions.csv")
    {
        using var stream = new MemoryStream(content);
        return await _service.PreviewAsync(fileName, stream, TestContext.Current.CancellationToken);
    }

    private async Task<TransactionImportRowResult> SingleRowAsync(string line)
    {
        var preview = AssertSuccess(await PreviewAsync($"{Header}\n{line}"));
        var row = Assert.Single(preview.Rows);
        Assert.False(row.IsValid);
        return row;
    }

    private static TransactionImportPreviewResponse AssertSuccess(Result<TransactionImportPreviewResponse> result)
    {
        Assert.True(result.IsSuccess, string.Join(" ", result.Errors.SelectMany(error => error.Value)));
        return result.Value!;
    }

    private static void AssertFileError(Result<TransactionImportPreviewResponse> result, string message)
    {
        Assert.Equal(ResultStatus.Invalid, result.Status);
        Assert.Equal(message, Assert.Single(Assert.Single(result.Errors, error => error.Key == TransactionImportService.FileErrorKey).Value));
    }

    /// <summary>A valid CSV with a header and <paramref name="rows"/> short data rows (about 20 bytes each).</summary>
    private static string CsvWithRows(int rows) =>
        Header + string.Concat(Enumerable.Repeat("\nA,1,BRL,2026-12-01", rows));

    /// <summary>A valid CSV of exactly <paramref name="size"/> bytes (ASCII, so one byte per character).</summary>
    /// <remarks>
    /// Rows have 100-character descriptions (about 125 bytes each), so 5 MB holds about 42,000 rows:
    /// under the row limit, which these size tests must not hit.
    /// </remarks>
    private static byte[] CsvOfSize(int size)
    {
        var row = $"\n{LongDescription},18.50,BRL,2026-12-01";
        var builder = new StringBuilder($"{Header}\nCoffee,18.50,BRL,2026-12-01", size);

        while (builder.Length + row.Length <= size)
        {
            builder.Append(row);
        }

        // Pad the first, short description so the total is exactly the requested size; it stays under 200 characters.
        builder.Insert(Header.Length + 1, new string('x', size - builder.Length));
        return Encoding.ASCII.GetBytes(builder.ToString());
    }

    /// <summary>A never-ending stream of valid rows, counting what was read.</summary>
    private sealed class EndlessStream : Stream
    {
        // Long rows, so the size limit is reached before the row limit.
        private static readonly byte[] Content = Encoding.ASCII.GetBytes($"{Header}\n" + string.Concat(Enumerable.Repeat($"{LongDescription},1,BRL,2026-12-01\n", 1000)));

        public long BytesRead { get; private set; }

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count)
        {
            // Repeats the data rows forever after the first pass; the header appears only once.
            var headerLength = Header.Length + 1;
            for (var i = 0; i < count; i++)
            {
                var position = BytesRead + i;
                buffer[offset + i] = position < Content.Length
                    ? Content[position]
                    : Content[headerLength + ((position - headerLength) % (Content.Length - headerLength))];
            }

            BytesRead += count;
            return count;
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
