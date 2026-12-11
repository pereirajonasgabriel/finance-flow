using System.Globalization;
using FinanceFlow.Domain;
using FinanceFlow.Domain.Categories;
using FinanceFlow.Domain.Transactions;

namespace FinanceFlow.UnitTests.Domain;

public class TransactionTests
{
    private static readonly DateOnly TransactionDate = new(2026, 12, 1);
    private static readonly DateTimeOffset CreatedAt = new(2026, 12, 9, 10, 30, 0, TimeSpan.FromHours(-3));

    [Fact]
    public void Create_WithValidValues_SetsAllProperties()
    {
        var category = Category.Create("Food", CreatedAt);

        var transaction = Transaction.Create("Groceries", 150.75m, "BRL", TransactionDate, category, CreatedAt);

        Assert.NotEqual(Guid.Empty, transaction.Id);
        Assert.Equal("Groceries", transaction.Description);
        Assert.Equal(150.75m, transaction.Amount);
        Assert.Equal("BRL", transaction.Currency);
        Assert.Equal(TransactionDate, transaction.TransactionDate);
        Assert.Equal(category.Id, transaction.CategoryId);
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
        var exception = Assert.Throws<DomainValidationException>(() => Create(description: description!));

        Assert.Contains("description", exception.Errors.Keys);
    }

    [Fact]
    public void Create_WithTooLongDescription_Throws()
    {
        var description = new string('a', Transaction.DescriptionMaxLength + 1);

        var exception = Assert.Throws<DomainValidationException>(() => Create(description: description));

        Assert.Contains("description", exception.Errors.Keys);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-10.50")]
    [InlineData("10.555")]
    public void Create_WithInvalidAmount_Throws(string amount)
    {
        var value = decimal.Parse(amount, CultureInfo.InvariantCulture);

        var exception = Assert.Throws<DomainValidationException>(() => Create(amount: value));

        Assert.Contains("amount", exception.Errors.Keys);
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
        var exception = Assert.Throws<DomainValidationException>(() => Create(currency: currency!));

        Assert.Contains("currency", exception.Errors.Keys);
    }

    [Fact]
    public void Create_WithoutCategory_HasNoCategory()
    {
        var transaction = Create(category: null);

        Assert.Null(transaction.CategoryId);
        Assert.Null(transaction.Category);
    }

    [Fact]
    public void Create_WithCategory_SetsForeignKeyAndNavigation()
    {
        var category = Category.Create("Food", CreatedAt);

        var transaction = Create(category: category);

        Assert.Equal(category.Id, transaction.CategoryId);
        Assert.Same(category, transaction.Category);
    }

    [Fact]
    public void Create_WithSeveralInvalidValues_ReportsEveryViolation()
    {
        var exception = Assert.Throws<DomainValidationException>(
            () => Create(description: " ", amount: 0m, currency: "x"));

        Assert.Equal(["amount", "currency", "description"], exception.Errors.Keys.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Validate_WithValidValues_ReturnsNoErrors()
    {
        var errors = Transaction.Validate("Rent", 1200m, "BRL");

        Assert.Empty(errors);
    }

    [Fact]
    public void Update_ReplacesEveryEditableValue()
    {
        var transaction = Create(category: Category.Create("Food", CreatedAt));
        var newCategory = Category.Create("Rent", CreatedAt);

        transaction.Update("  Landlord ", 1200.5m, "usd", new DateOnly(2026, 11, 30), newCategory);

        Assert.Equal("Landlord", transaction.Description);
        Assert.Equal(1200.5m, transaction.Amount);
        Assert.Equal("USD", transaction.Currency);
        Assert.Equal(new DateOnly(2026, 11, 30), transaction.TransactionDate);
        Assert.Equal(newCategory.Id, transaction.CategoryId);
        Assert.Same(newCategory, transaction.Category);
    }

    [Fact]
    public void Update_KeepsIdAndCreatedAt()
    {
        var transaction = Create();
        var id = transaction.Id;
        var createdAt = transaction.CreatedAt;

        transaction.Update("Rent", 1200m, "BRL", new DateOnly(2026, 12, 5), category: null);

        Assert.Equal(id, transaction.Id);
        Assert.Equal(createdAt, transaction.CreatedAt);
    }

    [Fact]
    public void Update_WithNullCategory_RemovesCategory()
    {
        var transaction = Create(category: Category.Create("Food", CreatedAt));

        transaction.Update("Groceries", 100m, "BRL", TransactionDate, category: null);

        Assert.Null(transaction.CategoryId);
        Assert.Null(transaction.Category);
    }

    [Fact]
    public void Update_WithCategory_AssignsIt()
    {
        var transaction = Create(category: null);
        var category = Category.Create("Food", CreatedAt);

        transaction.Update("Groceries", 100m, "BRL", TransactionDate, category);

        Assert.Equal(category.Id, transaction.CategoryId);
    }

    [Fact]
    public void Update_WithInvalidValues_ThrowsAndChangesNothing()
    {
        var category = Category.Create("Food", CreatedAt);
        var transaction = Create(category: category);

        var exception = Assert.Throws<DomainValidationException>(
            () => transaction.Update(" ", -1m, "R$", new DateOnly(2026, 1, 1), category: null));

        Assert.Equal(["amount", "currency", "description"], exception.Errors.Keys.Order(StringComparer.Ordinal));
        Assert.Equal("Groceries", transaction.Description);
        Assert.Equal(100m, transaction.Amount);
        Assert.Equal("BRL", transaction.Currency);
        Assert.Equal(TransactionDate, transaction.TransactionDate);
        Assert.Equal(category.Id, transaction.CategoryId);
    }

    [Theory]
    [InlineData("brl", "BRL")]
    [InlineData(" Usd ", "USD")]
    [InlineData("EUR", "EUR")]
    public void TryNormalizeCurrency_WithThreeLetters_ReturnsUpperCaseCode(string value, string expected)
    {
        Assert.True(Transaction.TryNormalizeCurrency(value, out var code));
        Assert.Equal(expected, code);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("BR")]
    [InlineData("BRLL")]
    [InlineData("R$1")]
    [InlineData("ÇÃO")]
    public void TryNormalizeCurrency_WithInvalidCode_ReturnsFalse(string? value)
    {
        Assert.False(Transaction.TryNormalizeCurrency(value, out var code));
        Assert.Empty(code);
    }

    private static Transaction Create(
        string description = "Groceries",
        decimal amount = 100m,
        string currency = "BRL",
        Category? category = null) =>
        Transaction.Create(description, amount, currency, TransactionDate, category, CreatedAt);
}
