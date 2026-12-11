using System.Globalization;
using System.Text;
using CsvHelper;
using CsvHelper.Configuration;
using FinanceFlow.Domain.Transactions;

namespace FinanceFlow.Application.Transactions.Import;

/// <summary>
/// CSV import of transactions: <see cref="PreviewAsync"/> reports what would be imported without saving,
/// and <see cref="ImportAsync"/> saves the file when every row is valid. Both read the file with the same
/// parser and rules, so they cannot disagree about what is valid.
/// </summary>
/// <remarks>
/// Two kinds of errors:
/// <list type="bullet">
/// <item><b>File-level</b> (the whole request fails with <see cref="ResultStatus.Invalid"/>, key <c>file</c>): not a
/// .csv file, empty, larger than <see cref="MaxFileSizeBytes"/>, more than <see cref="MaxRows"/> data rows, not
/// UTF-8, missing or duplicate columns, no data rows, or CSV that cannot be parsed safely (for example a stray quote).</item>
/// <item><b>Row-level</b>: a row with invalid values. The preview reports it and goes on; the import rejects the
/// whole file and lists the invalid rows.</item>
/// </list>
/// </remarks>
public sealed class TransactionImportService(ITransactionRepository repository, TimeProvider timeProvider)
{
    /// <summary>Largest accepted file: 5 MB.</summary>
    public const int MaxFileSizeBytes = 5 * 1024 * 1024;

    /// <summary>
    /// Largest accepted number of data rows. The size limit alone would allow hundreds of thousands of short
    /// rows, and every row is kept in memory (and, in a preview, returned in the response).
    /// </summary>
    public const int MaxRows = 50_000;

    /// <summary>
    /// Most invalid rows listed when an import is rejected. The preview lists every row; a rejected import
    /// only needs enough examples to start fixing the file.
    /// </summary>
    public const int MaxReportedInvalidRows = 100;

    /// <summary>Key of file-level errors in <see cref="Result{T}.Errors"/>.</summary>
    public const string FileErrorKey = "file";

    /// <summary>Key of errors that concern the whole row rather than one column.</summary>
    public const string RowErrorKey = "row";

    /// <summary>The columns the header row must contain, in any order and letter casing.</summary>
    public static readonly IReadOnlyList<string> RequiredColumns = ["description", "amount", "currency", "transactionDate"];

    private const string DateFormat = "yyyy-MM-dd";

    // Invariant number: optional sign and a dot as decimal separator. No thousands separators or exponents,
    // so "1,000.00", "18,50" and "1e3" are rejected instead of being misread.
    private const NumberStyles AmountStyles =
        NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite
        | NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint;

