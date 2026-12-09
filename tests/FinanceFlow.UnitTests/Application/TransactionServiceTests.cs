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
        var request = new TransactionRequest(" Groceries ", 150.75m, "brl", new DateOnly(2026, 12, 1), category.Id);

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
        var request = new TransactionRequest("Rent", 1200m, "BRL", new DateOnly(2026, 12, 1), null);

        var result = await _service.CreateAsync(request, TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        Assert.Null(result.Value!.CategoryId);
        Assert.Null(result.Value.CategoryName);
    }

    [Fact]
    public async Task CreateAsync_WithUnknownCategory_ReturnsNotFoundAndSavesNothing()
    {
        var unknownId = Guid.NewGuid();
        var request = new TransactionRequest("Rent", 1200m, "BRL", new DateOnly(2026, 12, 1), unknownId);

        var result = await _service.CreateAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(ResultStatus.NotFound, result.Status);
        Assert.Equal("Category not found", result.Title);
        Assert.Contains(unknownId.ToString(), result.Detail, StringComparison.Ordinal);
        Assert.Empty(_repository.Items);
    }

    [Fact]
    public async Task CreateAsync_WithInvalidValuesAndUnknownCategory_ReportsValidationFirst()
    {
        var request = new TransactionRequest("", 1200m, "BRL", new DateOnly(2026, 12, 1), Guid.NewGuid());

        var result = await _service.CreateAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(ResultStatus.Invalid, result.Status);
    }

    [Fact]
    public async Task CreateAsync_WhenCategoryIsDeletedBeforeInsert_ReturnsNotFound()
    {
        var category = _categories.Seed("Food");
        _repository.ConflictOnNextAdd = PersistenceConflict.CategoryNotFound;
        var request = new TransactionRequest("Rent", 1200m, "BRL", new DateOnly(2026, 12, 1), category.Id);

        var result = await _service.CreateAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(ResultStatus.NotFound, result.Status);
    }

    [Fact]
    public async Task CreateAsync_WithMissingFields_ReturnsRequiredErrorsAndSavesNothing()
    {
        var request = new TransactionRequest(null, null, null, null, null);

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
        var request = new TransactionRequest("Rent", -5m, "R$", new DateOnly(2026, 12, 1), null);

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

    [Fact]
    public async Task UpdateAsync_WithValidRequest_ReplacesFieldsAndSaves()
    {
        var transaction = _repository.Seed("Old", new DateOnly(2026, 12, 1));
        var category = _categories.Seed("Rent");
        var request = new TransactionRequest(" Landlord ", 1200.5m, "usd", new DateOnly(2026, 11, 30), category.Id);

        var result = await _service.UpdateAsync(transaction.Id, request, TestContext.Current.CancellationToken);

        Assert.Equal(ResultStatus.Success, result.Status);
        var response = result.Value!;
        Assert.Equal(transaction.Id, response.Id);
        Assert.Equal("Landlord", response.Description);
        Assert.Equal(1200.5m, response.Amount);
        Assert.Equal("USD", response.Currency);
        Assert.Equal(new DateOnly(2026, 11, 30), response.TransactionDate);
        Assert.Equal(category.Id, response.CategoryId);
        Assert.Equal("Rent", response.CategoryName);
        Assert.Equal(Now, response.CreatedAt);
        Assert.Equal(1, _repository.SaveCount);
    }

    [Fact]
    public async Task UpdateAsync_ChangingCategory_ReturnsNewCategory()
    {
        var food = _categories.Seed("Food");
        var rent = _categories.Seed("Rent");
        var transaction = await CreateAsync(food.Id);

        var result = await _service.UpdateAsync(transaction.Id, Request(rent.Id), TestContext.Current.CancellationToken);

        Assert.Equal(rent.Id, result.Value!.CategoryId);
        Assert.Equal("Rent", result.Value.CategoryName);
    }

    [Fact]
    public async Task UpdateAsync_WithNullCategoryId_RemovesCategory()
    {
        var transaction = await CreateAsync(_categories.Seed("Food").Id);

        var result = await _service.UpdateAsync(transaction.Id, Request(categoryId: null), TestContext.Current.CancellationToken);

        Assert.Equal(ResultStatus.Success, result.Status);
        Assert.Null(result.Value!.CategoryId);
        Assert.Null(result.Value.CategoryName);
    }

    [Fact]
    public async Task UpdateAsync_WithUnknownCategory_ReturnsNotFoundAndChangesNothing()
    {
        var food = _categories.Seed("Food");
        var created = await CreateAsync(food.Id);
        var unknownId = Guid.NewGuid();

        var result = await _service.UpdateAsync(
            created.Id,
            new TransactionRequest("Changed", 999m, "USD", new DateOnly(2026, 1, 1), unknownId),
            TestContext.Current.CancellationToken);

        Assert.Equal(ResultStatus.NotFound, result.Status);
        Assert.Equal("Category not found", result.Title);
        var stored = Assert.Single(_repository.Items);
        Assert.Equal("Groceries", stored.Description);
        Assert.Equal(food.Id, stored.CategoryId);
        Assert.Equal(0, _repository.SaveCount);
    }

    [Fact]
    public async Task UpdateAsync_WhenTransactionDoesNotExist_ReturnsNotFoundAndCreatesNothing()
    {
        var result = await _service.UpdateAsync(Guid.NewGuid(), Request(), TestContext.Current.CancellationToken);

        Assert.Equal(ResultStatus.NotFound, result.Status);
        Assert.Equal("Transaction not found", result.Title);
        Assert.Empty(_repository.Items);
        Assert.Equal(0, _repository.SaveCount);
    }

    [Fact]
    public async Task UpdateAsync_WithInvalidValues_ReturnsEveryErrorAndChangesNothing()
    {
        var created = await CreateAsync(categoryId: null);

        var result = await _service.UpdateAsync(
            created.Id,
            new TransactionRequest(" ", 0m, "R$", null, null),
            TestContext.Current.CancellationToken);

        Assert.Equal(ResultStatus.Invalid, result.Status);
        Assert.Equal(
            ["amount", "currency", "description", "transactionDate"],
            result.Errors.Keys.Order(StringComparer.Ordinal));
        Assert.Equal("Groceries", Assert.Single(_repository.Items).Description);
        Assert.Equal(0, _repository.SaveCount);
    }

    [Fact]
    public async Task UpdateAsync_WithInvalidValuesForMissingTransaction_ReportsValidationFirst()
    {
        var result = await _service.UpdateAsync(
            Guid.NewGuid(),
            new TransactionRequest("", 10m, "BRL", new DateOnly(2026, 1, 1), null),
            TestContext.Current.CancellationToken);

        Assert.Equal(ResultStatus.Invalid, result.Status);
    }

    [Theory]
    [InlineData(PersistenceConflict.CategoryNotFound, "Category not found")]
    [InlineData(PersistenceConflict.RecordNotFound, "Transaction not found")]
    public async Task UpdateAsync_WhenDatabaseReportsMissingRow_ReturnsNotFound(PersistenceConflict conflict, string title)
    {
        var created = await CreateAsync(categoryId: null);
        var category = _categories.Seed("Food");
        _repository.ConflictOnNextSave = conflict;

        var result = await _service.UpdateAsync(created.Id, Request(category.Id), TestContext.Current.CancellationToken);

        Assert.Equal(ResultStatus.NotFound, result.Status);
        Assert.Equal(title, result.Title);
    }

    [Fact]
    public async Task DeleteAsync_WhenTransactionExists_DeletesOnlyIt()
    {
        var category = _categories.Seed("Food");
        var toDelete = await CreateAsync(category.Id);
        var other = await CreateAsync(category.Id);

        var result = await _service.DeleteAsync(toDelete.Id, TestContext.Current.CancellationToken);

        Assert.Equal(ResultStatus.Success, result.Status);
        Assert.Equal(other.Id, Assert.Single(_repository.Items).Id);
        Assert.Single(_categories.Items);
    }

    [Fact]
    public async Task DeleteAsync_WhenTransactionDoesNotExist_ReturnsNotFound()
    {
        var result = await _service.DeleteAsync(Guid.NewGuid(), TestContext.Current.CancellationToken);

        Assert.Equal(ResultStatus.NotFound, result.Status);
        Assert.Equal("Transaction not found", result.Title);
    }

    private static TransactionRequest Request(Guid? categoryId = null) =>
        new("Groceries", 100m, "BRL", new DateOnly(2026, 12, 1), categoryId);

    private async Task<TransactionResponse> CreateAsync(Guid? categoryId)
    {
        var result = await _service.CreateAsync(Request(categoryId), TestContext.Current.CancellationToken);
        Assert.True(result.IsSuccess);
        return result.Value!;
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

        /// <summary>When set, the next <see cref="SaveChangesAsync"/> throws this conflict, as the database would.</summary>
        public PersistenceConflict? ConflictOnNextSave { get; set; }

        public int SaveCount { get; private set; }

        public Task<Transaction?> GetForUpdateAsync(Guid id, CancellationToken cancellationToken) =>
            GetByIdAsync(id, cancellationToken);

        public Task SaveChangesAsync(CancellationToken cancellationToken)
        {
            if (ConflictOnNextSave is { } conflict)
            {
                ConflictOnNextSave = null;
                throw new PersistenceConflictException(conflict);
            }

            SaveCount++;
            return Task.CompletedTask;
        }

        public Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken) =>
            Task.FromResult(Items.RemoveAll(transaction => transaction.Id == id) > 0);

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
