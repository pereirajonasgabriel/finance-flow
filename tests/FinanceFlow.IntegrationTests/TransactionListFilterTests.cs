using System.Net;
using System.Net.Http.Json;
using FinanceFlow.Application.Categories;
using FinanceFlow.Application.Transactions;
using FinanceFlow.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FinanceFlow.IntegrationTests;

/// <summary>
/// Exercises the filters of GET /transactions against PostgreSQL.
/// </summary>
/// <remarks>
/// The database is shared with other test classes. Tests that need exact results create their rows in a random
/// year far from other data (and in their own category); single-filter tests compare totalCount with a COUNT(*)
/// written directly in SQL.
/// </remarks>
[Collection(ApiTestGroup.Name)]
public class TransactionListFilterTests(FinanceFlowApiFactory factory)
{
    private readonly HttpClient _client = factory.CreateClient();
    private readonly int _year = Random.Shared.Next(8000, 9999);

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task List_WithFromAndTo_IncludesBothBoundaryDays()
    {
        var category = await CreateCategoryAsync();
        foreach (var (month, day) in new[] { (1, 1), (1, 2), (1, 15), (1, 31), (2, 1) })
        {
            await CreateTransactionAsync($"{month:00}-{day:00}", "BRL", Date(month, day), category.Id);
        }

        var page = await ListAsync($"from={_year}-01-02&to={_year}-01-31&pageSize=100");

        Assert.Equal(["01-31", "01-15", "01-02"], page.Items.Select(item => item.Description));
        Assert.Equal(3, page.TotalCount);
        Assert.Equal(1, page.TotalPages);
    }

    [Fact]
    public async Task List_WithSameFromAndTo_ReturnsThatDay()
    {
        await CreateTransactionAsync("day before", "BRL", Date(3, 9));
        await CreateTransactionAsync("the day", "BRL", Date(3, 10));
        await CreateTransactionAsync("day after", "BRL", Date(3, 11));

        var page = await ListAsync($"from={_year}-03-10&to={_year}-03-10");

        Assert.Equal("the day", Assert.Single(page.Items).Description);
        Assert.Equal(1, page.TotalCount);
    }

    [Fact]
    public async Task List_WithFromOnly_CountsOnlyMatchingRows()
    {
        await CreateTransactionAsync("in", "BRL", Date(6, 1));
        var from = Date(6, 1);

        var page = await ListAsync($"from={from:yyyy-MM-dd}&pageSize=100");

        Assert.All(page.Items, item => Assert.True(item.TransactionDate >= from));
        Assert.Equal(await CountInSqlAsync($"SELECT count(*)::int AS \"Value\" FROM transactions WHERE transaction_date >= {from}"), page.TotalCount);
        Assert.True(page.TotalCount >= 1);
    }

    [Fact]
    public async Task List_WithToOnly_CountsOnlyMatchingRows()
    {
        var to = new DateOnly(2026, 12, 1);

        var page = await ListAsync($"to={to:yyyy-MM-dd}&pageSize=100");

        Assert.All(page.Items, item => Assert.True(item.TransactionDate <= to));
        Assert.Equal(await CountInSqlAsync($"SELECT count(*)::int AS \"Value\" FROM transactions WHERE transaction_date <= {to}"), page.TotalCount);
    }

    [Fact]
    public async Task List_WithCategory_ReturnsOnlyItsTransactions()
    {
        var category = await CreateCategoryAsync();
        var other = await CreateCategoryAsync();
        await CreateTransactionAsync("in 1", "BRL", Date(4, 1), category.Id);
        await CreateTransactionAsync("in 2", "USD", Date(4, 2), category.Id);
        await CreateTransactionAsync("other category", "BRL", Date(4, 3), other.Id);
        await CreateTransactionAsync("no category", "BRL", Date(4, 4));

        var page = await ListAsync($"categoryId={category.Id}");

        Assert.Equal(["in 2", "in 1"], page.Items.Select(item => item.Description));
        Assert.All(page.Items, item => Assert.Equal(category.Name, item.CategoryName));
        Assert.Equal(2, page.TotalCount);
    }

    [Fact]
    public async Task List_WithUnknownCategory_Returns200WithEmptyPage()
    {
        var page = await ListAsync($"categoryId={Guid.NewGuid()}");

        Assert.Empty(page.Items);
        Assert.Equal(0, page.TotalCount);
        Assert.Equal(0, page.TotalPages);
    }

    [Theory]
    [InlineData("usd")]
    [InlineData("USD")]
    [InlineData("Usd")]
    public async Task List_WithCurrency_MatchesAnyCasing(string currency)
    {
        await CreateTransactionAsync("dollars", "usd", Date(5, 1));

        var page = await ListAsync($"currency={currency}&pageSize=100");

        Assert.All(page.Items, item => Assert.Equal("USD", item.Currency));
        Assert.Equal(await CountInSqlAsync($"SELECT count(*)::int AS \"Value\" FROM transactions WHERE currency = 'USD'"), page.TotalCount);
        var inYear = await ListAsync($"currency={currency}&from={_year}-01-01&to={_year}-12-31");
        Assert.Equal("dollars", Assert.Single(inYear.Items).Description);
    }

