using System.ComponentModel;

namespace FinanceFlow.Application.Transactions.Import;

/// <summary>
/// Result of previewing a CSV import: what would be imported, row by row. Nothing is saved.
/// </summary>
public sealed record TransactionImportPreviewResponse(
    [property: Description("Number of data rows in the file (the header is not counted).")]
    int TotalRows,
    [property: Description("Number of rows that would be imported.")]
    int ValidRows,
    [property: Description("Number of rows with at least one validation error.")]
    int InvalidRows,
    [property: Description("One result per data row, in file order.")]
    IReadOnlyList<TransactionImportRowResult> Rows);

/// <summary>
/// The outcome of one CSV data row.
/// </summary>
public sealed record TransactionImportRowResult(
    [property: Description("The row number in the CSV file. The header is row 1, so the first data row is row 2.")]
    int RowNumber,
    [property: Description("True when the row would be imported.")]
    bool IsValid,
    [property: Description("The normalized values that would be imported; null when the row is invalid.")]
    TransactionImportValues? Transaction,
    [property: Description("Validation messages by column name (or \"row\" for problems with the whole row); empty when the row is valid.")]
    IReadOnlyDictionary<string, string[]> Errors);

/// <summary>
/// The normalized values of a valid row: trimmed description, upper-case currency.
/// </summary>
public sealed record TransactionImportValues(
    [property: Description("Description, with surrounding spaces removed.")]
    string Description,
    [property: Description("Amount, greater than zero, with at most two decimal places.")]
    decimal Amount,
    [property: Description("Three-letter ISO 4217 currency code in upper case.")]
    string Currency,
    [property: Description("The day the transaction happened (yyyy-MM-dd).")]
    DateOnly TransactionDate);

/// <summary>
/// Result of a confirmed CSV import: how many transactions were created.
/// </summary>
public sealed record TransactionImportResponse(
    [property: Description("Number of transactions created: one per data row of the file.")]
    int ImportedCount);
