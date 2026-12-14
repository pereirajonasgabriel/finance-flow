using FinanceFlow.Application;
using FinanceFlow.Application.Transactions;
using FinanceFlow.Domain.Categories;
using FinanceFlow.Domain.Transactions;

namespace FinanceFlow.UnitTests.Application;

/// <summary>
/// Validation and behavior of the optional filters of <see cref="TransactionService.ListAsync"/>.
/// The SQL translation is covered by the PostgreSQL integration tests.
/// </summary>
public class TransactionListFilterTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 12, 0, 0, TimeSpan.Zero);

    private readonly InMemoryTransactionRepository _repository = new();
    private readonly TransactionService _service;

    public TransactionListFilterTests()
    {
        _service = new TransactionService(_repository, new InMemoryCategoryRepository(), new FixedTimeProvider(Now));
    }

    [Fact]
    public async Task ListAsync_WithoutFilters_PassesNoFilter()
    {
        var result = await ListAsync(new TransactionListRequest());

        Assert.True(result.IsSuccess);
        Assert.Equal(TransactionFilter.None, _repository.LastFilter);
    }

    [Fact]
    public async Task ListAsync_WithBlankFilters_TreatsThemAsAbsent()
    {
        var result = await ListAsync(new TransactionListRequest(From: "", To: " ", CategoryId: "", Currency: "  "));

        Assert.True(result.IsSuccess);
        Assert.Equal(TransactionFilter.None, _repository.LastFilter);
    }

    [Fact]
    public async Task ListAsync_WithValidFilters_PassesParsedAndNormalizedValues()
    {
        var categoryId = Guid.NewGuid();

        var result = await ListAsync(new TransactionListRequest(
            From: "2026-01-01", To: " 2026-01-31 ", CategoryId: categoryId.ToString().ToUpperInvariant(), Currency: " brl "));

        Assert.True(result.IsSuccess);
        Assert.Equal(new TransactionFilter(new DateOnly(2026, 1, 1), new DateOnly(2026, 1, 31), categoryId, "BRL"), _repository.LastFilter);
    }

    [Fact]
    public async Task ListAsync_WithSameFromAndTo_IsValid()
    {
        var result = await ListAsync(new TransactionListRequest(From: "2026-01-31", To: "2026-01-31"));

        Assert.True(result.IsSuccess);
    }

    [Fact]
    public async Task ListAsync_WithFromAfterTo_ReturnsInvalid()
    {
        var result = await ListAsync(new TransactionListRequest(From: "2026-02-01", To: "2026-01-31"));

        Assert.Equal(ResultStatus.Invalid, result.Status);
        Assert.Equal("The start date (from) must be on or before the end date (to).", Assert.Single(result.Errors["from"]));
        Assert.Null(_repository.LastFilter);
    }

    [Theory]
    [InlineData("01/31/2026")]
    [InlineData("31/01/2026")]
    [InlineData("2026-1-31")]
    [InlineData("2026-02-30")]
    [InlineData("2026-01-31T00:00:00")]
    [InlineData("Jan 31 2026")]
    [InlineData("yesterday")]
    public async Task ListAsync_WithMalformedDate_ExplainsTheFormat(string value)
    {
        var result = await ListAsync(new TransactionListRequest(From: value, To: value));

        Assert.Equal(ResultStatus.Invalid, result.Status);
        Assert.Equal(
            $"The start date (from) \"{value}\" is not a valid date. Use the format yyyy-MM-dd, such as 2026-01-31.",
            Assert.Single(result.Errors["from"]));
        Assert.Equal(
            $"The end date (to) \"{value}\" is not a valid date. Use the format yyyy-MM-dd, such as 2026-01-31.",
            Assert.Single(result.Errors["to"]));
    }

    [Theory]
    [InlineData("not-a-uuid")]
    [InlineData("12345")]
    [InlineData("3fa85f64-5717-4562-b3fc-2c963f66afa")]
    public async Task ListAsync_WithMalformedCategoryId_ReturnsInvalid(string value)
    {
        var result = await ListAsync(new TransactionListRequest(CategoryId: value));

        Assert.Equal(
            $"Category id \"{value}\" is not a UUID, such as 3fa85f64-5717-4562-b3fc-2c963f66afa6.",
            Assert.Single(result.Errors["categoryId"]));
    }

    [Theory]
    [InlineData("BR")]
    [InlineData("BRLL")]
    [InlineData("R$1")]
    [InlineData("12A")]
    [InlineData("ÇÃO")]
    public async Task ListAsync_WithMalformedCurrency_UsesTheDomainRule(string value)
    {
        var result = await ListAsync(new TransactionListRequest(Currency: value));

        Assert.Equal(Transaction.InvalidCurrencyMessage, Assert.Single(result.Errors["currency"]));
    }

    [Fact]
    public async Task ListAsync_ReportsEveryInvalidParameterAtOnce()
    {
        var result = await ListAsync(new TransactionListRequest(0, 500, "x", "y", "z", "BR"));

        Assert.Equal(
            ["categoryId", "currency", "from", "page", "pageSize", "to"],
            result.Errors.Keys.Order(StringComparer.Ordinal));
        Assert.Null(_repository.LastFilter);
    }

    [Fact]
    public async Task ListAsync_FiltersBeforePagingAndCounting()
    {
        var food = Category.Create("Food", Now);
        Add("Old BRL", "BRL", new DateOnly(2025, 12, 31));
        Add("Jan BRL 1", "BRL", new DateOnly(2026, 1, 1), food);
        Add("Jan BRL 2", "BRL", new DateOnly(2026, 1, 15), food);
        Add("Jan BRL 3", "BRL", new DateOnly(2026, 1, 31), food);
        Add("Jan USD", "USD", new DateOnly(2026, 1, 20), food);
        Add("Feb BRL", "BRL", new DateOnly(2026, 2, 1), food);

        var result = await ListAsync(new TransactionListRequest(
            Page: 2, PageSize: 2, From: "2026-01-01", To: "2026-01-31", CategoryId: food.Id.ToString(), Currency: "brl"));

        var page = result.Value!;
        Assert.Equal(3, page.TotalCount);
        Assert.Equal(2, page.TotalPages);
        Assert.Equal(["Jan BRL 1"], page.Items.Select(item => item.Description));
    }

    [Fact]
    public async Task ListAsync_WithUnknownCategory_ReturnsEmptyPage()
    {
        Add("Coffee", "BRL", new DateOnly(2026, 1, 1));

        var result = await ListAsync(new TransactionListRequest(CategoryId: Guid.NewGuid().ToString()));

        Assert.Equal(ResultStatus.Success, result.Status);
        Assert.Empty(result.Value!.Items);
        Assert.Equal(0, result.Value.TotalCount);
        Assert.Equal(0, result.Value.TotalPages);
    }

    private Task<Result<PagedResponse<TransactionResponse>>> ListAsync(TransactionListRequest request) =>
        _service.ListAsync(request, TestContext.Current.CancellationToken);

    private void Add(string description, string currency, DateOnly date, Category? category = null) =>
        _repository.Items.Add(Transaction.Create(description, 10m, currency, date, category, Now));
}