    // UTF-8 only. An initial BOM is skipped; invalid bytes throw instead of becoming "?" characters.
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: true, throwOnInvalidBytes: true);

    private static readonly CsvConfiguration CsvOptions = new(CultureInfo.InvariantCulture)
    {
        Delimiter = ",",
        DetectDelimiter = false,
        IgnoreBlankLines = true,
        Mode = CsvMode.RFC4180,
    };

    private static readonly IReadOnlyDictionary<string, string[]> NoErrors = new Dictionary<string, string[]>();

    /// <summary>
    /// Parses and validates the file and reports every row. Nothing is saved.
    /// </summary>
    /// <param name="fileName">The uploaded file name; it must end in <c>.csv</c>.</param>
    /// <param name="content">The file content. It is read once, as a stream, and never stored.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    public async Task<Result<TransactionImportPreviewResponse>> PreviewAsync(
        string? fileName,
        Stream content,
        CancellationToken cancellationToken)
    {
        var parsed = await ReadFileAsync(fileName, content, cancellationToken).ConfigureAwait(false);
        if (!parsed.IsSuccess)
        {
            return Result<TransactionImportPreviewResponse>.Invalid(parsed.Errors);
        }

        var rows = parsed.Value!
            .Select(row => new TransactionImportRowResult(
                row.RowNumber,
                row.Transaction is not null,
                row.Transaction is { } transaction
                    ? new TransactionImportValues(transaction.Description, transaction.Amount, transaction.Currency, transaction.TransactionDate)
                    : null,
                row.Errors))
            .ToList();

        var validRows = rows.Count(row => row.IsValid);
        return Result<TransactionImportPreviewResponse>.Success(
            new TransactionImportPreviewResponse(rows.Count, validRows, rows.Count - validRows, rows));
    }

    /// <summary>
    /// Parses and validates the file again, then saves every row as an uncategorized transaction, all or nothing.
    /// </summary>
    /// <remarks>
    /// Nothing from an earlier preview is trusted: the uploaded file is the only input. When any row is invalid,
    /// nothing is saved and the result lists the invalid rows (up to <see cref="MaxReportedInvalidRows"/>) with
    /// keys <c>"row N: column"</c>, or <c>"row N"</c> for a problem with the whole row. The valid set is saved in a
    /// single repository call, which the database applies as one transaction. There is no duplicate detection:
    /// repeated rows, and repeated uploads of the same file, create separate transactions.
    /// </remarks>
    /// <param name="fileName">The uploaded file name; it must end in <c>.csv</c>.</param>
    /// <param name="content">The file content. It is read once, as a stream, and never stored.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    public async Task<Result<TransactionImportResponse>> ImportAsync(
        string? fileName,
        Stream content,
        CancellationToken cancellationToken)
    {
        var parsed = await ReadFileAsync(fileName, content, cancellationToken).ConfigureAwait(false);
        if (!parsed.IsSuccess)
        {
            return Result<TransactionImportResponse>.Invalid(parsed.Errors);
        }

        var rows = parsed.Value!;
        var invalidRows = rows.Where(row => row.Transaction is null).ToList();
        if (invalidRows.Count > 0)
        {
            return RejectedImport(rows.Count, invalidRows);
        }

        var transactions = rows.Select(row => row.Transaction!).ToList();
        await repository.AddRangeAsync(transactions, cancellationToken).ConfigureAwait(false);

        return Result<TransactionImportResponse>.Success(new TransactionImportResponse(transactions.Count));
    }

    private static Result<TransactionImportResponse> RejectedImport(int totalRows, List<ParsedRow> invalidRows)
    {
        var errors = new Dictionary<string, string[]>();
        foreach (var row in invalidRows.Take(MaxReportedInvalidRows))
        {
            foreach (var (column, messages) in row.Errors)
            {
                var key = column == RowErrorKey
                    ? $"{RowErrorKey} {row.RowNumber}"
                    : $"{RowErrorKey} {row.RowNumber}: {column}";
                errors[key] = messages;
            }
        }

        var detail = string.Create(
            CultureInfo.InvariantCulture,
            $"{invalidRows.Count:N0} of {totalRows:N0} rows are invalid, so nothing was imported. Fix them and upload the file again.");
        if (invalidRows.Count > MaxReportedInvalidRows)
        {
            detail += string.Create(
                CultureInfo.InvariantCulture,
                $" Only the first {MaxReportedInvalidRows} invalid rows are listed; the import preview lists all of them.");
        }

        return Result<TransactionImportResponse>.Invalid(errors, detail);
    }

    /// <summary>
    /// Reads and validates the whole file: the file-level checks, the header, and every row. Shared by the
    /// preview and the import, so both apply exactly the same rules.
    /// </summary>
    private async Task<Result<List<ParsedRow>>> ReadFileAsync(
        string? fileName,
        Stream content,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(content);

        if (!string.Equals(Path.GetExtension(fileName), ".csv", StringComparison.OrdinalIgnoreCase))
        {
            return FileError("Only CSV files are supported: upload a file with the .csv extension.");
        }

        var limitedContent = new SizeLimitedStream(content, MaxFileSizeBytes);
        await using (limitedContent.ConfigureAwait(false))
        {
            Result<List<ParsedRow>> result;
            try
            {
                result = await ParseAsync(limitedContent, cancellationToken).ConfigureAwait(false);
            }
            catch (DecoderFallbackException)
            {
                result = FileError("The file must be UTF-8 encoded text. Save it as \"CSV UTF-8\" and try again.");
            }

            // Checked last: a file cut at the limit can also look empty or malformed.
            return limitedContent.LimitExceeded
                ? FileError($"The file must be at most {MaxFileSizeBytes / (1024 * 1024)} MB.")
                : result;
        }
    }

    private async Task<Result<List<ParsedRow>>> ParseAsync(
        SizeLimitedStream content,
        CancellationToken cancellationToken)
    {
        using var reader = new StreamReader(content, StrictUtf8, detectEncodingFromByteOrderMarks: false, leaveOpen: true);
        using var parser = new CsvParser(reader, CsvOptions, leaveOpen: true);

        try
        {
            if (!await parser.ReadAsync().ConfigureAwait(false))
            {
                return FileError("The file is empty. Upload a CSV with a header row and at least one transaction.");
            }

            var header = parser.Record ?? [];
            var headerErrors = MapColumns(header, out var columns);
            if (headerErrors.Length > 0)
            {
                return Result<List<ParsedRow>>.Invalid(new Dictionary<string, string[]> { [FileErrorKey] = headerErrors });
            }

            var rows = new List<ParsedRow>();
            while (await parser.ReadAsync().ConfigureAwait(false))
            {
                cancellationToken.ThrowIfCancellationRequested();

                // Stops at the first row past the limit, so memory and response size stay bounded
                // however short the rows are.
                if (rows.Count == MaxRows)
                {
                    return FileError(string.Create(
                        CultureInfo.InvariantCulture,
                        $"The file has more than {MaxRows:N0} transactions. Split it into files of at most {MaxRows:N0} rows each."));
                }

                rows.Add(ValidateRow(parser.Row, parser.Record ?? [], header.Length, columns));
            }

            if (rows.Count == 0)
            {
                return FileError("The file has a header row but no transactions.");
            }

            return Result<List<ParsedRow>>.Success(rows);
        }
        catch (BadDataException)
        {
            return FileError(
                $"Row {parser.Row} is not valid CSV: a quote (\") appears in a value that is not enclosed in quotes. "
                + "Enclose values that contain quotes or commas in double quotes, and write a quote inside them as \"\".");
        }
        catch (CsvHelperException)
        {
            return FileError($"The file could not be read as CSV near row {parser.Row}.");
        }
    }

    /// <summary>
    /// Finds the position of each required column. Returns the header problems (missing or repeated
    /// columns); other columns are ignored.
    /// </summary>
    private static string[] MapColumns(string[] header, out Dictionary<string, int> columns)
    {
        columns = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var duplicates = new List<string>();

        for (var index = 0; index < header.Length; index++)
        {
            var required = RequiredColumns.FirstOrDefault(
                name => string.Equals(name, header[index].Trim(), StringComparison.OrdinalIgnoreCase));

            if (required is not null && !columns.TryAdd(required, index) && !duplicates.Contains(required))
            {
                duplicates.Add(required);
            }
        }

        var errors = new List<string>();
        var found = columns;
        var missing = RequiredColumns.Where(name => !found.ContainsKey(name)).ToList();

        if (missing.Count > 0)
        {
            errors.Add(
                $"The header row is missing the column(s): {string.Join(", ", missing)}. "
                + $"The first row must name the columns {string.Join(", ", RequiredColumns)} (any order).");
        }

        errors.AddRange(duplicates.Select(name => $"The column \"{name}\" appears more than once in the header row."));

        return [.. errors];
    }

    private ParsedRow ValidateRow(
        int rowNumber,
        string[] record,
        int columnCount,
        Dictionary<string, int> columns)
    {
        if (record.Length != columnCount)
        {
            return new ParsedRow(rowNumber, null, new Dictionary<string, string[]>
            {
                [RowErrorKey] =
                [
                    $"Expected {columnCount} values (one per header column) but found {record.Length}. Check for a "
                    + "missing value, or a comma inside a value that is not enclosed in double quotes.",
                ],
            });
        }

        var description = record[columns["description"]];
        var amountText = record[columns["amount"]].Trim();
        var currency = record[columns["currency"]];
        var dateText = record[columns["transactionDate"]].Trim();

        decimal? amount = decimal.TryParse(amountText, AmountStyles, CultureInfo.InvariantCulture, out var parsedAmount)
            ? parsedAmount
            : null;
        DateOnly? date = DateOnly.TryParseExact(dateText, DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedDate)
            ? parsedDate
            : null;

        // The domain rules decide what is valid; a placeholder amount keeps an unreadable amount from
        // producing a second, misleading message.
        var errors = Transaction
            .Validate(description, amount ?? 1m, currency)
            .ToDictionary(error => error.Key, error => new[] { error.Value });

        if (amount is null)
        {
            errors["amount"] = amountText.Length == 0
                ? ["Amount is required."]
                : [$"Amount \"{amountText}\" is not a number. Use a dot as the decimal separator and no thousands separator, such as 18.50."];
        }

        if (string.IsNullOrWhiteSpace(currency))
        {
            errors["currency"] = ["Currency is required."];
        }

        if (date is null)
        {
            errors["transactionDate"] = dateText.Length == 0
                ? ["Transaction date is required."]
                : [$"Transaction date \"{dateText}\" is not a valid date. Use the format {DateFormat}, such as 2026-12-01."];
        }

        if (errors.Count > 0)
        {
            return new ParsedRow(rowNumber, null, errors);
        }

        // The domain factory normalizes the values (trimmed description, upper-case currency) and, without a
        // category, produces exactly the uncategorized transaction an import stores.
        var transaction = Transaction.Create(description, amount!.Value, currency, date!.Value, category: null, timeProvider.GetUtcNow());

        return new ParsedRow(rowNumber, transaction, NoErrors);
    }

    private static Result<List<ParsedRow>> FileError(string message) =>
        Result<List<ParsedRow>>.Invalid(new Dictionary<string, string[]> { [FileErrorKey] = [message] });

    /// <summary>
    /// One validated data row: the transaction it would create, or its errors by column.
    /// </summary>
    private sealed record ParsedRow(int RowNumber, Transaction? Transaction, IReadOnlyDictionary<string, string[]> Errors);
}
