using FinanceFlow.Application;
using FinanceFlow.Application.Transactions;
using FinanceFlow.Domain.Transactions;

namespace FinanceFlow.UnitTests.Application;

public class TransactionServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 9, 12, 0, 0, TimeSpan.Zero);

    private readonly InMemoryTransactionRepository _repository = new();
    private readonly InMemoryCategoryRepository _categories = new();
    private readonly TransactionService _service;

    public TransactionServiceTests()
    {
        _service = new TransactionService(_repository, _categories, new FixedTimeProvider(Now));
    }

    [Fact]
    public async Task CreateAsync_WithValidRequest_SavesAndReturnsTransaction()
    {
        var category = _categories.Seed("Food");
        var request = new CreateTransactionRequest(" Groceries ", 150.75m, "brl", new DateOnly(2026, 12, 1), category.Id);

        var result = await _service.CreateAsync(request, TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        var response = result.Value!;
        Assert.Equal("Groceries", response.Description);
        Assert.Equal(150.75m, response.Amount);
        Assert.Equal("BRL", response.Currency);
        Assert.Equal(new DateOnly(2026, 12, 1), response.TransactionDate);
        Assert.Equal(category.Id, response.CategoryId);
        Assert.Equal("Food", response.CategoryName);
        Assert.Equal(Now, response.CreatedAt);

        var saved = Assert.Single(_repository.Items);
        Assert.Equal(response.Id, saved.Id);
        Assert.Equal(category.Id, saved.CategoryId);
    }

    [Fact]
    public async Task CreateAsync_WithoutCategory_ReturnsNullCategory()
    {
        var request = new CreateTransactionRequest("Rent", 1200m, "BRL", new DateOnly(2026, 12, 1), null);

        var result = await _service.CreateAsync(request, TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        Assert.Null(result.Value!.CategoryId);
        Assert.Null(result.Value.CategoryName);
    }

    [Fact]
    public async Task CreateAsync_WithUnknownCategory_ReturnsNotFoundAndSavesNothing()
    {
        var unknownId = Guid.NewGuid();
        var request = new CreateTransactionRequest("Rent", 1200m, "BRL", new DateOnly(2026, 12, 1), unknownId);

        var result = await _service.CreateAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(ResultStatus.NotFound, result.Status);
        Assert.Equal("Category not found", result.Title);
        Assert.Contains(unknownId.ToString(), result.Detail, StringComparison.Ordinal);
        Assert.Empty(_repository.Items);
    }

    [Fact]
    public async Task CreateAsync_WithInvalidValuesAndUnknownCategory_ReportsValidationFirst()
    {
        var request = new CreateTransactionRequest("", 1200m, "BRL", new DateOnly(2026, 12, 1), Guid.NewGuid());

        var result = await _service.CreateAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(ResultStatus.Invalid, result.Status);
    }

    [Fact]
    public async Task CreateAsync_WhenCategoryIsDeletedBeforeInsert_ReturnsNotFound()
    {
        var category = _categories.Seed("Food");
        _repository.ConflictOnNextAdd = PersistenceConflict.CategoryNotFound;
        var request = new CreateTransactionRequest("Rent", 1200m, "BRL", new DateOnly(2026, 12, 1), category.Id);

        var result = await _service.CreateAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(ResultStatus.NotFound, result.Status);
    }

    [Fact]
    public async Task CreateAsync_WithMissingFields_ReturnsRequiredErrorsAndSavesNothing()
    {
        var request = new CreateTransactionRequest(null, null, null, null, null);

        var result = await _service.CreateAsync(request, TestContext.Current.CancellationToken);

        Assert.False(result.IsSuccess);
        Assert.Equal(["Description is required."], result.Errors["description"]);
        Assert.Equal(["Amount is required."], result.Errors["amount"]);
        Assert.Equal(["Currency is required."], result.Errors["currency"]);
        Assert.Equal(["Transaction date is required."], result.Errors["transactionDate"]);
        Assert.Empty(_repository.Items);
    }

    [Fact]
    public async Task CreateAsync_WithDomainViolations_ReturnsEveryError()
    {
        var request = new CreateTransactionRequest("Rent", -5m, "R$", new DateOnly(2026, 12, 1), null);

        var result = await _service.CreateAsync(request, TestContext.Current.CancellationToken);

        Assert.False(result.IsSuccess);
        Assert.Equal(["amount", "currency"], result.Errors.Keys.Order(StringComparer.Ordinal));
        Assert.Empty(_repository.Items);
    }

    [Fact]
    public async Task GetByIdAsync_WhenTransactionExists_ReturnsIt()
    {
        var transaction = _repository.Seed("Rent", new DateOnly(2026, 12, 1));

        var response = await _service.GetByIdAsync(transaction.Id, TestContext.Current.CancellationToken);

        Assert.NotNull(response);
        Assert.Equal(transaction.Id, response.Id);
    }

    [Fact]
    public async Task GetByIdAsync_WhenTransactionDoesNotExist_ReturnsNull()
    {
        var response = await _service.GetByIdAsync(Guid.NewGuid(), TestContext.Current.CancellationToken);

        Assert.Null(response);
    }

    [Fact]
    public async Task ListAsync_WithoutParameters_UsesDefaults()
    {
        _repository.Seed("Rent", new DateOnly(2026, 12, 1));

        var result = await _service.ListAsync(null, null, TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        Assert.Equal(1, result.Value!.Page);
        Assert.Equal(TransactionService.DefaultPageSize, result.Value.PageSize);
        Assert.Single(result.Value.Items);
    }

    [Fact]
    public async Task ListAsync_ReturnsRequestedPageAndTotals()
    {
        for (var day = 1; day <= 5; day++)
        {
            _repository.Seed($"Item {day}", new DateOnly(2026, 12, day));
        }

        var result = await _service.ListAsync(2, 2, TestContext.Current.CancellationToken);

        var page = result.Value!;
        Assert.Equal(2, page.Page);
        Assert.Equal(2, page.PageSize);
        Assert.Equal(5, page.TotalCount);
        Assert.Equal(3, page.TotalPages);
        Assert.Equal(["Item 3", "Item 2"], page.Items.Select(item => item.Description));
    }

    [Theory]
    [InlineData(0, 10, "page")]
    [InlineData(-1, 10, "page")]
    [InlineData(1, 0, "pageSize")]
    [InlineData(1, TransactionService.MaxPageSize + 1, "pageSize")]
    public async Task ListAsync_WithOutOfRangeValues_ReturnsError(int page, int pageSize, string field)
    {
        var result = await _service.ListAsync(page, pageSize, TestContext.Current.CancellationToken);

        Assert.False(result.IsSuccess);
        Assert.Contains(field, result.Errors.Keys);
    }

    [Fact]
    public async Task ListAsync_WithPageBeyondData_ReturnsEmptyPageWithTotals()
    {
        for (var day = 1; day <= 3; day++)
        {
            _repository.Seed($"Item {day}", new DateOnly(2026, 12, day));
        }

        var result = await _service.ListAsync(5, 2, TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        var page = result.Value!;
        Assert.Empty(page.Items);
        Assert.Equal(5, page.Page);
        Assert.Equal(2, page.PageSize);
        Assert.Equal(3, page.TotalCount);
        Assert.Equal(2, page.TotalPages);
    }

    // 1073741825 * 2 - 2 = 2^31, one more than int.MaxValue: the first page whose offset overflowed.
    [Theory]
    [InlineData(1_073_741_824, 2)]
    [InlineData(1_073_741_825, 2)]
    [InlineData(int.MaxValue, 1)]
    [InlineData(int.MaxValue, TransactionService.MaxPageSize)]
    public async Task ListAsync_WithLargePageNumber_ReturnsEmptyPageWithoutOverflow(int pageNumber, int pageSize)
    {
        _repository.Seed("Rent", new DateOnly(2026, 12, 1));

        var result = await _service.ListAsync(pageNumber, pageSize, TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        var page = result.Value!;
        Assert.Empty(page.Items);
        Assert.Equal(pageNumber, page.Page);
        Assert.Equal(pageSize, page.PageSize);
        Assert.Equal(1, page.TotalCount);
        Assert.Equal(1, page.TotalPages);
        Assert.InRange(_repository.LastSkip, 0, int.MaxValue);
    }

    [Theory]
    [InlineData(1, 20, 0)]
    [InlineData(2, 20, 20)]
    [InlineData(3, 100, 200)]
    [InlineData(1_073_741_824, 2, int.MaxValue - 1)]
    [InlineData(1_073_741_825, 2, int.MaxValue)]
    [InlineData(int.MaxValue, 1, int.MaxValue - 1)]
    [InlineData(int.MaxValue, TransactionService.MaxPageSize, int.MaxValue)]
    public void CalculateSkip_NeverOverflowsAndCapsAtIntMaxValue(int page, int pageSize, int expected)
    {
        Assert.Equal(expected, TransactionService.CalculateSkip(page, pageSize));
    }

    /// <summary>
    /// Keeps transactions in a list. Mirrors the ordering of the real repository: newest date first.
    /// </summary>
    private sealed class InMemoryTransactionRepository : ITransactionRepository
    {
        public List<Transaction> Items { get; } = [];

        /// <summary>The offset received by the last <see cref="ListAsync"/> call.</summary>
        public int LastSkip { get; private set; }

        /// <summary>When set, the next <see cref="AddAsync"/> throws this conflict, as the database would.</summary>
        public PersistenceConflict? ConflictOnNextAdd { get; set; }

        public Transaction Seed(string description, DateOnly date)
        {
            var transaction = Transaction.Create(description, 10m, "BRL", date, null, Now);
            Items.Add(transaction);
            return transaction;
        }

        public Task AddAsync(Transaction transaction, CancellationToken cancellationToken)
        {
            if (ConflictOnNextAdd is { } conflict)
            {
                ConflictOnNextAdd = null;
                throw new PersistenceConflictException(conflict);
            }

            Items.Add(transaction);
            return Task.CompletedTask;
        }

        public Task<Transaction?> GetByIdAsync(Guid id, CancellationToken cancellationToken) =>
            Task.FromResult(Items.SingleOrDefault(transaction => transaction.Id == id));

        public Task<(IReadOnlyList<Transaction> Items, int TotalCount)> ListAsync(
            int skip,
            int take,
            CancellationToken cancellationToken)
        {
            // EF Core rejects a negative offset; LINQ to Objects would silently treat it as 0 and hide the bug.
            ArgumentOutOfRangeException.ThrowIfNegative(skip);
            LastSkip = skip;

            IReadOnlyList<Transaction> page =
            [
                .. Items
                    .OrderByDescending(transaction => transaction.TransactionDate)
                    .ThenByDescending(transaction => transaction.Id)
                    .Skip(skip)
                    .Take(take),
            ];

            return Task.FromResult((page, Items.Count));
        }
    }
}
