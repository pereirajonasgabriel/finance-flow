using System.Globalization;
using FinanceFlow.Domain.Transactions;

namespace FinanceFlow.UnitTests.Domain;

public class TransactionTests
{
    private static readonly DateOnly TransactionDate = new(2026, 12, 1);
    private static readonly DateTimeOffset CreatedAt = new(2026, 12, 9, 10, 30, 0, TimeSpan.FromHours(-3));

    [Fact]
    public void Create_WithValidValues_SetsAllProperties()
    {
        var transaction = Transaction.Create("Groceries", 150.75m, "BRL", TransactionDate, "Food", CreatedAt);

        Assert.NotEqual(Guid.Empty, transaction.Id);
        Assert.Equal("Groceries", transaction.Description);
        Assert.Equal(150.75m, transaction.Amount);
        Assert.Equal("BRL", transaction.Currency);
        Assert.Equal(TransactionDate, transaction.TransactionDate);
        Assert.Equal("Food", transaction.Category);
        Assert.Equal(CreatedAt, transaction.CreatedAt);
    }

    [Fact]
    public void Create_GeneratesUniqueIds()
    {
        var first = Create();
        var second = Create();

        Assert.NotEqual(first.Id, second.Id);
    }

    [Fact]
    public void Create_StoresCreatedAtInUtc()
    {
        var transaction = Create();

        Assert.Equal(TimeSpan.Zero, transaction.CreatedAt.Offset);
    }

    [Fact]
    public void Create_TrimsDescription()
    {
        var transaction = Create(description: "  Rent  ");

        Assert.Equal("Rent", transaction.Description);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Create_WithMissingDescription_Throws(string? description)
    {
        var exception = Assert.Throws<ArgumentException>(() => Create(description: description!));

        Assert.Equal("description", exception.ParamName);
    }

    [Fact]
    public void Create_WithTooLongDescription_Throws()
    {
        var description = new string('a', Transaction.DescriptionMaxLength + 1);

        var exception = Assert.Throws<ArgumentException>(() => Create(description: description));

        Assert.Equal("description", exception.ParamName);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-10.50")]
    [InlineData("10.555")]
    public void Create_WithInvalidAmount_Throws(string amount)
    {
        var value = decimal.Parse(amount, CultureInfo.InvariantCulture);

        var exception = Assert.Throws<ArgumentException>(() => Create(amount: value));

        Assert.Equal("amount", exception.ParamName);
    }

    [Theory]
    [InlineData("usd", "USD")]
    [InlineData(" eur ", "EUR")]
    public void Create_NormalizesCurrencyToUpperCase(string currency, string expected)
    {
        var transaction = Create(currency: currency);

        Assert.Equal(expected, transaction.Currency);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("US")]
    [InlineData("USDT")]
    [InlineData("U1D")]
    [InlineData("R$")]
    public void Create_WithInvalidCurrency_Throws(string? currency)
    {
        var exception = Assert.Throws<ArgumentException>(() => Create(currency: currency!));

        Assert.Equal("currency", exception.ParamName);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Create_WithBlankCategory_StoresNull(string? category)
    {
        var transaction = Create(category: category);

        Assert.Null(transaction.Category);
    }

    [Fact]
    public void Create_WithTooLongCategory_Throws()
    {
        var category = new string('a', Transaction.CategoryMaxLength + 1);

        var exception = Assert.Throws<ArgumentException>(() => Create(category: category));

        Assert.Equal("category", exception.ParamName);
    }

    private static Transaction Create(
        string description = "Groceries",
        decimal amount = 100m,
        string currency = "BRL",
        string? category = "Food") =>
        Transaction.Create(description, amount, currency, TransactionDate, category, CreatedAt);
}