    [Fact]
    public async Task List_WithAllFilters_PaginatesAndCountsOnlyMatchingRows()
    {
        var category = await CreateCategoryAsync();
        var other = await CreateCategoryAsync();
        await CreateTransactionAsync("m1", "BRL", Date(7, 1), category.Id);
        await CreateTransactionAsync("m2", "BRL", Date(7, 10), category.Id);
        var sameDayA = await CreateTransactionAsync("m3", "BRL", Date(7, 20), category.Id);
        var sameDayB = await CreateTransactionAsync("m4", "BRL", Date(7, 20), category.Id);
        await CreateTransactionAsync("m5", "BRL", Date(7, 31), category.Id);
        await CreateTransactionAsync("wrong currency", "USD", Date(7, 15), category.Id);
        await CreateTransactionAsync("wrong category", "BRL", Date(7, 15), other.Id);
        await CreateTransactionAsync("no category", "BRL", Date(7, 15));
        await CreateTransactionAsync("before", "BRL", Date(6, 30), category.Id);
        await CreateTransactionAsync("after", "BRL", Date(8, 1), category.Id);

        var page = await ListAsync($"from={_year}-07-01&to={_year}-07-31&categoryId={category.Id}&currency=brl&page=2&pageSize=2");

        // Newest date first; on the same date, the larger (later) UUID v7 first.
        var sameDay = new[] { sameDayA, sameDayB }.OrderByDescending(item => item.Id).Select(item => item.Description).ToList();
        Assert.Equal([sameDay[1], "m2"], page.Items.Select(item => item.Description));
        Assert.Equal(2, page.Page);
        Assert.Equal(2, page.PageSize);
        Assert.Equal(5, page.TotalCount);
        Assert.Equal(3, page.TotalPages);
    }

    [Fact]
    public async Task List_WithFiltersAndPageBeyondTheEnd_ReturnsEmptyPageWithFilteredCount()
    {
        var category = await CreateCategoryAsync();
        await CreateTransactionAsync("only", "BRL", Date(9, 1), category.Id);

        var page = await ListAsync($"categoryId={category.Id}&page=5&pageSize=10");

        Assert.Empty(page.Items);
        Assert.Equal(1, page.TotalCount);
        Assert.Equal(1, page.TotalPages);
    }

    [Fact]
    public async Task List_WithBlankFilterValues_BehavesAsWithoutFilters()
    {
        var withBlanks = await ListAsync("from=&to=&categoryId=&currency=");
        var withoutFilters = await ListAsync(string.Empty);

        Assert.Equal(withoutFilters.TotalCount, withBlanks.TotalCount);
        Assert.Equal(20, withBlanks.PageSize);
    }

    [Theory]
    [InlineData("from=2026-13-01", "from")]
    [InlineData("from=31/01/2026", "from")]
    [InlineData("to=2026-02-30", "to")]
    [InlineData("to=2026-01-31T10:00:00", "to")]
    [InlineData("from=2026-02-01&to=2026-01-31", "from")]
    [InlineData("categoryId=not-a-uuid", "categoryId")]
    [InlineData("currency=BR", "currency")]
    [InlineData("currency=R%241", "currency")]
    public async Task List_WithInvalidFilter_Returns400NamingTheParameter(string query, string parameter)
    {
        var response = await _client.GetAsync($"/transactions?{query}", CancellationToken);

        var problem = await AssertValidationProblemAsync(response);
        Assert.Equal(parameter, Assert.Single(problem.Errors.Keys));
    }

    [Fact]
    public async Task List_WithSeveralInvalidValues_ReportsThemAll()
    {
        var response = await _client.GetAsync("/transactions?from=x&to=y&categoryId=z&currency=12&pageSize=0", CancellationToken);

        var problem = await AssertValidationProblemAsync(response);
        Assert.Equal(["categoryId", "currency", "from", "pageSize", "to"], problem.Errors.Keys.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task OpenApiDocument_DescribesTheFilterParameters()
    {
        var document = await _client.GetStringAsync("/openapi/v1.json", CancellationToken);

        foreach (var parameter in new[] { "page", "pageSize", "from", "to", "categoryId", "currency" })
        {
            Assert.Contains($"\"name\": \"{parameter}\"", document, StringComparison.Ordinal);
        }

        Assert.Contains("Only transactions on or after this date (inclusive)", document, StringComparison.Ordinal);
    }

    private DateOnly Date(int month, int day) => new(_year, month, day);

    private async Task<PagedResponse<TransactionResponse>> ListAsync(string query)
    {
        var response = await _client.GetAsync($"/transactions?{query}", CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<PagedResponse<TransactionResponse>>(CancellationToken))!;
    }

    private async Task<CategoryResponse> CreateCategoryAsync()
    {
        var response = await _client.PostAsJsonAsync("/categories", new CategoryRequest($"Filter {Guid.NewGuid():N}"), CancellationToken);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<CategoryResponse>(CancellationToken))!;
    }

    private async Task<TransactionResponse> CreateTransactionAsync(string description, string currency, DateOnly date, Guid? categoryId = null)
    {
        var request = new TransactionRequest(description, 10m, currency, date, categoryId);
        var response = await _client.PostAsJsonAsync("/transactions", request, CancellationToken);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<TransactionResponse>(CancellationToken))!;
    }

    /// <summary>Counts rows with hand-written SQL, independent of the repository's EF Core query.</summary>
    private async Task<int> CountInSqlAsync(FormattableString sql)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<FinanceFlowDbContext>()
            .Database.SqlQuery<int>(sql)
            .SingleAsync(CancellationToken);
    }

    private static async Task<HttpValidationProblemDetails> AssertValidationProblemAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        return (await response.Content.ReadFromJsonAsync<HttpValidationProblemDetails>(CancellationToken))!;
    }
}
