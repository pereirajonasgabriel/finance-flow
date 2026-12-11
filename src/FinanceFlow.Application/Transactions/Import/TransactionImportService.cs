using System.Globalization;
using System.Text;
using CsvHelper;
using CsvHelper.Configuration;
using FinanceFlow.Domain.Transactions;

namespace FinanceFlow.Application.Transactions.Import;

/// <summary>
/// Previews a CSV import: parses the file and validates every row with the transaction rules,
/// without saving anything.
/// </summary>
/// <remarks>
/// Two kinds of errors:
/// <list type="bullet">
/// <item><b>File-level</b> (the whole request fails with <see cref="ResultStatus.Invalid"/>, key <c>file</c>): not a
/// .csv file, empty, larger than <see cref="MaxFileSizeBytes"/>, more than <see cref="MaxRows"/> data rows, not
/// UTF-8, missing or duplicate columns, no data rows, or CSV that cannot be parsed safely (for example a stray quote).</item>
/// <item><b>Row-level</b> (reported in the preview): a row with invalid values. The other rows are still processed.</item>
/// </list>
/// </remarks>
public sealed class TransactionImportService(TimeProvider timeProvider)
{
    /// <summary>Largest accepted file: 5 MB.</summary>
    public const int MaxFileSizeBytes = 5 * 1024 * 1024;

    /// <summary>
    /// Largest accepted number of data rows. The size limit alone would allow hundreds of thousands of short
    /// rows, and every row is kept in memory and returned in the response.
    /// </summary>
    public const int MaxRows = 50_000;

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

    /// <param name="fileName">The uploaded file name; it must end in <c>.csv</c>.</param>
    /// <param name="content">The file content. It is read once, as a stream, and never stored.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    public async Task<Result<TransactionImportPreviewResponse>> PreviewAsync(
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
            Result<TransactionImportPreviewResponse> result;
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

    private async Task<Result<TransactionImportPreviewResponse>> ParseAsync(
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
                return Result<TransactionImportPreviewResponse>.Invalid(
                    new Dictionary<string, string[]> { [FileErrorKey] = headerErrors });
            }

            var rows = new List<TransactionImportRowResult>();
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

            var validRows = rows.Count(row => row.IsValid);
            return Result<TransactionImportPreviewResponse>.Success(
                new TransactionImportPreviewResponse(rows.Count, validRows, rows.Count - validRows, rows));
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

    private TransactionImportRowResult ValidateRow(
        int rowNumber,
        string[] record,
        int columnCount,
        Dictionary<string, int> columns)
    {
        if (record.Length != columnCount)
        {
            return Invalid(rowNumber, new Dictionary<string, string[]>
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
            return Invalid(rowNumber, errors);
        }

        // Normalized exactly as an imported transaction would be (trimmed description, upper-case currency).
        var transaction = Transaction.Create(description, amount!.Value, currency, date!.Value, category: null, timeProvider.GetUtcNow());

        return new TransactionImportRowResult(
            rowNumber,
            IsValid: true,
            new TransactionImportValues(transaction.Description, transaction.Amount, transaction.Currency, transaction.TransactionDate),
            NoErrors);
    }

    private static TransactionImportRowResult Invalid(int rowNumber, IReadOnlyDictionary<string, string[]> errors) =>
        new(rowNumber, IsValid: false, Transaction: null, errors);

    private static Result<TransactionImportPreviewResponse> FileError(string message) =>
        Result<TransactionImportPreviewResponse>.Invalid(new Dictionary<string, string[]> { [FileErrorKey] = [message] });
}
